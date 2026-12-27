using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Pookie.SoundCloud;

namespace Pookie.App;

internal interface IStudioUploadTransport
{
    /// <summary>Creates an upload session for the specified account</summary>
    /// <param name="owner">Uploading account identifier</param>
    /// <returns>Upload session bound to the account</returns>
    StudioUpload CreateUpload(long owner) => new(this, owner);
    /// <summary>Sends one step of the upload protocol</summary>
    /// <param name="owner">Uploading account identifier</param>
    /// <param name="step">Upload instruction and its payload</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>JSON response for the requested step</returns>
    Task<JsonDocument> UploadStepAsync(long owner, StudioUploadRequest step, CancellationToken token);
}

internal readonly record struct StudioUploadProgress(int Index, int Count, int Percent, bool Saving = false, bool SavingRelease = false);

// An attempt owns its policy URLs. Only the signed PUT goes outside the WebView.
// Complete all transfers before creating any records, in the user's track order.
internal sealed class StudioUpload(IStudioUploadTransport browser, long owner, HttpClient? storage = null)
{
    private static readonly HttpClient Store = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false
    }) { Timeout = TimeSpan.FromHours(4) };

    internal int Created { get; private set; }
    private volatile bool saving;
    internal bool Saving => saving;

    internal async Task SendAsync(StudioRelease release, string license, string? artwork,
        IProgress<StudioUploadProgress> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Saving) throw new InvalidOperationException();
        var tracks = release.Tracks.ToArray();
        var count = tracks.Length;
        var type = release.Type;
        var policies = tracks.Select(track => Policy(track.File)).ToArray();
        var metadata = tracks.Select(track => Metadata(release, license, track)).ToArray();
        var album = release.HasRelease ? Metadata(release, license, null) : null;
        if (count is 0 or > 500 || policies.Any(x => !x.IsValid()) || metadata.Any(x => !x.IsValid()) ||
            album?.IsValid() == false) throw new InvalidDataException();

        async Task<string> Save(StudioUploadRequest step)
        {
            token.ThrowIfCancellationRequested();
            saving = true;
            using var response = await browser.UploadStepAsync(owner, step, token).ConfigureAwait(false);
            return Required(response.RootElement, "urn");
        }

        string? cover = null;
        if (artwork != null)
        {
            using var image = await browser.UploadStepAsync(owner, new("artwork", Artwork: artwork), token).ConfigureAwait(false);
            cover = Required(image.RootElement, "url");
            if (!Uri.TryCreate(cover, UriKind.Absolute, out var url) || url.Scheme != "https" || cover.Length > 4096)
                throw new InvalidDataException();
        }
        var pending = new List<StudioUploadRequest>();
        for (var i = 0; i < count; ++i)
        {
            token.ThrowIfCancellationRequested();
            var index = i + 1;
            progress.Report(new(index, count, 0));
            var file = tracks[i].File;
            await using var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (stream.Length != file.Bytes) throw new InvalidDataException();
            using var policy = await browser.UploadStepAsync(owner, policies[i], token).ConfigureAwait(false);
            var uid = Required(policy.RootElement, "uid");
            var creation = new StudioUploadRequest("track", Name: policies[i].Name, Uid: uid,
                Metadata: metadata[i] with { ArtworkUrl = cover });
            if (!creation.IsValid() || pending.Any(x => x.Uid == uid)) throw new InvalidDataException();
            using var put = CreatePut(policy.RootElement, stream, policies[i].Mime!, pct => progress.Report(new(index, count, pct)));
            using var result = await (storage ?? Store).SendAsync(put, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            result.EnsureSuccessStatusCode();
            pending.Add(creation);
        }

        var urns = new List<string>();
        foreach (var step in pending)
        {
            progress.Report(new(Created + 1, count, 100, true));
            var urn = await Save(step).ConfigureAwait(false);
            if (!StudioUploadRequest.IsTrackUrn(urn) || urns.Contains(urn)) throw new InvalidDataException();
            urns.Add(urn);
            Created++;
        }
        if (album != null)
        {
            progress.Report(new(count, count, 100, Saving: true, SavingRelease: true));
            var urn = await Save(new(type == StudioReleaseType.Ep ? "ep" : "album",
                Metadata: album with { ArtworkUrl = cover }, Urns: urns.ToArray())).ConfigureAwait(false);
            if (!urn.StartsWith("soundcloud:playlists:", StringComparison.Ordinal) ||
                !long.TryParse(urn.AsSpan("soundcloud:playlists:".Length), out var id) || id <= 0) throw new InvalidDataException();
        }
    }

    private static StudioMetadata Metadata(StudioRelease release, string license, StudioTrack? track) =>
        new((track?.Title ?? release.Title).Trim(), release.IsPrivate, release.Get(StudioField.Artist, track),
            release.Get(StudioField.Genre, track), release.Get(StudioField.Tags, track),
            release.Get(StudioField.Description, track), license, release.Get(StudioField.Label, track),
            release.Get(StudioField.PurchaseUrl, track).Trim(), Composer: track?.Composer ?? "", Publisher: track?.Publisher ?? "",
            Isrc: track?.Isrc.Trim() ?? "", Explicit: track?.Explicit == true,
            PreviewSeconds: (int)Math.Clamp(Math.Round(track?.File.Duration?.TotalSeconds ?? 20), 0, 20));

    private static StudioUploadRequest Policy(StudioAudioFile file) =>
        new("policy", Path.GetFileName(file.Path), file.Bytes, Path.GetExtension(file.Path).ToLowerInvariant() switch
        {
            ".mp3" => "audio/mpeg", ".m4a" => "audio/mp4", ".aac" => "audio/aac",
            ".wav" => "audio/wav", ".flac" => "audio/flac", ".ogg" => "audio/ogg",
            ".aif" or ".aiff" => "audio/aiff", _ => throw new InvalidDataException()
        });

    private static string Required(JsonElement element, string key) =>
        element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String &&
        value.GetString() is { Length: > 0 } text ? text : throw new InvalidDataException();

    private static HttpRequestMessage CreatePut(JsonElement policy, Stream file, string mime, Action<int> progress)
    {
        var url = new Uri(Required(policy, "url"), UriKind.Absolute);
        if (url.Scheme != "https" || !url.IsDefaultPort || url.UserInfo.Length != 0 ||
            !(url.Host.EndsWith(".amazonaws.com", StringComparison.Ordinal) ||
              url.Host.EndsWith(".sndcdn.com", StringComparison.Ordinal) ||
              url.Host.EndsWith(".soundcloud.com", StringComparison.Ordinal) ||
              url.Host.EndsWith(".soundcloud.cloud", StringComparison.Ordinal)) ||
            policy.TryGetProperty("method", out var method) && method.GetString() != "PUT")
            throw new InvalidDataException();
        var request = new HttpRequestMessage(HttpMethod.Put, url) { Content = new AudioContent(file, progress) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(mime);
        foreach (var pair in policy.GetProperty("headers").EnumerateArray())
        {
            var key = Required(pair, "key").ToLowerInvariant();
            if (key is "content-length" or "host" or "expect") continue;
            var value = Required(pair, "value");
            if (key == "content-type") request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(value);
            else if (key.StartsWith("x-amz-", StringComparison.Ordinal)) request.Headers.Add(key, value);
            else if (key is "content-md5" or "content-disposition" or "content-encoding") request.Content.Headers.Add(key, value);
            else if (key == "cache-control") request.Headers.Add(key, value);
            else throw new InvalidDataException();
        }
        return request;
    }

    private sealed class AudioContent(Stream source, Action<int> progress) : HttpContent
    {
        private readonly long length = source.Length;
        /// <inheritdoc/>
        protected override bool TryComputeLength(out long size) { size = length; return true; }
        /// <inheritdoc/>
        protected override Task SerializeToStreamAsync(Stream target, TransportContext? context) =>
            SerializeToStreamAsync(target, context, CancellationToken.None);
        /// <inheritdoc/>
        /// <exception cref="EndOfStreamException">The audio source ended before the declared length</exception>
        protected override async Task SerializeToStreamAsync(Stream target, TransportContext? context, CancellationToken token)
        {
            var buffer = new byte[65536];
            long sent = 0;
            int last = 0;
            while (sent < length)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length - sent)), token).ConfigureAwait(false);
                if (read == 0) throw new EndOfStreamException();
                await target.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                sent += read;
                var percent = (int)(100 * sent / length);
                if (last != percent) progress(percent);
                last = percent;
            }
        }
    }
}
