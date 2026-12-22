using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ArtworkPresentation
{
    private int FirstArtworkCount(bool preview = false, bool rows = false, double stride = 196) => preview ? 6 :
        rows ? Math.Max(1, (int)Math.Ceiling(Math.Max(196, Ui.Runtime.Window.ClientSize.Height - 240) / stride)) :
        Ui.LikesState.LibraryColumns * Math.Max(1, (int)Math.Ceiling(Math.Max(200, Ui.Runtime.Window.ClientSize.Height - 240) / (Ui.LikesState.LikedArtworkSize + 90)));

    internal async Task PrepareTrackArtworkAsync(IEnumerable<SoundCloudTrack> items, CancellationToken token,
        bool preview = false, TrackViewMode mode = TrackViewMode.Cards)
    {
        var first = items.Take(FirstArtworkCount(preview, mode != TrackViewMode.Cards, mode == TrackViewMode.List ? 64 : 196));
        var side = Loader.CompactArtworkSide(CompactTrackRow.CoverSize);
        var requests = mode == TrackViewMode.List
            ? first.Select(track => Loader.CompactArtworkAsync(track.ArtworkUrl ?? track.User?.AvatarUrl, side, Loader.LibraryCoverCache.GetValueOrDefault(track.Id)))
            : first.Select(Loader.GetLibraryArtworkAsync);
        await Task.WhenAll(requests).WaitAsync(token);
    }

    internal async Task PrepareCollectionArtworkAsync(IEnumerable<LibraryItem> items, CancellationToken token, bool preview = false, bool rows = false)
    {
        await Task.WhenAll(items.Take(FirstArtworkCount(preview, rows)).Select(Loader.GetCollectionArtworkAsync)).WaitAsync(token);
    }

    internal void RefreshCachedCollectionArtwork()
    {
        // Retained cards may have been bound before another page loaded the cover.
        foreach (var card in Ui.LibraryView.CollectionCards.Values)
            if (Loader.CachedCollectionArtwork(card.Item) is { } source)
                Covers.SetCollectionArtwork(card.Cover, card.Item, source, finished: true);
    }
}
