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
            tile = CreateTrackTile(track => Run(() => PlayCollectionTrackAsync(track, collectionTrackTiles[tile.Root].Position)),
                track => Run(() => OpenTrackFromRowAsync(track, tile.Root)), "music-notes",
                pauseHover: OperatingSystem.IsLinux() ? () => LibraryPointerPaused : null);
            tile.SetSize(collectionTrackArtworkSize);
            collectionTrackTiles.Add(tile.Root, (tile, -1));
            trackMenu.Attach(tile.Root, () => tile.Track, extraActions: true);
            playlistEdits.AttachTrackEdits(tile.Root, () => tile.Track, () => collectionTrackTiles[tile.Root].Position);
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
            covers.SetCardArtwork(tile.Cover, artworkLoader.LibraryCoverCache.GetValueOrDefault(entry.Track.Id), entry.Track.ArtworkUrl ?? entry.Track.User?.AvatarUrl);
            Run(() => LoadLikedArtworkAsync(tile.Cover, entry.Track));
            RefreshCollectionTrackTile(tile, entry.Position, animate: false);
        }, (_, _, _, context) =>
        {
            var tile = collectionTrackTiles[context.Get<Button>("tile")].Tile;
            tile.Track = null; tile.Reset(); covers.ClearCardArtwork(tile.Cover);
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
        collectionTrackList.IsVisible = libraryState.CollectionMode.Value == TrackViewMode.List;
        collectionTrackCards.IsVisible = libraryState.CollectionMode.Value == TrackViewMode.Cards;
        collectionTrackWaves.IsVisible = libraryState.CollectionMode.Value == TrackViewMode.Waveform;
    }
}
