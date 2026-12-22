using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class TrackRows
{
    internal LikedTrackRow CreateTrackRow(Action<SoundCloudTrack> select, Action<SoundCloudTrack, double> seek,
        TrackRowAppearance appearance, bool pooled, Func<TextBlock, FrameworkElement>? byline = null)
    {
        var publication = appearance == TrackRowAppearance.Publication;
        LikedTrackRow row = null!;
        row = new LikedTrackRow(select, track => Ui.Runtime.Run(() => Ui.OpenTrackFromRowAsync(track, row.Root)),
            track => Ui.Runtime.Run(() => Ui.Social.ToggleTrackLikeAsync(track)), track => Ui.Runtime.Run(() => Ui.Social.ToggleTrackRepostAsync(track)),
            track => Ui.Runtime.Run(() => Ui.OpenPlaylistPickerAsync(track)), seek, Ui.Artwork.Covers.ArtworkLayer,
            glass: appearance != TrackRowAppearance.ProfileTrack, publication: publication,
            byline: byline, share: Ui.DialogsView.ShareDialog.OpenTrack, recycleBuffers: pooled);
        Ui.RowState.LikedRows.Add(row.Root, row);
        if (publication) row.AddQueueAction(track => Ui.Queue.EnqueueTrack(track, false));
        Ui.RowState.Menu.Attach(row.Root, () => row.Track);
        Ui.AttachTrackTitle(row.Title, () => row.Track);
        Ui.AttachUserLink(row.Author, () => row.Track?.User);
        return row;
    }

    // Every virtualized host uses the same retention policy. Permanent owners
    // release these buffers; unbinding only clears the outgoing track's pixels.
    internal LikedTrackRow CreatePooledLibraryTrackRow(Action<SoundCloudTrack>? select = null,
        Action<SoundCloudTrack, double>? seek = null) => CreateLibraryTrackRow(select, seek, recycleBuffers: true);
}
