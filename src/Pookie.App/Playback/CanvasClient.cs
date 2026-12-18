using System.Net;
using System.Text.Json;
using Pookie.Lyrics;

namespace Pookie.App.Playback;

// Never send SoundCloud URLs, account headers or cookies to the metadata services.
internal sealed partial class CanvasClient(HttpClient http, YandexVideoSearch? videoSearch = null)
{
    private const int MaxVideoBytes = 16 * 1024 * 1024;
    private readonly YandexVideoSearch yandexSearch = videoSearch ?? new();
    internal bool RegionUnavailable => yandexSearch.RegionUnavailable;
    internal bool ResetRegion() => yandexSearch.ResetRegion();

    internal async Task<byte[]?> FindAsync(LyricsIdentity track, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var spotify = CancellationTokenSource.CreateLinkedTokenSource(token);
        spotify.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            if (await SpotifyAsync(track, spotify.Token).ConfigureAwait(false) is { } canvas) return canvas;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }

        token.ThrowIfCancellationRequested();
        if (SearchText(track) is not { } query) return null;
        bool retryRegionalSearch = false;
        if (await TryYandexAsync().ConfigureAwait(false) is { } shot) return shot;

        token.ThrowIfCancellationRequested();
        using var apple = CancellationTokenSource.CreateLinkedTokenSource(token);
        apple.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            if (await MotionArtworkAsync(track, query, apple.Token).ConfigureAwait(false) is { } loop) return loop;
        }
        catch (Exception e) when (!token.IsCancellationRequested && e is OperationCanceledException or HttpRequestException or IOException) { }

        // Give Apple its normal turn before trying a second group of exits.
        // Never repeat a valid search, even if none of its tracks had a shot.
        token.ThrowIfCancellationRequested();
        return retryRegionalSearch && yandexSearch.CanRetryRegion ? await TryYandexAsync().ConfigureAwait(false) : null;

        async Task<byte[]?> TryYandexAsync()
        {
            using var yandex = CancellationTokenSource.CreateLinkedTokenSource(token);
            yandex.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                using var response = await yandexSearch.FindAsync(http, query, yandex.Token).ConfigureAwait(false);
                if (response != null) return await VideoShotAsync(track, response, yandex.Token).ConfigureAwait(false);
                retryRegionalSearch = yandexSearch.CanRetryRegion;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            return null;
        }
    }

    private async Task<byte[]?> SpotifyAsync(LyricsIdentity track, CancellationToken token)
    {
        var ids = FindRecordingsAsync(track, token);
        await foreach (var id in ids.Distinct().Take(3).ConfigureAwait(false))
        {
            using var result = await MetadataAsync($"https://canvas.auramusic.site/api/canvas?trackId={id}", token).ConfigureAwait(false);
            if (result == null || Text(result.RootElement, "trackId") != id ||
                !TryVideoUri(Text(result.RootElement, "canvasUrl"), out var url) || url.Host != "canvaz.scdn.co") continue;
            if (await DownloadAsync(url, token).ConfigureAwait(false) is { } data) return data;
        }
        return null;
    }

    private async Task<byte[]?> VideoShotAsync(LyricsIdentity track, JsonDocument response, CancellationToken token)
    {
        // Only a track's backgroundVideoUri is a video shot. Albums and artists
        // can also carry animated artwork unrelated to the playing recording.
        if (!Property(response.RootElement, "result", out var result) ||
            !Property(result, "tracks", out var tracks) || !Property(tracks, "results", out var hits) ||
            hits.ValueKind != JsonValueKind.Array) return null;
        var code = LrcRedSearch.NormalizeIsrc(track.Isrc);
        var attempted = new HashSet<Uri>();
        foreach (var hit in hits.EnumerateArray())
        {
            if (!TryVideoUri(Text(hit, "backgroundVideoUri"), out var url) || !IsVideoShot(url) ||
                code != null && LrcRedSearch.NormalizeIsrc(Text(hit, "isrc")) is { } other && code != other ||
                !Matches(track, hit, yandex: true) || !attempted.Add(url)) continue;
            if (await DownloadAsync(url, token).ConfigureAwait(false) is { } data) return data;
            if (attempted.Count >= 2) break;
        }
        return null;
    }

    private static bool TryVideoUri(string text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? url) =>
        Uri.TryCreate(text, UriKind.Absolute, out url) &&
        url is { Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0, Fragment.Length: 0 } &&
        url.AbsolutePath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);

    private static bool IsVideoShot(Uri url) => url.Host switch
    {
        "runtime.strm.yandex.ru" => url.AbsolutePath.StartsWith("/videos/", StringComparison.Ordinal),
        "video-preview.s3.yandex.net" => url.AbsolutePath.StartsWith("/vh/", StringComparison.Ordinal),
        "strm.yandex.ru" => url.AbsolutePath.StartsWith("/vh-music-videoshots-converted/", StringComparison.Ordinal),
        _ => false
    };

    private async Task<byte[]?> DownloadAsync(Uri url, CancellationToken token)
    {
        try
        {
            // The shared client disables automatic redirects. Yandex's resolver
            // issues a temporary, signed URL on a regional streaming server.
            for (var hop = 0; hop <= 2; hop++)
            {
                using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                if (response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.MovedPermanently or
                    HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
                {
                    if (url.Host is "canvaz.scdn.co" or AppleMediaHost || response.Headers.Location is not { IsAbsoluteUri: true } location ||
                        !TryVideoUri(location.AbsoluteUri, out var next) ||
                        !next.Host.EndsWith(".strm.yandex.net", StringComparison.Ordinal)) return null;
                    url = next;
                    continue;
                }
                if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentType?.MediaType != "video/mp4") return null;
                byte[] data;
                if (response.Content.Headers.ContentLength is { } length)
                {
                    if (length is <= 12 or > MaxVideoBytes) return null;
                    // Read straight into the buffer retained by the decoder. A 1080p
                    // shot is several MB and copying a second buffer can trigger GC.
                    var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                    data = GC.AllocateUninitializedArray<byte>((int)length);
                    await stream.ReadExactlyAsync(data, token).ConfigureAwait(false);
                }
                else
                {
                    await response.Content.LoadIntoBufferAsync(MaxVideoBytes, token).ConfigureAwait(false);
                    data = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
                }
                return data.Length > 12 && data.AsSpan(4, 4).SequenceEqual("ftyp"u8) ? data : null;
            }
        }
        catch (HttpRequestException) when (!token.IsCancellationRequested) { }
        catch (IOException) when (!token.IsCancellationRequested) { }
        return null;
    }

    private static string? SearchText(LyricsIdentity track)
    {
        var text = track.Queries()[0];
        if (!track.TimingAvailable || !double.IsFinite(track.Duration) || track.Duration <= 0 ||
            string.IsNullOrWhiteSpace(text.Artist) || string.IsNullOrWhiteSpace(text.Title) ||
            text.Artist.Length + text.Title.Length > 300) return null;
        var query = $"{text.Artist} {text.Title}";
        return query.Contains("://", StringComparison.Ordinal) ? null : query;
    }

    // Resolve the other catalog lazily. Its Spotify edition of the same
    // recording can have a video when the first one has only a still.
    private async IAsyncEnumerable<string> FindRecordingsAsync(LyricsIdentity track,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        var code = LrcRedSearch.NormalizeIsrc(track.Isrc);
        string query;
        if (code != null)
        {
            foreach (var id in await ReissuesAsync(code, token).ConfigureAwait(false)) yield return id;
            query = $"isrc:{code}";
        }
        else
        {
            if (SearchText(track) is not { } text) yield break;
            query = text;
        }

        using var results = await MetadataAsync($"https://tools.wallstream.com/api/spotify/isrc?q={Uri.EscapeDataString(query)}", token).ConfigureAwait(false);
        if (results == null || !Property(results.RootElement, "items", out var items) ||
            !Property(items, "tracks", out var tracks) || !Property(tracks, "items", out var hits) ||
            hits.ValueKind != JsonValueKind.Array) yield break;
        var checkedReissues = false;
        foreach (var item in hits.EnumerateArray())
        {
            var id = Text(item, "id");
            if (!ValidId(id)) continue;
            var isrc = item.TryGetProperty("external_ids", out var ids) ? LrcRedSearch.NormalizeIsrc(Text(ids, "isrc")) : null;
            if (code != null ? isrc != code : !Matches(track, item)) continue;
            yield return id;
            if (code == null && !checkedReissues && isrc != null)
            {
                checkedReissues = true;
                foreach (var reissue in await ReissuesAsync(isrc, token).ConfigureAwait(false)) yield return reissue;
            }
        }
    }

    private static bool Matches(LyricsIdentity track, JsonElement item, bool yandex = false)
    {
        if (!item.TryGetProperty(yandex ? "durationMs" : "duration_ms", out var ms) || ms.ValueKind != JsonValueKind.Number || !ms.TryGetDouble(out var duration) ||
            !double.IsFinite(duration) || Math.Abs(duration / 1000 - track.Duration) > 2 ||
            !item.TryGetProperty("artists", out var artists) || artists.ValueKind != JsonValueKind.Array) return false;
        var title = Text(item, yandex ? "title" : "name");
        if (yandex && Text(item, "version") is { Length: > 0 } version) title += $" ({version})";
        var expected = track.Queries()[0].Artist;
        if (yandex && artists.GetArrayLength() > 1 && LyricsMatcher.IsExact(track, new LyricsCandidate
            {
                TrackName = title, Duration = duration / 1000,
                ArtistName = string.Join(", ", artists.EnumerateArray().Select(artist => Text(artist, "name")))
            })) return true;
        foreach (var artist in artists.EnumerateArray())
        {
            var name = Text(artist, "name");
            if (SameTransliteratedArtist(expected, name) || yandex && SameTransliteratedArtist(name, expected)) name = expected;
            if (LyricsMatcher.IsExact(track, new LyricsCandidate
                { TrackName = title, ArtistName = name, Duration = duration / 1000 })) return true;
        }
        return false;
    }

    // Spotify sometimes lists a Russian artist only in Latin script. Accept an
    // exact transliteration, keeping the title, version and timing checks intact.
    private static readonly string[] RussianLetters =
    [
        "a", "b", "v", "g", "d", "e", "zh", "z", "i", "y", "k", "l", "m", "n", "o", "p",
        "r", "s", "t", "u", "f", "kh", "ts", "ch", "sh", "shch", "", "y", "", "e", "yu", "ya"
    ];

    private static bool SameTransliteratedArtist(string artist, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 256 || !name.All(char.IsAscii)) return false;
        var normalized = LyricsMatcher.Normalize(artist);
        if (!normalized.Any(c => c is >= 'а' and <= 'я')) return false;
        var target = LyricsMatcher.Normalize(name);
        if (target.Length < 3) return false;
        var latin = new System.Text.StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            if (c is >= 'а' and <= 'я') latin.Append(RussianLetters[c - 'а']);
            else latin.Append(c);
        }
        if (latin.ToString() == target) return true;
        // Also used in credits such as HLEB and Lusia Chebotina.
        return latin.Replace("kh", "h").Replace("yu", "u").Replace("ya", "ia").ToString() == target;
    }

    private async Task<List<string>> ReissuesAsync(string code, CancellationToken token)
    {
        List<string> ids = [];
        using var response = await MetadataAsync($"https://api.reccobeats.com/v1/track?ids={code}", token).ConfigureAwait(false);
        if (response == null || !Property(response.RootElement, "content", out var tracks) ||
            tracks.ValueKind != JsonValueKind.Array) return ids;
        foreach (var item in tracks.EnumerateArray())
        {
            if (Text(item, "isrc") != code || !Uri.TryCreate(Text(item, "href"), UriKind.Absolute, out var href) ||
                href.Host != "open.spotify.com" || !href.AbsolutePath.StartsWith("/track/", StringComparison.Ordinal)) continue;
            var id = href.AbsolutePath[7..];
            if (ValidId(id)) ids.Add(id);
        }
        return ids;
    }

    private async Task<JsonDocument?> MetadataAsync(string url, CancellationToken token)
    {
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            await response.Content.LoadIntoBufferAsync(512 * 1024, token).ConfigureAwait(false);
            return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
        }
        catch (HttpRequestException) when (!token.IsCancellationRequested) { return null; }
        catch (JsonException) { return null; }
    }

    private static bool Property(JsonElement item, string key, out JsonElement field)
    {
        field = default;
        return item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out field);
    }

    private static bool ValidId(string id) => id.Length == 22 && id.All(char.IsAsciiLetterOrDigit);
    private static string Text(JsonElement item, string key) =>
        Property(item, key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString()! : "";
}
