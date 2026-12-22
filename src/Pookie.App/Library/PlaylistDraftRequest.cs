using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Builds a partial update without replacing unseen tracks in a paginated playlist.</summary>
internal static class PlaylistDraftRequest
{
    internal static bool HasAllTracks(SoundCloudPlaylist playlist) =>
        playlist.TrackPagesComplete && playlist.Tracks.Length == playlist.TrackCount;

    internal static PlaylistUpdateRequest Create(long account, SoundCloudPlaylist playlist, string title,
        string description, bool isPrivate, IEnumerable<SoundCloudTrack> tracks, PlaylistMetadataUpdate metadata)
    {
        long[]? ids = null, original = null;
        if (HasAllTracks(playlist))
        {
            var order = tracks.Select(track => track.Id).ToArray();
            if (!order.SequenceEqual(playlist.Tracks.Select(track => track.Id)))
            {
                ids = order;
                original = playlist.Tracks.Select(track => track.Id).ToArray();
            }
        }
        return new(account, playlist.Id, title.Trim(), description, isPrivate ? "private" : "public",
            ids, original, metadata.HasChanges() ? metadata : null);
    }
}
