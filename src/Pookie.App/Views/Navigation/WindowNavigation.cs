using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;

namespace Pookie.App;

internal sealed class WindowNavigation
{
    internal NavigationController<NavigationRoute, NavigationSnapshot> History { get; set; } = null!;
    internal long NavigationGeneration => History.Generation;
    internal IReadOnlyList<NavigationController<NavigationRoute, NavigationSnapshot>.Entry> NavigationHistory => History.History;
    internal PageCoordinator PageCoordinator { get; set; } = null!;
    internal readonly Dictionary<ScrollViewer, SmoothScroll> SmoothScrolls = [];
    internal LibraryLoadingView HomeLoadingView { get; set; } = null!;
    internal readonly PageLoadHistory Pagination = new();
    internal readonly ObservableValue<bool> PaginationLoading = new(false);
    internal readonly ObservableValue<Page> CurrentPage = new(Page.Home);
    internal readonly ObservableValue<string> Eyebrow = new(UiText.Get("home.discover.eyebrow"));
    internal readonly ObservableValue<string> Heading = new(UiText.Get("search.music.heading"));
    internal readonly ObservableValue<string> Status = new(UiText.Get("common.loading"));
}
