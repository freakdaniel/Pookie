using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;
using Pookie.App.Playback;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private static bool IsLibrary(Page value) => value is Page.Library or Page.LibraryTracks || NavigationRoute.IsCollectionPage(value);
    private readonly LibraryController library;
    private readonly LibraryPageState libraryState = new();
    private readonly LibraryOverview overview;
    private IReadOnlyDictionary<string, LibraryPage> libraryPages => library.Pages;
    private IReadOnlyList<LibraryItem> localRecent => library.Recent;
    private readonly List<(ItemsControl Grid, bool Preview, bool CompactRows)> collectionGrids = [];
    private readonly Dictionary<string, (ItemsControl Grid, TextBlock Empty)> overviewSections = [];
    private readonly Dictionary<Button, (LibraryItem Item, Image Cover, Border Frame, TextBlock Title, TextBlock Author, TrackArtworkOverlay Playback)> collectionCards = [];
    private readonly Dictionary<Button, int> collectionCardPositions = [];
    private readonly Dictionary<string, LibraryLoadingView> overviewLoadingViews = [];
    private LibraryLoadingView collectionLoadingView = null!;
    private LibraryLoadingView likesLoadingView = null!, overviewLikesLoadingView = null!;
    private TextBlock overviewLikesEmpty = null!;
    private ItemsControl collectionGrid = null!;

    private Button SectionHeader(string title, Action click, double fontSize = 22)
    {
        var hover = new ObservableValue<bool>(false);
        var arrow = Icons.View("arrow-right", fontSize + 4).Bind(UIElement.OpacityProperty, hover, value => value ? 1d : 0d);
        arrow.Transitions = [Transition.Create(UIElement.OpacityProperty, 160)];
        return new Button().Background(Color.Transparent).BorderThickness(0).Padding(0).Height(fontSize + 12).Left()
            .Content(new StackPanel().Horizontal().Spacing(8).Children(
                new TextBlock().Text(title).FontSize(fontSize).Bold().CenterVertical(), arrow.CenterVertical()))
            .OnMouseEnter(_ => hover.Value = true).OnMouseLeave(_ => hover.Value = false).OnClick(click);
    }

    private FrameworkElement OverviewSection(string title, string source, Page target)
    {
        var grid = CreateCollectionGrid(true);
        var empty = new TextBlock().Text("").FontSize(13).Foreground(Muted).Margin(0, 8);
        overviewSections[source] = (grid, empty);
        var loadingView = CreateLibraryLoadingView(new Grid().Columns("*").Rows("Auto").Children(grid, empty), preview: true);
        overviewLoadingViews[source] = loadingView;
        return new StackPanel().Vertical().Spacing(18).Children(
            SectionHeader(title, () => Run(() => ShowLibrarySectionAsync(target))), loadingView.Root);
    }

    private FrameworkElement CollectionPage()
    {
        collectionGrid = CreateCollectionGrid(false);
        var statusPanel = new StackPanel().Vertical().Spacing(10).Children(
            new TextBlock().BindText(libraryState.Status).FontSize(14).Foreground(Muted).TextWrapping(TextWrapping.Wrap),
            TrackButtons.Action(new TextBlock().Text(UiText.Get("common.retry")).FontSize(13), () => Run(RetryLibrarySectionAsync), TrackButtons.Tonal, 36)
                .Left().BindIsVisible(libraryState.Retry)).BindIsVisible(libraryState.Status, value => !string.IsNullOrWhiteSpace(value));
        var ordinary = new DockPanel().LastChildFill().Spacing(22).Padding(0, 14, 0, 0).Children(
            new StackPanel().Vertical().Spacing(12).Children(new TextBlock().BindText(libraryState.Title).FontSize(22).Bold(), statusPanel).DockTop(), collectionGrid)
            .BindIsVisible(libraryState.PlaylistVisible, value => !value);
        var playlist = PlaylistCollectionPage().BindIsVisible(libraryState.PlaylistVisible);
        collectionLoadingView = CreateLibraryLoadingView(new Grid().Columns("*").Rows("*").Children(ordinary, playlist));
        collectionLoadingView.Skeleton.CompactList = true;
        return collectionLoadingView.Root;
    }

    private const int CompactCardFooter = 48, CompactCardRowGap = 16;

    private double CollectionRowHeight(bool compactRows) =>
        likedArtworkSize + (compactRows ? CompactCardFooter + CompactCardRowGap : 90);

    private void SetCollectionPreviewHeight(ItemsControl grid, bool compactRows)
    {
        var rows = Math.Max(1, Math.Ceiling(grid.ItemsSource.Count / (double)libraryColumns));
        grid.Height = rows * CollectionRowHeight(compactRows) - (compactRows ? CompactCardRowGap : 0);
    }

    private ItemsControl CreateCollectionGrid(bool preview, bool compactRows = false)
    {
        var grid = new ItemsControl().Items(Array.Empty<LibraryItem>(), item => item.Title)
            .Background(Color.Transparent).BorderThickness(0).Padding(0).ItemPadding(new Thickness(0, 0, 24, 0))
            .ItemsLayout(new WrapLayout { ItemWidth = likedArtworkSize + 24, ItemHeight = CollectionRowHeight(compactRows) });
        collectionGrids.Add((grid, preview, compactRows));
        if (preview) SetCollectionPreviewHeight(grid, compactRows);
        grid.ItemTemplate = new DelegateTemplate<LibraryItem>(context =>
        {
            var visual = CreateCollectionCardView();
            var image = visual.Cover; var playback = visual.Playback; var frame = visual.Frame;
            var title = visual.Title; var author = visual.Author; var followersIcon = visual.Followers;
            var subtitle = visual.Subtitle; var root = visual.Root;
            visual.TrackMenu = trackMenu.Attach(root, () => visual.Item?.Track);
            AttachTrackTitle(title, () => collectionCards.TryGetValue(root, out var bound) ? bound.Item.Track : null);
            root.Click += () => { if (collectionCards.TryGetValue(root, out var card)) Run(() => OpenLibraryCardAsync(card.Item)); };
            context.Register("root", root); context.Register("cover", image); context.Register("frame", frame);
            context.Register("playback", playback);
            context.Register("title", title); context.Register("author", author);
            context.Register("subtitle", subtitle); context.Register("followers", followersIcon);
            return root;
        }, (_, item, index, context) =>
        {
            var root = context.Get<Button>("root"); var image = context.Get<Image>("cover"); var frame = context.Get<Border>("frame");
            var title = context.Get<TextBlock>("title"); var author = context.Get<TextBlock>("author");
            var playback = context.Get<TrackArtworkOverlay>("playback");
            var visual = CollectionCard(root); visual.Item = item;
            root.ContextMenu = item.Playlist != null ? (visual.PlaylistMenu ??= CollectionMenus.Card(visual,
                ShareContent.TrackLink, item => Run(() => OpenLibraryItemAsync(item)), item => Run(() => PlayLibraryCollectionAsync(item)),
                item => Run(() => EnqueueLibraryCollectionAsync(item)), () => !demo && api.Session != null,
                sharing.Open, CopyText, trackDetails.OpenSoundCloudPage)).Model :
                item.Track != null ? visual.TrackMenu!.Model : null;
            playback.Reset();
            playback.IsVisible = item.Track != null || item.Playlist != null;
            playback.SetHovered(playback.IsVisible && root.IsMouseOver);
            RefreshCollectionCardPlayback(visual, animate: false);
            collectionCards[root] = (item, image, frame, title, author, playback);
            collectionCardPositions[root] = index;
            title.Text = item.Title; author.Text = item.Subtitle;
            CollectionCardView.SetCollectionArtist(title, context.Get<StackPanel>("subtitle"), context.Get<Image>("followers"), item.User != null);
            SetCollectionCardSize(root, image, frame);
            covers.SetCollectionArtwork(image, item);
            Run(() => LoadCollectionImageAsync(root, item));
        }, (_, _, _, context) =>
        {
            var root = context.Get<Button>("root");
            if (root.ContextMenu != null) PopupAppearance.MenuFor(root).Close(immediate: true, restoreFocus: false);
            root.ContextMenu = null;
            covers.ClearCardArtwork(context.Get<Image>("cover"));
            CollectionCard(root).Item = null;
            context.Get<TrackArtworkOverlay>("playback").Reset();
            collectionCards.Remove(root);
            collectionCardPositions.Remove(root);
        });
        return grid;
    }

    private void SetCollectionCardSize(Button root, Image image, Border frame)
    {
        root.Width = likedArtworkSize; frame.Width = frame.Height = likedArtworkSize;
        image.Width = image.Height = likedArtworkSize;
        if (collectionCards.TryGetValue(root, out var card))
        {
            card.Title.Width = likedArtworkSize;
            card.Author.MaxWidth = likedArtworkSize - (card.Item.User != null ? 17 : 0);
            if (card.Item.User != null) frame.CornerRadius = likedArtworkSize / 2;
            else frame.CornerRadius = 6;
        }
    }

    private async Task LoadCollectionImageAsync(Button root, LibraryItem item)
    {
        var source = await artworkLoader.GetCollectionArtworkAsync(item);
        if (!disposed && collectionCards.TryGetValue(root, out var card) && card.Item.Key == item.Key &&
            ArtworkLoader.CollectionArtworkUrl(card.Item) == ArtworkLoader.CollectionArtworkUrl(item))
            covers.SetCollectionArtwork(card.Cover, item, source, finished: true);
    }

    private void InvalidateLibrarySource(string source)
    {
        library.Invalidate(source);
        if (page.Value == Page.Library || page.Value != Page.LibraryCollection && NavigationRoute.IsCollectionPage(page.Value) && libraryState.Source == source)
            Run(() => RefreshLibrarySourceInPlaceAsync(source));
    }

    private async Task RefreshLibrarySourceInPlaceAsync(string source)
    {
        var generation = navigationGeneration;
        var result = await overview.LoadAsync(source);
        if (disposed || generation != navigationGeneration) return;
        if (page.Value == Page.Library) RefreshOverviewSections();
        else if (NavigationRoute.IsCollectionPage(page.Value) && page.Value != Page.LibraryCollection && libraryState.Source == source)
        { libraryState.Collection = result; RenderLibrarySection(); }
    }

    private LibraryItem[] LibraryItems(string key) => library.Items(key);

    private void RefreshPendingOverview()
    {
        if (overview.Deferred && page.Value == Page.Library) RefreshOverviewSections();
    }

    private void RefreshOverviewSections()
    {
        if (fullPlayer?.Host?.IsVisible == true) { overview.Deferred = true; return; }
        overview.Deferred = false;
        RefreshLibraryMixOverview();
        foreach (var (key, section) in overviewSections)
        {
            var items = LibraryItems(key).Take(6).ToArray();
            var source = key is "playlists" or "albums" ? "collections" : key;
            overviewLoadingViews[key].SetLoading(overview.Pending.Contains(source) && !overview.Ready.Contains(source));
            SetPageItems(section.Grid, items, LoadingRowStyle.Card);
            section.Grid.Height = Math.Max(1, Math.Ceiling(items.Length / (double)libraryColumns)) * (likedArtworkSize + 90);
            section.Grid.IsVisible = items.Length > 0;
            section.Empty.IsVisible = items.Length == 0 && !overview.Errors.ContainsKey(key) && !overview.Pending.Contains(source);
            section.Empty.Text = me == null && !demo ? UiText.Get("auth.required.section") : UiText.Get("library.empty");
        }
        RefreshCachedCollectionArtwork();
    }

    private Task ShowLibrarySectionAsync(Page target) => pageCoordinator.LoadAsync(new(target), async generation =>
    {
        libraryState.Open(target, libraryPages);
        var hasLocalHistory = target == Page.LibraryHistory && localRecent.Any(item => item.Track != null);
        RenderLibrarySection();
        libraryState.Status.Value = "";
        collectionLoadingView.SetLoading(libraryState.Collection == null && !hasLocalHistory && !demo && me != null);
        var session = api.Session;
        var source = libraryState.Source;
        var token = navigation.Token;
        var result = await overview.LoadAsync(source);
        await PrepareCollectionArtworkAsync(target == Page.LibraryAlbums ? result.Items.Where(item => item.IsAlbum) :
            target == Page.LibraryPlaylists ? result.Items.Where(item => !item.IsAlbum) : result.Items, token);
        if (generation != navigationGeneration || disposed || api.Session != session) return;
        libraryState.Collection = result;
        RenderLibrarySection();
    });

    private async Task RetryLibrarySectionAsync()
    {
        var target = page.Value;
        if (!libraryState.Retry.Value || !NavigationRoute.IsCollectionPage(target) || target == Page.LibraryCollection) return;
        var generation = navigationGeneration;
        libraryState.Retry.Value = false;
        if (browser is { } connected) await connected.ResetBlockedBrowserAsync(navigation.Token);
        if (!disposed && generation == navigationGeneration) await ShowLibrarySectionAsync(target);
    }

    private void RenderLibrarySection()
    {
        var items = page.Value == Page.LibraryCollection ? libraryState.Collection?.Items ?? [] : LibraryItems(page.Value switch {
            Page.LibraryPlaylists => "playlists", Page.LibraryAlbums => "albums", _ => libraryState.Source });
        var routeItem = page.Value == Page.LibraryCollection ? navigation.Current.Route.Item : null;
        var detail = routeItem != null ? libraryState.Details.GetValueOrDefault(routeItem.Key) : null;
        SetCollectionPresentation(detail?.Item ?? routeItem);
        SetPageItems(collectionGrid, libraryState.PlaylistVisible.Value ? [] : items, LoadingRowStyle.Card);
        if (libraryState.PlaylistVisible.Value) RefreshCollectionTracks();
        else ClearCollectionTrackViews();
        RefreshCachedCollectionArtwork();
        libraryState.Status.Value = items.Length > 0 ? "" : me == null && !demo ? UiText.Get("auth.required.section") : UiText.Get("library.empty");
    }

    private async Task LoadMoreLibraryAsync()
    {
        if (libraryState.Collection?.NextHref is not { } url) return;
        var previous = libraryState.Collection; var target = page.Value; var session = api.Session;
        var generation = navigationGeneration;
        var token = navigation.Token;
        var next = await api.GetLibraryNextAsync(url, token);
        token.ThrowIfCancellationRequested();
        if (generation != navigationGeneration || page.Value != target || api.Session != session || disposed || libraryState.Collection != previous) return;
        libraryState.Append(next);
        if (target != Page.LibraryCollection) library.Expanded(libraryState.Source, libraryState.Collection!);
        RenderLibrarySection(); RefreshOverviewSections();
    }

    private Task OpenLibraryCardAsync(LibraryItem item) => item.Track is { } track ? trackDetails.OpenAsync(track) : OpenLibraryItemAsync(item);

    private async Task OpenLibraryItemAsync(LibraryItem item, int? selectedIndex = null)
    {
        if (item.User is { } profileUser) { await OpenUserProfileAsync(profileUser); return; }
        if (item.Track is { } track)
        {
            if (page.Value == Page.UserProfile) { await PlayUserTrackAsync(track); return; }
            if (IsCurrentTrack(track)) { await ToggleAsync(); return; }
            if (page.Value is Page.Search or Page.LibraryCollection) { SetQueue(track, selectedIndex); await PlayAsync(track); return; }
            CaptureQueueOrigin(recent: page.Value == Page.Library);
            var source = libraryState.Collection ?? libraryPages.GetValueOrDefault(page.Value == Page.LibraryHistory ? "history" : "recent");
            var data = (source?.Items ?? LibraryItems("recent")).Where(item => item.Track != null).Select(item => item.Track!).ToArray();
            var trackIndex = selectedIndex is { } cardIndex && source != null ? source.Items.Take(cardIndex).Count(item => item.Track != null) : (int?)null;
            StartQueueContext(new(page.Value == Page.LibraryHistory ? "history" : "recent", queueOriginTitle, queueOriginKind,
                source?.NextHref, LibraryCursor: true, Kind: page.Value == Page.LibraryHistory ? PlaybackContextKind.History : PlaybackContextKind.Recent), data, track, trackIndex);
            await PlayAsync(track); return;
        }
        await pageCoordinator.LoadAsync(new(Page.LibraryCollection, Item: item), async _ =>
        {
            libraryState.Title.Value = item.Title; libraryState.Status.Value = "";
            libraryState.Collection = null; SetCollectionPresentation(item);
            SetPageItems(collectionGrid, Array.Empty<LibraryItem>(), LoadingRowStyle.Card);
            ClearCollectionTrackViews();
            collectionLoadingView.Skeleton.CompactList = libraryState.CollectionMode.Value == TrackViewMode.List;
            collectionLoadingView.Skeleton.SetGeometry(likedArtworkSize, libraryColumns, libraryState.PlaylistVisible.Value && libraryState.CollectionMode.Value != TrackViewMode.Cards);
            collectionLoadingView.SetLoading(!demo && me != null);
            var token = BeginLoad(); var session = api.Session;
            if (demo) { libraryState.Status.Value = UiText.Get("demo.collections.unavailable"); return; }
            var detail = await api.GetCollectionDetailAsync(item, token);
            var result = detail.Tracks;
            await PrepareTrackArtworkAsync(result.Tracks, token, mode: libraryState.CollectionMode.Value);
            if (disposed || token.IsCancellationRequested || api.Session != session) return;
            libraryState.Title.Value = detail.Item.Title;
            libraryState.Details[item.Key] = detail;
            libraryState.Collection = new(result.Tracks.Select(LibraryItem.FromTrack).ToArray(), result.NextHref);
            Run(LoadFollowingAsync);
            RenderLibrarySection();
        });
    }

    private void ClearLibraryData()
    {
        revealedWaveforms.Clear();
        unavailableRecommendations.Clear();
        overview.Clear();
        libraryState.Clear(); ResetCollectionActions();
        userProfileState = null; userArtworkKey = default; userArtworkReady = false;
        if (userOverviewBody != null) { ClearUserOverview(); ClearUserSidebar(); ClearUserComments(); }
        library.Clear(); artworkLoader.CollectionImages.Clear(); collectionCardPositions.Clear();
        SetLikesLoading(false); collectionLoadingView.SetLoading(false);
        ClearHome();
        RefreshOverviewSections();
    }

    private readonly List<LibraryLoadingView> libraryLoadingViews = [];

    private LibraryLoadingView CreateLibraryLoadingView(FrameworkElement content, bool preview = false)
    {
        var view = new LibraryLoadingView(content, preview);
        view.Skeleton.SetGeometry(likedArtworkSize, libraryColumns, false);
        libraryLoadingViews.Add(view);
        return view;
    }

    private void SetLikesLoading(bool loading)
    {
        if (libraryState.LikesLoading == loading) return;
        libraryState.LikesLoading = loading;
        likesLoadingView.SetLoading(loading); overviewLikesLoadingView.SetLoading(loading);
        overviewLikesEmpty.IsVisible = !loading && !libraryState.HasTracks.Value;
        RefreshLikedViews();
    }
}
