namespace Pookie.SoundCloud;

/// <summary>Editable playlist snapshot with optional optimistic track-order checking</summary>
/// <param name="UserId">Account acting on the resource</param>
/// <param name="PlaylistId">Numeric identifier of the target playlist</param>
/// <param name="Title">Display title</param>
/// <param name="Description">Playlist description, possibly empty</param>
/// <param name="Sharing">Public or private visibility</param>
/// <param name="TrackIds">Replacement order, or null to leave tracks unchanged</param>
/// <param name="ExpectedTrackIds">Original order to compare before writing, or null to skip the comparison</param>
/// <param name="Metadata">Optional changes to additional fields</param>
public sealed record PlaylistUpdateRequest(long UserId, long PlaylistId, string Title, string Description, string Sharing,
    long[]? TrackIds = null, long[]? ExpectedTrackIds = null, PlaylistMetadataUpdate? Metadata = null)
{
    /// <summary>Validates metadata, visibility and the optional ordered track lists</summary>
    /// <returns>True if all required fields meet the protocol constraints</returns>
    public bool IsValid() => UserId is > 0 and <= 9007199254740991 && PlaylistId is > 0 and <= 9007199254740991 &&
        Title is { Length: > 0 and <= 255 } && Title == Title.Trim() && !Title.Any(char.IsControl) &&
        Description is { Length: <= 4000 } && !Description.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')) &&
        Sharing is "public" or "private" && (Metadata == null || Metadata.IsValid()) &&
        (TrackIds == null || TrackIds.Length <= 500 && TrackIds.All(id => id is > 0 and <= 9007199254740991)) &&
        (ExpectedTrackIds == null || ExpectedTrackIds.Length <= 500 && ExpectedTrackIds.All(id => id is > 0 and <= 9007199254740991));
}
