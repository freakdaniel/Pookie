using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ProfilePresentation
{
    private long renderedUserPublicationGeneration;
    internal readonly List<Image> UserPublicationCovers = [];
    private readonly List<(LibraryItem Item, Image Icon)> userPlaylistPlayIcons = [];

    private LikedTrackRow CreateUserTrackRow(bool publication = false, bool pooled = false,
        Func<TextBlock, FrameworkElement>? byline = null)
    {
        var row = Ui.Rows.CreateTrackRow(track => Ui.Runtime.Run(() => PlayUserTrackAsync(track)), (track, fraction) => Ui.Runtime.Run(() => SeekUserTrackAsync(track, fraction)),
            publication ? TrackRowAppearance.Publication : TrackRowAppearance.ProfileTrack, pooled, byline);
        Ui.ConfigureScrollingWaveRow(row);
        return row;
    }

    private static bool UserItemVisible(LibraryItem item) => item.Playlist == null || PlaylistMetadata.TrackCount(item.Playlist) > 0;

    internal async Task PlayUserPlaylistTrackAsync(LibraryItem item, SoundCloudTrack track)
    {
        var request = Ui.Library.BeginCollectionPlayback();
        if (Ui.Likes.IsCurrentTrack(track)) { await Ui.Playback.ToggleAsync(); return; }
        var session = Ui.Runtime.Api.Session; var sourceVersion = Ui.Queue.State.SourceVersion; var generation = Ui.PlaybackState.PlayGeneration;
        var detail = Ui.LibraryView.State.Details.GetValueOrDefault(item.Key) ?? await Ui.Runtime.Api.GetCollectionDetailAsync(item, Ui.Runtime.Lifetime.Token);
        if (Ui.Runtime.IsDisposed || request != Ui.Library.CollectionPlaybackRequest || Ui.Runtime.Api.Session != session || Ui.Queue.State.SourceVersion != sourceVersion || Ui.PlaybackState.PlayGeneration != generation) return;
        Ui.LibraryView.State.Details[item.Key] = detail;
        Ui.Queue.StartQueueContext(PlaybackContexts.FromCollection(detail), detail.Tracks.Tracks, track);
        await Ui.Playback.PlayAsync(track);
    }
}
