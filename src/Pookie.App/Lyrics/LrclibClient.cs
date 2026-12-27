using System.Net;
using System.Text.Json;

namespace Pookie.Lyrics;

/// <summary>Looks up recordings by metadata and supplies fallback search candidates</summary>
public interface ILyricsProvider
{
    /// <summary>Looks up a recording by metadata, returning null when no match is found</summary>
    /// <param name="query">Recording metadata for the exact lookup</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Matching provider record, or null on a miss</returns>
    Task<LyricsCandidate?> GetAsync(LyricsQuery query, CancellationToken token);
    /// <summary>Returns candidate recordings matching the supplied track and artist names</summary>
    /// <param name="title">Recording title</param>
    /// <param name="artist">Artist credit</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Matching provider records</returns>
    Task<LyricsCandidate[]> SearchAsync(string title, string artist, CancellationToken token);
}

/// <summary>Serializes LRCLIB requests and respects provider cooldowns</summary>
/// <param name="http">HTTP client used for service requests</param>
/// <param name="timeProvider">Optional clock for time-dependent behavior</param>
public sealed class LrclibClient(HttpClient http, TimeProvider? timeProvider = null) : ILyricsProvider, IDisposable
{
    internal const string Name = "LRCLIB";
    internal const string Source = "https://lrclib.net/";
    /// <summary>Upper bound on an individual lyrics response in bytes</summary>
    public const int MaxResponseBytes = 1024 * 1024;
    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim requests = new(1);
    private DateTimeOffset blockedUntil;

    /// <inheritdoc/>
    public async Task<LyricsCandidate?> GetAsync(LyricsQuery query, CancellationToken token)
    {
        var values = new Dictionary<string, string> { ["track_name"] = query.Title, ["artist_name"] = query.Artist };
        if (!string.IsNullOrWhiteSpace(query.Album)) values["album_name"] = query.Album;
        if (query.Duration is >= 1 and <= 3600) values["duration"] = query.Duration.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        var data = await RequestAsync("get", values, token);
        return data == null ? null : JsonSerializer.Deserialize(data, LyricsJson.Default.LyricsCandidate);
    }

    /// <inheritdoc/>
    public async Task<LyricsCandidate[]> SearchAsync(string title, string artist, CancellationToken token)
    {
        var data = await RequestAsync("search", new() { ["track_name"] = title, ["artist_name"] = artist }, token);
        return data == null ? [] : JsonSerializer.Deserialize(data, LyricsJson.Default.LyricsCandidateArray) ?? [];
    }

    private async Task<byte[]?> RequestAsync(string route, Dictionary<string, string> values, CancellationToken token)
    {
        await requests.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (blockedUntil > time.GetUtcNow()) throw new LyricsRateLimitException(blockedUntil - time.GetUtcNow());
            var url = Source + "api/" + route + "?" + string.Join('&', values.Select(pair =>
                Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value)));
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd($"Pookie/{PookieVersion.Display} (+https://github.com/freakdaniel/Pookie)");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var wait = response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date - time.GetUtcNow()) ?? TimeSpan.FromMinutes(1);
                blockedUntil = time.GetUtcNow() + (wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1));
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new LyricsRateLimitException(blockedUntil - time.GetUtcNow());
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxResponseBytes) throw new InvalidDataException("Lyrics response is too large");
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int count;
            while ((count = await stream.ReadAsync(chunk, token).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + count > MaxResponseBytes) throw new InvalidDataException("Lyrics response is too large");
                buffer.Write(chunk, 0, count);
            }
            return buffer.ToArray();
        }
        finally { requests.Release(); }
    }
    /// <inheritdoc/>
    public void Dispose() => requests.Dispose();
}

/// <summary>Indicates that provider requests are temporarily throttled</summary>
/// <param name="retryAfter">Provider cooldown interval</param>
public sealed class LyricsRateLimitException(TimeSpan retryAfter) : HttpRequestException("Lyrics provider cooldown", null, HttpStatusCode.TooManyRequests)
{
    /// <summary>Suggested wait before sending another provider request</summary>
    public TimeSpan RetryAfter { get; } = retryAfter;
}
