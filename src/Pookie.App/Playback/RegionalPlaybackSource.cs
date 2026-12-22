using System.Net;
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
    internal async Task<bool> CheckConnectionAsync(CancellationToken token)
    {
        using var response = await http.GetAsync("https://soundcloud.com/robots.txt",
            HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        return response.StatusCode == HttpStatusCode.OK && response.Content.Headers.ContentType?.MediaType == "text/plain";
    }
    /// <inheritdoc/>
    public Task<SoundCloudTrack> GetTrackAsync(long id, CancellationToken cancellationToken = default) => api.GetTrackAsync(id, cancellationToken);
    /// <inheritdoc/>
    public Task<SoundCloudStream?> ResolveTranscodingAsync(SoundCloudTrack track, Transcoding transcoding, CancellationToken cancellationToken = default) =>
        api.ResolveTranscodingAsync(track, transcoding, cancellationToken);
    /// <inheritdoc/>
    public void Dispose() => http.Dispose();
}
