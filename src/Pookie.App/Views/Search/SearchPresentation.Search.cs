using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class SearchPresentation
{
    internal readonly ObservableValue<string> SearchHeading = new(UiText.Get("header.search")), SearchStatus = new("");
    internal readonly ObservableValue<bool> SearchLoading = new(false), SearchEmpty = new(false);
    internal readonly ObservableValue<bool> SearchLyricsCredit = new(false);

    internal string SearchPlaybackKey => $"search:{(int)Ui.Navigation.History.Current.Route.Section}:{Ui.Navigation.History.Current.Route.Search ?? Ui.SearchState.Query.Value}";

    internal ItemsControl SearchList { get; private set; } = null!;

    private const double SearchShadowGutter = 14;

    internal int RenderedSearchColumns { get; private set; }

    internal (object Key, double Y, long Generation)? SearchScrollAnchor;

    internal FrameworkElement SearchPage()
    {
        SearchList = new ItemsControl { PookieEstimatedRowHeight = TrackRowLayout.Stride }.Items(Array.Empty<SearchBlock>(), block => block.Title)
            .ItemsLayout(new RowsLayout()).Background(Color.Transparent).BorderThickness(0).Padding(0)
            .ItemPadding(new Thickness(SearchShadowGutter, 0, SearchShadowGutter, 0));
        SearchList.ItemTemplate = SearchResultTemplate();
        SearchList.SizeChanged += e =>
        {
            Ui.Likes.UpdateLikedGridSize(e.NewSize.Width - SearchShadowGutter * 2);
            Ui.SearchState.SearchLayoutPending = true;
        };
        Ui.SearchState.SearchLoadingView = Ui.Library.CreateLibraryLoadingView(new ScrollLayoutHost(RestoreSearchAnchor)
            // Both sides need room for card shadows and the compact rows' hover outlines.
            // ItemPadding preserves the original content width and heading alignment.
            .Background(Color.Transparent).BorderThickness(0).Padding(0).Margin(-SearchShadowGutter, 0, -SearchShadowGutter, 0).Content(SearchList));
        Ui.SearchState.SearchLoadingView.Skeleton.SetGeometry(Ui.LikesState.LikedArtworkSize, Ui.LikesState.LibraryColumns, false);
        Ui.SearchState.SearchLoadingView.Skeleton.CompactList = false;
        if (OperatingSystem.IsLinux())
            Ui.SearchState.SearchLoadingView.ContentRevealed += () =>
            {
                // Refresh the header and gutters once too. A retained X11 frame
                // otherwise keeps any stray loading pixels outside the list.
                if (Ui.Navigation.CurrentPage.Value == Page.Search && Ui.Runtime.Window.Content is UIElement root) root.InvalidateVisual();
            };
        SearchLoading.Changed += () =>
        {
            Ui.SearchState.SearchLoadingView.Skeleton.SetGeometry(Ui.LikesState.LikedArtworkSize, Ui.LikesState.LibraryColumns, Ui.SearchState.Section.Value == SearchSection.Tracks);
            Ui.SearchState.SearchLoadingView.SetLoading(SearchLoading.Value); RefreshSearchViews();
        };
        return new DockPanel().LastChildFill().Spacing(22).Children(
            new StackPanel().Vertical().Spacing(18).DockTop().Children(
                new Grid().Columns("*,Auto").Rows("Auto").Spacing(12).Children(
                    new TextBlock().BindText(SearchHeading).FontSize(22).Bold().TextTrimming(TextTrimming.CharacterEllipsis).Column(0),
                    LyricsPanelController.LyricsProviderCredit(UiText.Get("search.lyrics.credit"), LrcRedSearch.Name, LyricsPanelController.LrcRedProviderMark(),
                        () => Ui.SettingsView.OpenSettingsUrl(LrcRedSearch.Source))
                        .BindIsVisible(SearchLyricsCredit).Column(1)),
                new StackPanel().Horizontal().Spacing(24).Children(
                    SearchTab(UiText.Get("search.tabs.all"), SearchSection.All), SearchTab(UiText.Get("common.tracks"), SearchSection.Tracks),
                    SearchTab(UiText.Get("search.people"), SearchSection.People), SearchTab(UiText.Get("library.albums"), SearchSection.Albums),
                    SearchTab(UiText.Get("library.playlists"), SearchSection.Playlists))),
            new Grid().Columns("*").Rows("*").Children(Ui.SearchState.SearchLoadingView.Root,
                new TextBlock().BindText(SearchStatus).Foreground(ShellAppearance.Muted).FontSize(14).Top().Margin(0, 18)
                    .TextWrapping(TextWrapping.Wrap).BindIsVisible(SearchEmpty)));
    }

    private Button SearchTab(string title, SearchSection section) =>
        SectionTabs.Create(title, Ui.SearchState.Section, section, () => SelectSearchSection(section));

    private void SelectSearchSection(SearchSection section)
    {
        if (Ui.SearchState.Section.Value == section) return;
        Ui.SearchState.Query.Value = Ui.Navigation.History.Current.Route.Search ?? Ui.SearchState.Query.Value;
        Ui.Runtime.Run(() => SearchAsync(section));
    }

    internal SearchBlock[] SearchBlocks()
    {
        var items = Ui.SearchState.Results?.Items ?? [];
        if (items.Length == 0) return [];
        var blocks = new List<SearchBlock>();
        void Cards(string title, IEnumerable<LibraryItem> entries)
        {
            var rows = entries.Chunk(Math.Max(1, Ui.LikesState.LibraryColumns)).ToArray();
            for (var i = 0; i < rows.Length; i++) blocks.Add(new(SearchBlockKind.Cards, i == 0 ? title : "", Items: rows[i]));
        }
        if (Ui.SearchState.Section.Value == SearchSection.All)
        {
            blocks.Add(new(SearchBlockKind.Hero, Item: items[0], Items: items.Where(item => item.Track != null).Take(4).ToArray()));
            Cards(UiText.Get("search.artists"), items.Where(item => item.User != null));
            Cards(UiText.Get("library.albums"), items.Where(item => item.IsAlbum));
            Cards(UiText.Get("library.playlists"), items.Where(item => item.Playlist != null && !item.IsAlbum));
            var remaining = items.Where(item => item.Track != null).Skip(4).ToArray();
            if (remaining.Length > 0) blocks.Add(new(SearchBlockKind.Heading, UiText.Get("search.moreTracks")));
            blocks.AddRange(remaining.Select(item => new SearchBlock(SearchBlockKind.Track, Item: item)));
        }
        else if (Ui.SearchState.Section.Value == SearchSection.Tracks)
            blocks.AddRange(items.Where(item => item.Track != null).Select(item => new SearchBlock(SearchBlockKind.LibraryTrack, Item: item)));
        else Cards("", items);
        return blocks.ToArray();
    }

    internal void RefreshSearchViews()
    {
        if (SearchList == null) return;
        RenderedSearchColumns = Ui.LikesState.LibraryColumns;

        var blocks = SearchBlocks();
        if (Ui.Lists.PageItems.TryGetValue(SearchList, out var source))
        {
            var retained = Enumerable.Range(0, source.View.Count).Select(source.View.GetItem).OfType<SearchBlock>()
                .ToDictionary(block => PageLists.PageItemKey(block));
            for (var i = 0; i < blocks.Length; i++)
                if (blocks[i] is { Kind: SearchBlockKind.Cards } block && retained.TryGetValue(PageLists.PageItemKey(block), out var old) && old.Title == block.Title)
                {
                    // Adding cards to a partially filled row doesn't change its height.
                    // Updating that row in place keeps the presenter's measured height;
                    // a Replace notification would discard it even far above the viewport.
                    var changed = !SameSearchBlock(old, block);
                    old.Items = block.Items; blocks[i] = old;
                    if (changed)
                        foreach (var view in SearchViews.Values.Where(view => ReferenceEquals(view.Block, old)))
                            view.CardGrid!.Items(old.Items ?? [], item => item.Title);
                }
        }
        Ui.Lists.SetPageItems(SearchList, blocks, Ui.SearchState.Section.Value == SearchSection.Tracks ? LoadingRowStyle.Waveform
            : blocks.LastOrDefault()?.Kind == SearchBlockKind.Track ? LoadingRowStyle.Compact : LoadingRowStyle.CardRow, SameSearchBlock);
        SearchLyricsCredit.Value = Ui.SearchState.Results?.Items.Any(item => item.MatchedByLyrics) == true;
        SearchEmpty.Value = !SearchLoading.Value && (Ui.SearchState.Results?.Items.Length ?? 0) == 0;
    }

    private static bool SameSearchBlock(object a, object b) => a is SearchBlock x && b is SearchBlock y
        ? x.Kind == y.Kind && x.Title == y.Title && Equals(x.Item, y.Item) &&
            (x.Items ?? []).SequenceEqual(y.Items ?? [])
        : Equals(a, b);

    internal void SetSearchResults(LibraryPage results)
    {
        Ui.SearchState.Results = results;
        Ui.Likes.ReplaceTracks(new(results.Items.Where(item => item.Track != null).Select(item => item.Track!).ToArray(), null));
        RefreshSearchViews();
    }

    internal async Task ShowSearchResultsAsync(Task<LibraryPage> regular, Task<LyricSearchMatch[]> lyrics, string query,
        SearchSection section, long generation, CancellationToken token)
    {
        var session = Ui.Runtime.Api.Session;
        SearchLoading.Value = true;
        SetSearchResults(new([], null));
        await Task.WhenAll(regular, lyrics);
        token.ThrowIfCancellationRequested();
        if (Ui.Runtime.IsDisposed || generation != Ui.Navigation.NavigationGeneration || Ui.Runtime.Api.Session != session) return;

        var result = MergeSearchResults(await regular, await lyrics, query);
        if (section == SearchSection.All)
        {
            var compact = result.Items.Where(item => item.Track != null).Take(4).Select(item => item.Track!);
            var cards = result.Items.Take(1).Concat(result.Items.Skip(1).Where(item => item.Track == null));
            await Task.WhenAll(Ui.Artwork.PrepareTrackArtworkAsync(compact, token, mode: TrackViewMode.List),
                Ui.Artwork.PrepareCollectionArtworkAsync(cards, token, rows: true));
        }
        else await Ui.Artwork.PrepareCollectionArtworkAsync(result.Items, token, rows: true);

        token.ThrowIfCancellationRequested();
        if (Ui.Runtime.IsDisposed || generation != Ui.Navigation.NavigationGeneration || Ui.Runtime.Api.Session != session) return;
        SetSearchResults(result);
    }

    internal static LibraryPage MergeSearchResults(LibraryPage regular, LyricSearchMatch[] matches, string query) =>
        LyricSearchOrdering.Merge(regular, matches, query);

    private void CaptureSearchAnchor()
    {
        if (SearchScrollAnchor != null || Ui.Navigation.CurrentPage.Value != Page.Search || Ui.PageContentScroll() is not { } viewer) return;
        var view = SearchViews.Values.Where(view => view.Block != null && view.Root.IsVisible &&
            view.Root.Bounds.Bottom > viewer.Bounds.Y && view.Root.Bounds.Y < viewer.Bounds.Bottom)
            .OrderBy(view => Math.Abs(view.Root.Bounds.Y - viewer.Bounds.Y)).FirstOrDefault();
        if (view?.Block is { } block)
            SearchScrollAnchor = (PageLists.PageItemKey(block), view.Root.Bounds.Y - viewer.Bounds.Y, Ui.Navigation.NavigationGeneration);
    }

    private bool RestoreSearchAnchor()
    {
        if (SearchScrollAnchor is not { } anchor) return false;
        if (Ui.Navigation.CurrentPage.Value != Page.Search || anchor.Generation != Ui.Navigation.NavigationGeneration || Ui.PageContentScroll() is not { } viewer)
        { SearchScrollAnchor = null; return false; }
        var view = SearchViews.Values.FirstOrDefault(view => view.Block != null && Equals(PageLists.PageItemKey(view.Block), anchor.Key));
        if (view == null)
        {
            for (var i = 0; i < SearchList.ItemsSource.Count; i++)
                if (SearchList.ItemsSource.GetItem(i) is SearchBlock block && Equals(PageLists.PageItemKey(block), anchor.Key))
                { SearchList.ScrollIntoView(i); return true; }
            SearchScrollAnchor = null; return false;
        }
        var delta = view.Root.Bounds.Y - viewer.Bounds.Y - anchor.Y;
        if (Math.Abs(delta) < .5) { SearchScrollAnchor = null; return false; }
        var before = viewer.VerticalOffset;
        if (Ui.Navigation.SmoothScrolls.TryGetValue(Ui.ShellControls.ShellScroll, out var motion)) motion.CorrectLayoutOffset(delta);
        else Ui.ShellControls.ShellScroll.SetScrollOffsets(0, Ui.ShellControls.ShellScroll.VerticalOffset + delta);
        viewer.SetScrollOffsets(0, before + delta);
        if (Math.Abs(viewer.VerticalOffset - before) < .5) { SearchScrollAnchor = null; return false; }
        return true;
    }

    internal async Task LoadMoreSearchAsync()
    {
        if (Ui.SearchState.Results is not { NextHref: { } cursor } previous) return;
        var generation = Ui.Navigation.NavigationGeneration; var session = Ui.Runtime.Api.Session;
        var token = Ui.Navigation.History.Token;
        var result = await Ui.Runtime.Api.GetSearchNextAsync(cursor, token);
        token.ThrowIfCancellationRequested();
        if (Ui.Runtime.IsDisposed || generation != Ui.Navigation.NavigationGeneration || Ui.Runtime.Api.Session != session || Ui.SearchState.Results != previous) return;
        CaptureSearchAnchor();
        SetSearchResults(new(previous.Items.Concat(result.Items).DistinctBy(item => item.Key).ToArray(), result.NextHref));
    }
}
