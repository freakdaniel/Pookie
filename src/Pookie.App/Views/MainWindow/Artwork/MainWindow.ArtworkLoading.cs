using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private const int CompactCoverSize = CompactTrackRow.CoverSize;

    private int FirstArtworkCount(bool preview = false, bool rows = false, double stride = 196) => preview ? 6 :
        rows ? Math.Max(1, (int)Math.Ceiling(Math.Max(196, Window.ClientSize.Height - 240) / stride)) :
        libraryColumns * Math.Max(1, (int)Math.Ceiling(Math.Max(200, Window.ClientSize.Height - 240) / (likedArtworkSize + 90)));

    private async Task PrepareTrackArtworkAsync(IEnumerable<SoundCloudTrack> items, CancellationToken token,
        bool preview = false, TrackViewMode mode = TrackViewMode.Cards)
    {
        var first = items.Take(FirstArtworkCount(preview, mode != TrackViewMode.Cards, mode == TrackViewMode.List ? 64 : 196));
        var side = artworkLoader.CompactArtworkSide(CompactCoverSize);
        var requests = mode == TrackViewMode.List
            ? first.Select(track => artworkLoader.CompactArtworkAsync(track.ArtworkUrl ?? track.User?.AvatarUrl, side, artworkLoader.LibraryCoverCache.GetValueOrDefault(track.Id)))
            : first.Select(artworkLoader.GetLibraryArtworkAsync);
        await Task.WhenAll(requests).WaitAsync(token);
    }

    private async Task PrepareCollectionArtworkAsync(IEnumerable<LibraryItem> items, CancellationToken token, bool preview = false, bool rows = false)
    {
        await Task.WhenAll(items.Take(FirstArtworkCount(preview, rows)).Select(artworkLoader.GetCollectionArtworkAsync)).WaitAsync(token);
    }

    private void RefreshCachedCollectionArtwork()
    {
        // Retained cards may have been bound before another page loaded the cover.
        foreach (var card in collectionCards.Values)
            if (artworkLoader.CachedCollectionArtwork(card.Item) is { } source)
                covers.SetCollectionArtwork(card.Cover, card.Item, source, finished: true);
    }
}
