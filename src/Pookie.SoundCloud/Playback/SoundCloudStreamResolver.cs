using Pookie.Localization;
namespace Pookie.SoundCloud;

/// <summary>Supplies metadata through one transport. The player consumes the resulting CDN address directly</summary>
public interface ISoundCloudPlaybackSource
{
    /// <summary>Loads fresh metadata for the numeric track ID through this source's transport</summary>
    /// <param name="id">Recording identifier</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>Recording matching the identifier</returns>
    Task<SoundCloudTrack> GetTrackAsync(long id, CancellationToken cancellationToken = default);
    /// <summary>Resolves a particular encoding to a playback URL, or returns null when unusable</summary>
    /// <param name="track">Recording associated with the selected transcoding</param>
    /// <param name="transcoding">Audio format to resolve</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>Resolved stream, or null when the format is unavailable</returns>
    Task<SoundCloudStream?> ResolveTranscodingAsync(SoundCloudTrack track, Transcoding transcoding, CancellationToken cancellationToken = default);
}

/// <summary>Track metadata paired with a validated full-length stream</summary>
/// <param name="Track">Associated track metadata</param>
/// <param name="Stream">Usable stream for the resolved track</param>
public sealed record ResolvedPlayback(SoundCloudTrack Track, SoundCloudStream Stream)
{
    /// <summary>True when a fallback source supplied the playable track</summary>
    public bool UsedRegionalSource { get; init; }
    /// <summary>Reports the track ID and stream protocol without credentials</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => $"Resolved SoundCloud track {Track.Id} ({Stream.Protocol}; credentials redacted)";
}

/// <summary>Resolves track identity and a usable media stream together</summary>
public interface ISoundCloudPlaybackResolver
{
    /// <summary>Resolves a full-length stream in the requested protocol order. Preview clips are excluded</summary>
    /// <param name="trackId">Positive numeric track ID</param>
    /// <param name="cancellationToken">Cancels resolution between or during source requests</param>
    /// <param name="protocols">Allowed protocols in preference order, or null for the default order</param>
    /// <exception cref="SoundCloudException">No playable full-length stream could be resolved</exception>
    /// <returns>Playback source selected from the permitted formats</returns>
    Task<ResolvedPlayback> ResolveAsync(long trackId, CancellationToken cancellationToken = default, string[]? protocols = null);
}

/// <summary>Tries the primary and regional sources in order to locate a playable recording</summary>
/// <param name="primary">First source queried for metadata and streams</param>
/// <param name="regionalSources">Additional sources in preferred order</param>
public sealed class SoundCloudStreamResolver(ISoundCloudPlaybackSource primary, params ISoundCloudPlaybackSource[] regionalSources) : ISoundCloudPlaybackResolver
{
    /// <summary>Additional resolver consulted after a regional restriction or preview-only result</summary>
    public ISoundCloudPlaybackResolver? RegionalResolver { get; init; }
    /// <summary>Checks the active account before resolving Go+ recordings on the primary source</summary>
    public Func<bool>? HasGoPlus { get; init; }
    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">No playable source could be resolved for this track</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested</exception>
    /// <exception cref="ArgumentOutOfRangeException">The track identifier is not positive</exception>
    public async Task<ResolvedPlayback> ResolveAsync(long trackId, CancellationToken cancellationToken = default, string[]? protocols = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(trackId);
        protocols ??= ["progressive", "hls", "ctr-encrypted-hls", "cbc-encrypted-hls"];
        var blocked = false;
        var protectedAvailable = false;
        var preview = false;
        var regionalFailed = false;
        for (var sourceIndex = -1; sourceIndex < regionalSources.Length; sourceIndex++)
        {
            var source = sourceIndex < 0 ? primary : regionalSources[sourceIndex];
            var regional = sourceIndex >= 0;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                SoundCloudTrack track;
                try
                {
                    track = !regional && RegionalResolver != null && primary is SoundCloudWebClient api
                        ? await api.ReadTrackAsync(trackId, true, cancellationToken).ConfigureAwait(false)
                        : await source.GetTrackAsync(trackId, cancellationToken).ConfigureAwait(false);
                }
                catch (SoundCloudException error) when (!error.RequiresBrowserVerification && error.StatusCode is 404 or 410)
                { throw new SoundCloudException(error.Message, error.StatusCode, trackUnavailable: true); }
                if (track.Id != trackId) throw new SoundCloudException(UiText.Get("audio.resolver.trackMismatch"));
                // A regional source cannot establish the signed-in listener's entitlement.
                if (track.IsGoPlus)
                {
                    if (regional || HasGoPlus?.Invoke() != true)
                        throw new SoundCloudException(UiText.Get("audio.stream.goPlusRequired"), trackUnavailable: true);
                    if (track.Access is "blocked" or "preview" || track.Policy is "BLOCK" or "SNIP")
                        throw new SoundCloudException(UiText.Get("audio.stream.fullUnavailable"), trackUnavailable: true);
                }
                if (track.Access == "blocked" || track.Policy == "BLOCK") { blocked = true; continue; }
                if (track.Access == "preview" || track.Policy == "SNIP")
                { preview = true; continue; }
                var full = (track.Media?.Transcodings ?? []).Where(t => !t.Snipped &&
                    !string.IsNullOrEmpty(t.Url) && !t.Url.Contains("/preview", StringComparison.OrdinalIgnoreCase) &&
                    t.Format?.Protocol is "progressive" or "hls" or "ctr-encrypted-hls" or "cbc-encrypted-hls").ToArray();
                protectedAvailable |= full.Any(t => t.Format!.Protocol.Contains("encrypted", StringComparison.Ordinal));
                foreach (var transcoding in full.Where(t => protocols.Contains(t.Format!.Protocol, StringComparer.Ordinal))
                    .OrderBy(t => Array.IndexOf(protocols, t.Format!.Protocol))
                    .ThenBy(t => t.Format!.MimeType?.Contains("mpeg", StringComparison.OrdinalIgnoreCase) == true ? 0 : 1))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var stream = await source.ResolveTranscodingAsync(track, transcoding, cancellationToken);
                        if (!IsPlayable(stream, protocols)) continue;
                        cancellationToken.ThrowIfCancellationRequested();
                        return new(track, stream!) { UsedRegionalSource = regional };
                    }
                    catch (SoundCloudException error) when (!error.RequiresBrowserVerification && error.StatusCode is 403 or 404) { continue; }
                }
                if (track.IsGoPlus) break;
            }
            catch (SoundCloudException) when (regional) { regionalFailed = true; }
            catch (HttpRequestException) when (regional) { regionalFailed = true; }
            catch (OperationCanceledException) when (regional && !cancellationToken.IsCancellationRequested) { regionalFailed = true; }
        }
        if (RegionalResolver != null && (blocked || preview))
        {
            try
            {
                var result = await RegionalResolver.ResolveAsync(trackId, cancellationToken, protocols).ConfigureAwait(false);
                if (result.Track.Id != trackId || result.Track.IsGoPlus || result.Track.Access is "blocked" or "preview" || result.Track.Policy is "BLOCK" or "SNIP" ||
                    !IsPlayable(result.Stream, protocols)) throw new SoundCloudException(UiText.Get("audio.region.unconfirmedStream"));
                cancellationToken.ThrowIfCancellationRequested();
                return result with { UsedRegionalSource = true };
            }
            catch (SoundCloudException) { regionalFailed = true; }
            catch (HttpRequestException) { regionalFailed = true; }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { regionalFailed = true; }
        }
        cancellationToken.ThrowIfCancellationRequested();
        throw new SoundCloudException(regionalFailed ? UiText.Get("audio.region.connectionUnavailable")
            : preview ? UiText.Get("audio.stream.previewOnly")
            : blocked ? UiText.Get("audio.region.trackRestricted")
            : protectedAvailable ? UiText.Get("drm.stream.missingAuthorization")
            : UiText.Get("audio.stream.fullUnavailable"), trackUnavailable: (blocked || preview) && !regionalFailed);
    }

    private static bool IsPlayable(SoundCloudStream? stream, string[] protocols) => stream != null && SoundCloudWebClient.IsPlaybackUri(stream.Uri) &&
        protocols.Contains(stream.Protocol, StringComparer.Ordinal) && (!stream.Protected || stream.LicenseAuthToken is { Length: > 0 and <= 16384 } license &&
            !license.Any(c => c < 32 || c == 127));
}
