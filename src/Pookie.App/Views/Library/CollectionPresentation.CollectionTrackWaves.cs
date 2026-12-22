using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class CollectionPresentation
{
    internal readonly SharedGlassSheenRaster CollectionWaveButtonSheen = new();

    private ItemsControl CreateCollectionTrackWaves()
    {
        var result = ShellAppearance.ViewportList().Items(Array.Empty<CollectionTrackEntry>(), entry => entry.Track.Title)
            .ItemsLayout(new RowsLayout { ItemHeight = TrackRowLayout.Stride }).Background(Color.Transparent).BorderThickness(0).Padding(0)
            .ItemPadding(new Thickness(0, 0, 0, TrackRowLayout.Gap)).IsVisible(false);
        result.ItemTemplate = new DelegateTemplate<CollectionTrackEntry>(context =>
        {
            LikedTrackRow row = null!;
            row = Ui.Rows.CreateLibraryTrackRow(track => Ui.Runtime.Run(() => PlayCollectionTrackAsync(track, CollectionWaveRows[row.Root].Position)),
                (track, fraction) => Ui.Runtime.Run(() => SeekCollectionTrackAsync(track, CollectionWaveRows[row.Root].Position, fraction)), recycleBuffers: true);
            ConfigureScrollingWaveRow(row);
            CollectionWaveRows.Add(row.Root, (row, -1));
            Ui.DialogsView.Edits.AttachTrackEdits(row.Root, () => row.Track, () => CollectionWaveRows[row.Root].Position);
            context.Register("row", row.Root); return row.Root;
        }, (_, entry, _, context) =>
        {
            var row = CollectionWaveRows[context.Get<Grid>("row")].Row;
            CollectionWaveRows[row.Root] = (row, entry.Position);
            Ui.Rows.BindLibraryTrackRow(row, entry.Track);
        }, (_, _, _, context) =>
        {
            var row = CollectionWaveRows[context.Get<Grid>("row")].Row;
            Ui.Rows.ClearLibraryTrackRow(row); CollectionWaveRows[row.Root] = (row, -1);
        });
        return result;
    }

    internal void ConfigureScrollingWaveRow(LikedTrackRow row)
    {
        if (OperatingSystem.IsLinux())
        {
            row.Root.CacheMode = new BitmapCache();
            row.ShareButtonSheen(CollectionWaveButtonSheen);
        }
        else if (!OperatingSystem.IsWindows()) return;
        row.PauseHoverOnScroll = true;
        RefreshWaveRowMotion(row);
    }

    private void RefreshWaveRowMotion(LikedTrackRow row)
    {
        var paused = LibraryPointerPaused;
        row.SetHoverPaused(paused);
        if (Ui.Artwork.Covers.Layers.TryGetValue(row.Cover, out var cover)) cover.SetLoadingMotionPaused(paused);
    }

    internal async Task SeekCollectionTrackAsync(SoundCloudTrack track, int position, double fraction)
    {
        if (!Ui.Likes.IsCurrentTrack(track))
        { Ui.Queue.SetQueue(track, position); await Ui.Playback.PlayAsync(track); }
        if (Ui.PlaybackState.CurrentTrack?.Id == track.Id) await Ui.Rows.SeekLikedTrackAsync(track, fraction);
    }
}
