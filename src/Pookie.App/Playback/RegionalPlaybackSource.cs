using System.Net;
using System.Text.Json;
using Pookie.SoundCloud;

namespace Pookie.App.Playback;

// Only this separate anonymous API client uses the proxy. Audio and CDM remain
// on their existing transports; account OAuth/cookies are never attached here.
internal sealed class RegionalPlaybackSource : ISoundCloudPlaybackSource, IDisposable
{
    private readonly HttpClient http;
    private readonly SoundCloudWebClient api;

    internal RegionalPlaybackSource(Uri proxy, string? publicClientId = null) : this(RegionalProxyEndpoint.CreateHandler(proxy), publicClientId) { }
    internal RegionalPlaybackSource(HttpMessageHandler handler, string? publicClientId = null)
    {
        http = new(handler) { Timeout = TimeSpan.FromSeconds(8) };
        api = publicClientId == null ? new(http) : new(http, publicClientId);
    }
    internal async Task<JsonDocument> GetMetadataAsync(Uri uri, CancellationToken token)
    {
        if (!SoundCloudWebClient.IsApiUri(uri)) throw new ArgumentException(nameof(uri));
        var clientId = await api.GetClientIdAsync(token).ConfigureAwait(false);
        var url = $"{uri.AbsoluteUri}&client_id={Uri.EscapeDataString(clientId)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(SoundCloudWebClient.DefaultUserAgent);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Referrer = new Uri("https://soundcloud.com/");
        request.Headers.TryAddWithoutValidation("Origin", "https://soundcloud.com");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new SoundCloudException("HTTP 429", 429)
            {
                RetryAfterUtc = response.Headers.RetryAfter?.Date ?? DateTimeOffset.UtcNow +
                    (response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(30))
            };
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024, token).ConfigureAwait(false);
        await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(body, cancellationToken: token).ConfigureAwait(false);
    }

    internal async Task<(long[] Paid, long[] Free)> GetTiersAsync(long[] ids, CancellationToken token)
    {
        var uri = new Uri($"https://api-v2.soundcloud.com/tracks?ids={string.Join(',', ids)}");
        using var metadata = await GetMetadataAsync(uri, token).ConfigureAwait(false);
        if (metadata.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException();
        var paid = new HashSet<long>();
        var free = new HashSet<long>();
        foreach (var item in metadata.RootElement.EnumerateArray())
            if (item.ValueKind == JsonValueKind.Object &&
                item.TryGetProperty("monetization_model", out var model) && model.ValueKind == JsonValueKind.String &&
                item.TryGetProperty("id", out var id) &&
                id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var value) && ids.Contains(value))
            {
                if (model.ValueEquals("SUB_HIGH_TIER")) paid.Add(value);
                else if (model.GetString() is "AD_SUPPORTED" or "BLACKBOX" or "SUB_MID_TIER") free.Add(value);
            }
        return (paid.ToArray(), free.ToArray());
    }

    internal async Task<bool> CheckConnectionAsync(CancellationToken token)
    {
        using var metadata = await GetMetadataAsync(new("https://api-v2.soundcloud.com/search/users?q=soundcloud&limit=1"), token).ConfigureAwait(false);
        return metadata.RootElement.ValueKind == JsonValueKind.Object &&
            metadata.RootElement.TryGetProperty("collection", out var users) && users.ValueKind == JsonValueKind.Array &&
            users.GetArrayLength() > 0 && users[0].ValueKind == JsonValueKind.Object &&
            users[0].TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number;
    }
    /// <inheritdoc/>
    public Task<SoundCloudTrack> GetTrackAsync(long id, CancellationToken cancellationToken = default) => api.GetTrackAsync(id, cancellationToken);
    /// <inheritdoc/>
    public Task<SoundCloudStream?> ResolveTranscodingAsync(SoundCloudTrack track, Transcoding transcoding, CancellationToken cancellationToken = default) =>
        api.ResolveTranscodingAsync(track, transcoding, cancellationToken);
    /// <inheritdoc/>
    public void Dispose() => http.Dispose();
}
