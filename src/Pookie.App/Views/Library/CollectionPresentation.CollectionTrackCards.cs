using Aprillz.MewUI.Controls;
using Aprillz.MewUI;

namespace Pookie.App;

internal sealed partial class CollectionPresentation
{
    private ItemsControl CreateCollectionTrackCards()
    {
        var grid = new ItemsControl().Items(Array.Empty<CollectionTrackEntry>(), entry => entry.Track.Title)
            .Background(Color.Transparent).BorderThickness(0).Padding(0).ItemPadding(new Thickness(0, 0, 24, 0))
            .ItemsLayout(new WrapLayout { ItemWidth = collectionTrackArtworkSize + 24, ItemHeight = collectionTrackArtworkSize + 90 }).IsVisible(false);
        grid.ItemTemplate = new DelegateTemplate<CollectionTrackEntry>(context =>
        {
            LikedTrackTile tile = null!;
            tile = Ui.Likes.CreateTrackTile(track => Ui.Runtime.Run(() => PlayCollectionTrackAsync(track, CollectionTrackTiles[tile.Root].Position)),
                track => Ui.Runtime.Run(() => Ui.OpenTrackFromRowAsync(track, tile.Root)), "music-notes",
                pauseHover: OperatingSystem.IsLinux() ? () => LibraryPointerPaused : null);
            tile.SetSize(collectionTrackArtworkSize);
            CollectionTrackTiles.Add(tile.Root, (tile, -1));
            Ui.RowState.Menu.Attach(tile.Root, () => tile.Track, extraActions: true);
            Ui.DialogsView.Edits.AttachTrackEdits(tile.Root, () => tile.Track, () => CollectionTrackTiles[tile.Root].Position);
            Ui.AttachTrackTitle(tile.Title, () => tile.Track);
            context.Register("tile", tile.Root); return tile.Root;
        }, (_, entry, _, context) =>
        {
            var tile = CollectionTrackTiles[context.Get<Button>("tile")].Tile;
            tile.Reset(); tile.Track = entry.Track;
            tile.PlaybackButton.IsEnabled = Ui.Queue.State.CanPlay(entry.Track);
            CollectionTrackTiles[tile.Root] = (tile, entry.Position);
            tile.Title.Text = entry.Track.Title; tile.Author.Text = entry.Track.Author;
            tile.SetSize(collectionTrackArtworkSize);
            Ui.Likes.LikedArtworkTracks[tile.Cover] = (entry.Track.Id, entry.Track.ArtworkUrl ?? entry.Track.User?.AvatarUrl);
            Ui.Artwork.Covers.SetCardArtwork(tile.Cover, Ui.Artwork.Loader.LibraryCoverCache.GetValueOrDefault(entry.Track.Id), entry.Track.ArtworkUrl ?? entry.Track.User?.AvatarUrl);
            Ui.Runtime.Run(() => Ui.Likes.LoadLikedArtworkAsync(tile.Cover, entry.Track));
            RefreshCollectionTrackTile(tile, animate: false);
        }, (_, _, _, context) =>
        {
            var tile = CollectionTrackTiles[context.Get<Button>("tile")].Tile;
            tile.Track = null; tile.Reset(); Ui.Artwork.Covers.ClearCardArtwork(tile.Cover);
            Ui.Likes.LikedArtworkTracks.Remove(tile.Cover);
            CollectionTrackTiles[tile.Root] = (tile, -1);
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
            foreach (var (tile, _) in CollectionTrackTiles.Values) tile.SetSize(size);
        };
        return grid;
    }

    private void RefreshCollectionTrackTile(LikedTrackTile tile, bool animate = true) =>
        tile.SetPlaying(Ui.Likes.IsCurrentTrack(tile.Track), Ui.PlaybackState.IsPlaying.Value, animate);

    internal void ClearCollectionTrackViews()
    {
        Ui.Lists.SetPageItems(CollectionTrackList, Array.Empty<CollectionTrackEntry>(), LoadingRowStyle.Compact);
        Ui.Lists.SetPageItems(CollectionTrackCards, Array.Empty<CollectionTrackEntry>(), LoadingRowStyle.Card);
        Ui.Lists.SetPageItems(CollectionTrackWaves, Array.Empty<CollectionTrackEntry>(), LoadingRowStyle.Waveform);
        CollectionTrackList.IsVisible = Ui.LibraryView.State.CollectionMode.Value == TrackViewMode.List;
        CollectionTrackCards.IsVisible = Ui.LibraryView.State.CollectionMode.Value == TrackViewMode.Cards;
        CollectionTrackWaves.IsVisible = Ui.LibraryView.State.CollectionMode.Value == TrackViewMode.Waveform;
    }
}
