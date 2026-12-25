using Pookie.Localization;
using System.Text.Json;

namespace Pookie.SoundCloud;

/// <summary>Operations advertised by a transport before a user action.</summary>
[Flags]
public enum SoundCloudTransportCapabilities
{
    /// <summary>No supported operations.</summary>
    None = 0,
    /// <summary>Fetch API documents.</summary>
    Read = 1,
    /// <summary>Change a track's like state.</summary>
    TrackLikes = 2,
    /// <summary>Read track metadata and comment threads.</summary>
    TrackDetails = 4,
    /// <summary>Post and delete track comments.</summary>
    Comments = 8,
    /// <summary>Access conversations and messages.</summary>
    Chats = 16,
    /// <summary>Create and edit playlists and their relationships.</summary>
    Playlists = 32,
    /// <summary>Change the user's follow relationships.</summary>
    Following = 64,
    /// <summary>Submit playback history.</summary>
    History = 128,
    /// <summary>Obtain website authorization for a follow request.</summary>
    FollowSigning = 256,
    /// <summary>Change public link availability for generated mixes.</summary>
    SystemPlaylistPrivacy = 512,
    /// <summary>Read the signed-in artist's all-time engagement totals.</summary>
    ArtistInsights = 1024,
    /// <summary>All capabilities understood by this version.</summary>
    All = ArtistInsights | SystemPlaylistPrivacy | Read | TrackLikes | TrackDetails | Comments | Chats | Playlists | Following | History | FollowSigning
}

/// <summary>Session-specific API operations. Optional methods require corresponding capabilities.</summary>
public interface ISoundCloudTransport
{
    /// <summary>Features offered by this adapter. Check the flags before presenting optional actions.</summary>
    /// <remarks>By default only reads and track likes are advertised.</remarks>
    SoundCloudTransportCapabilities Capabilities => SoundCloudTransportCapabilities.Read | SoundCloudTransportCapabilities.TrackLikes;
    /// <summary>Changes public link availability for a personalized system playlist.</summary>
    /// <exception cref="NotSupportedException">The adapter does not implement this operation.</exception>
    Task SetSystemPlaylistPublicAsync(string urn, bool isPublic, CancellationToken token = default) =>
        throw new NotSupportedException("This transport does not support system playlist privacy.");
    /// <summary>Applies one playlist edit and returns the server response for confirmation.</summary>
    /// <returns>A JSON document owned by the caller. Dispose it after reading.</returns>
    /// <exception cref="NotSupportedException">The adapter does not implement this operation.</exception>
    Task<JsonDocument> EditPlaylistAsync(PlaylistEditRequest request, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This transport does not support playlist editing.");
    /// <summary>Requests the website's authorization for one follow action without performing the follow.</summary>
    /// <exception cref="NotSupportedException">The adapter does not implement this operation.</exception>
    Task<string> GetFollowSignatureAsync(long userId, long artistId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This transport does not support follow signing.");
    /// <summary>Runs one conversation query or mutation for the signed-in user.</summary>
    /// <returns>A JSON document owned by the caller. Dispose it after reading.</returns>
    /// <exception cref="NotSupportedException">The adapter does not implement this operation.</exception>
    Task<JsonDocument> RequestChatAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This transport does not support chats.");
    /// <summary>Reads the current artist's all-time totals. The caller owns the returned document.</summary>
    Task<JsonDocument> ReadArtistInsightsAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This transport does not support artist insights.");
    /// <summary>Reads JSON from the supplied API endpoint with the current session.</summary>
    /// <returns>A JSON document owned by the caller. Dispose it after reading.</returns>
    Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default);
    /// <summary>Sets the requested track like state for the specified account.</summary>
    Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default);
    /// <summary>Records a qualifying listen, optionally attributing it to a playlist or user context.</summary>
    /// <exception cref="NotSupportedException">The adapter does not implement this operation.</exception>
    Task RecordPlaybackAsync(long trackId, string? contextUrn = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This transport does not support playback history.");
    /// <summary>Adds or removes the signed-in user's track repost.</summary>
    /// <exception cref="NotSupportedException">The adapter does not implement this operation.</exception>
    Task SetRepostedAsync(long trackId, bool reposted, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This transport does not support reposts.");
    /// <summary>Sets the requested playlist like state for the specified account.</summary>
    /// <exception cref="NotSupportedException">The adapter does not implement this operation.</exception>
    Task SetPlaylistLikedAsync(long userId, long playlistId, bool liked, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This transport does not support playlist likes.");
    /// <summary>Adds or removes the signed-in user's playlist repost.</summary>
    /// <exception cref="NotSupportedException">The adapter does not implement this operation.</exception>
    Task SetPlaylistRepostedAsync(long playlistId, bool reposted, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This transport does not support playlist reposts.");
    /// <summary>Follows or unfollows the artist on behalf of the specified user.</summary>
    /// <exception cref="NotSupportedException">The adapter does not implement this operation.</exception>
    Task SetFollowingAsync(long userId, long artistId, bool following, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This transport does not support following.");
    /// <summary>Appends the track to an owned playlist while preserving its existing order.</summary>
    /// <exception cref="NotSupportedException">The adapter does not implement this operation.</exception>
    Task AddToPlaylistAsync(long userId, long playlistId, long trackId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This transport does not support playlist edits.");
    /// <summary>Creates a playlist containing its first track and returns the response for confirmation.</summary>
    /// <returns>A JSON document owned by the caller. Dispose it after reading.</returns>
    /// <exception cref="NotSupportedException">The adapter does not implement this operation.</exception>
    Task<JsonDocument> CreatePlaylistAsync(PlaylistCreateRequest request, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This transport does not support playlist creation.");
    /// <summary>Fetches the requested track details or page of comments or replies.</summary>
    /// <returns>A JSON document owned by the caller. Dispose it after reading.</returns>
    /// <exception cref="NotSupportedException">The adapter does not implement this operation.</exception>
    Task<JsonDocument> ReadTrackAsync(TrackReadRequest request, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This transport does not support track page reads.");
    /// <summary>Creates or deletes a track comment and returns the mutation result.</summary>
    /// <returns>A JSON document owned by the caller. Dispose it after reading.</returns>
    /// <exception cref="NotSupportedException">The adapter does not implement this operation.</exception>
    Task<JsonDocument> WriteCommentAsync(CommentWriteRequest request, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This transport does not support comments.");
}

/// <summary>Checks transport features before dispatching optional requests.</summary>
public static class SoundCloudTransportFeatures
{
    /// <summary>Tests whether the transport advertises every requested capability.</summary>
    public static bool Supports(this ISoundCloudTransport transport, SoundCloudTransportCapabilities capabilities) =>
        (transport.Capabilities & capabilities) == capabilities;

    /// <summary>Throws <see cref="SoundCloudException"/> if any requested capability is missing.</summary>
    public static void Require(this ISoundCloudTransport transport, SoundCloudTransportCapabilities capabilities)
    {
        if (!transport.Supports(capabilities)) throw new SoundCloudException(UiText.Get("soundcloud.transport.actionUnsupported"));
    }
}

/// <summary>Browser-backed transport participating in website session recovery.</summary>
public interface ISoundCloudBrowserTransport : ISoundCloudTransport;

/// <summary>Finishes a listen whose history entry was already acknowledged over HTTP.</summary>
public interface ISoundCloudPlaybackContinuation
{
    /// <summary>Sends only the pending audio event. Never repeats the accepted history write.</summary>
    Task CompletePlaybackAsync(long trackId, string? contextUrn, CancellationToken cancellationToken);
}

/// <summary>Prepares the website session before the native transport retries an operation.</summary>
public interface ISoundCloudSessionVerifier
{
    /// <summary>Refreshes the current account and session without executing the rejected operation.</summary>
    Task PrepareSessionAsync(CancellationToken cancellationToken = default);
}
