using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly SharedGlassSheenRaster collectionWaveButtonSheen = new();

    private ItemsControl CreateCollectionTrackWaves()
    {
        var result = ViewportList().Items(Array.Empty<CollectionTrackEntry>(), entry => entry.Track.Title)
            .ItemsLayout(new RowsLayout { ItemHeight = TrackRowLayout.Stride }).Background(Color.Transparent).BorderThickness(0).Padding(0)
            .ItemPadding(new Thickness(0, 0, 0, TrackRowLayout.Gap)).IsVisible(false);
        result.ItemTemplate = new DelegateTemplate<CollectionTrackEntry>(context =>
        {
            LikedTrackRow row = null!;
            row = CreateLibraryTrackRow(track => Run(() => PlayCollectionTrackAsync(track, collectionWaveRows[row.Root].Position)),
                (track, fraction) => Run(() => SeekCollectionTrackAsync(track, collectionWaveRows[row.Root].Position, fraction)), recycleBuffers: true);
            ConfigureScrollingWaveRow(row);
            collectionWaveRows.Add(row.Root, (row, -1));
            playlistEdits.AttachTrackEdits(row.Root, () => row.Track, () => collectionWaveRows[row.Root].Position);
            context.Register("row", row.Root); return row.Root;
        }, (_, entry, _, context) =>
        {
            var row = collectionWaveRows[context.Get<Grid>("row")].Row;
            collectionWaveRows[row.Root] = (row, entry.Position);
            BindLibraryTrackRow(row, entry.Track);
        }, (_, _, _, context) =>
        {
            var row = collectionWaveRows[context.Get<Grid>("row")].Row;
            ClearLibraryTrackRow(row); collectionWaveRows[row.Root] = (row, -1);
        });
        return result;
    }

    private void ConfigureScrollingWaveRow(LikedTrackRow row)
    {
        if (OperatingSystem.IsLinux())
        {
            row.Root.CacheMode = new BitmapCache();
            row.ShareButtonSheen(collectionWaveButtonSheen);
        }
        else if (!OperatingSystem.IsWindows()) return;
        row.PauseHoverOnScroll = true;
        RefreshWaveRowMotion(row);
    }

    private void RefreshWaveRowMotion(LikedTrackRow row)
    {
        var paused = LibraryPointerPaused;
        row.SetHoverPaused(paused);
        if (covers.Layers.TryGetValue(row.Cover, out var cover)) cover.SetLoadingMotionPaused(paused);
    }

    private async Task SeekCollectionTrackAsync(SoundCloudTrack track, int position, double fraction)
    {
        if (!IsCurrentTrack(track))
        { SetQueue(track, position); await PlayAsync(track); }
        if (current?.Id == track.Id) await SeekLikedTrackAsync(track, fraction);
    }
}
