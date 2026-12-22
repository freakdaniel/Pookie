using Pookie.Localization;
namespace Pookie.SoundCloud;

/// <summary>Creation succeeded but the follow-up read failed. Verify the playlist before creating another.</summary>
/// <param name="playlistId">ID returned by the successful creation request.</param>
/// <param name="innerException">Failure encountered while confirming the playlist.</param>
public sealed class PlaylistCreationUnconfirmedException(long playlistId, Exception innerException)
    : Exception(UiText.Get("playlist.create.checkBeforeRetry"), innerException)
{
    /// <summary>Identifier returned by the successful creation request. Check it before retrying.</summary>
    public long PlaylistId { get; } = playlistId;
}
