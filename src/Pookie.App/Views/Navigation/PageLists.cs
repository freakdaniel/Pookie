using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed class PageLists(LikedTrackState likes)
{
    internal readonly Dictionary<ScrollableItemsBase, PaginationItems> PageItems = [];
    internal readonly List<(LibrarySkeleton Skeleton, PaginationItems Source)> PageSkeletons = [];
    internal void SetPageItems<T>(ScrollableItemsBase control, IEnumerable<T> items, LoadingRowStyle style,
        Func<object, object, bool>? equal = null, IReadOnlyList<int>? statColumns = null)
    {
        if (!PageItems.TryGetValue(control, out var source))
        {
            if (control is not ItemsControl grid || grid.ItemTemplate is not { } template)
                throw new InvalidOperationException("Set an item template before enabling pagination.");
            source = new PaginationItems(style, PageItemKey, equal); PageItems[control] = source;
            grid.ItemTemplate = new PaginationTemplate(template, CreateSkeleton);
            grid.ItemsSource = source.View;

            LibrarySkeleton CreateSkeleton()
            {
                var skeleton = new LibrarySkeleton { StatColumns = statColumns };
                skeleton.ConfigureLoadingRow(likes.LikedArtworkSize, likes.LibraryColumns, source.Style);
                PageSkeletons.Add((skeleton, source));
                return skeleton;
            }
        }
        source.Style = style;
        source.SetData(items.Cast<object>());
    }
    internal static object PageItemKey(object item) => item switch
    {
        Pookie.SoundCloud.SoundCloudTrack track => ("track", track.Id),
        CollectionTrackEntry entry => ("collection-track", entry.Position),
        Pookie.SoundCloud.LibraryItem entry => entry.Key,
        Pookie.SoundCloud.FeedEntry entry => entry.Key,
        SearchBlock block => (block.Kind, block.Kind switch
        {
            SearchBlockKind.Hero => "hero",
            SearchBlockKind.Cards => block.Items?.FirstOrDefault()?.Key ?? "",
            SearchBlockKind.Track or SearchBlockKind.LibraryTrack => block.Item?.Key ?? "",
            _ => block.Title
        }),
        _ => item
    };
}
