using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private ItemsControl CreateCollectionTrackCards()
    {
        var grid = new ItemsControl().Items(Array.Empty<CollectionTrackEntry>(), entry => entry.Track.Title)
            .Background(Color.Transparent).BorderThickness(0).Padding(0).ItemPadding(new Thickness(0, 0, 24, 0))
            .ItemsLayout(new WrapLayout { ItemWidth = collectionTrackArtworkSize + 24, ItemHeight = collectionTrackArtworkSize + 90 }).IsVisible(false);
        grid.ItemTemplate = new DelegateTemplate<CollectionTrackEntry>(context =>
        {
            LikedTrackTile tile = null!;
            tile = new(this, track => Run(() => PlayCollectionTrackAsync(track, collectionTrackTiles[tile.Root].Position)),
                track => Run(() => OpenTrackFromRowAsync(track, tile.Root)), "music-notes",
                pauseHover: OperatingSystem.IsLinux() ? () => LibraryPointerPaused : null);
            if (OperatingSystem.IsLinux()) tile.Root.CacheMode = new BitmapCache();
            tile.SetSize(collectionTrackArtworkSize);
            collectionTrackTiles.Add(tile.Root, (tile, -1));
            AttachTrackQueueMenu(tile.Root, () => tile.Track, extraActions: true);
            AttachPlaylistTrackEdits(tile.Root, () => tile.Track, () => collectionTrackTiles[tile.Root].Position);
            AttachTrackTitle(tile.Title, () => tile.Track);
            context.Register("tile", tile.Root); return tile.Root;
        }, (_, entry, _, context) =>
        {
            var tile = collectionTrackTiles[context.Get<Button>("tile")].Tile;
            tile.Reset(); tile.Track = entry.Track;
            collectionTrackTiles[tile.Root] = (tile, entry.Position);
            tile.Title.Text = entry.Track.Title; tile.Author.Text = entry.Track.Author;
            tile.SetSize(collectionTrackArtworkSize);
            likedArtworkTracks[tile.Cover] = (entry.Track.Id, entry.Track.ArtworkUrl ?? entry.Track.User?.AvatarUrl);
            SetCardArtwork(tile.Cover, libraryCoverCache.GetValueOrDefault(entry.Track.Id), entry.Track.ArtworkUrl ?? entry.Track.User?.AvatarUrl);
            Run(() => LoadLikedArtworkAsync(tile.Cover, entry.Track));
            RefreshCollectionTrackTile(tile, entry.Position, animate: false);
        }, (_, _, _, context) =>
        {
            var tile = collectionTrackTiles[context.Get<Button>("tile")].Tile;
            tile.Track = null; tile.Reset(); ClearCardArtwork(tile.Cover);
            likedArtworkTracks.Remove(tile.Cover);
            collectionTrackTiles[tile.Root] = (tile, -1);
        });
        grid.SizeChanged += e =>
        {
            if (e.NewSize.Width <= 0) return;
            var columns = Math.Clamp((int)Math.Floor((e.NewSize.Width + 24) / 194), 1, 6);
            var cell = Math.Floor(e.NewSize.Width / columns);
            var size = Math.Max(80, cell - 24);
            if (Math.Abs(size - collectionTrackArtworkSize) < .1) return;
            collectionTrackArtworkSize = size;
            grid.ItemsLayout(new WrapLayout { ItemWidth = cell, ItemHeight = size + 90 });
            foreach (var (tile, _) in collectionTrackTiles.Values) tile.SetSize(size);
        };
        return grid;
    }

    private void RefreshCollectionTrackTile(LikedTrackTile tile, int position, bool animate = true) =>
        tile.SetPlaying(IsCurrentTrack(tile.Track), isPlaying.Value, animate);

    private void ClearCollectionTrackViews()
    {
        SetPageItems(collectionTrackList, Array.Empty<CollectionTrackEntry>(), LoadingRowStyle.Compact);
        SetPageItems(collectionTrackCards, Array.Empty<CollectionTrackEntry>(), LoadingRowStyle.Card);
        SetPageItems(collectionTrackWaves, Array.Empty<CollectionTrackEntry>(), LoadingRowStyle.Waveform);
        collectionTrackList.IsVisible = collectionMode.Value == TrackViewMode.List;
        collectionTrackCards.IsVisible = collectionMode.Value == TrackViewMode.Cards;
        collectionTrackWaves.IsVisible = collectionMode.Value == TrackViewMode.Waveform;
    }
}
