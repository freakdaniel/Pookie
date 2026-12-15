using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;
using Pookie.App.Playback;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private static bool IsLibrary(Page value) => value is Page.Library or Page.LibraryTracks || IsCollectionPage(value);
    private static bool IsCollectionPage(Page value) => value is Page.LibraryPlaylists or Page.LibraryAlbums or
        Page.LibraryStations or Page.LibraryFollowing or Page.LibraryHistory or Page.LibraryCollection or Page.LibraryMixes;
    private readonly Dictionary<string, LibraryPage> libraryPages = [];
    private readonly HashSet<string> staleLibrarySources = [];
    private readonly Dictionary<string, int> libraryPageDepth = [];
    private readonly Dictionary<string, Task<LibraryPage>> libraryLoads = [];
    private readonly Dictionary<string, DateTimeOffset> libraryLoadedAt = [];
    private readonly Dictionary<string, string> overviewErrors = [];
    private readonly List<(ItemsControl Grid, bool Preview, bool CompactRows)> collectionGrids = [];
    private readonly Dictionary<string, (ItemsControl Grid, TextBlock Empty)> overviewSections = [];
    private readonly Dictionary<Button, (LibraryItem Item, Image Cover, Border Frame, TextBlock Title, TextBlock Author, TrackArtworkOverlay Playback)> collectionCards = [];
    private readonly Dictionary<Button, int> collectionCardPositions = [];
    private readonly Storage.ResourceCache<string, ImageSource> collectionImages = new(256, ArtworkCacheBudget, ArtworkBytes);
    private readonly ObservableValue<string> librarySectionTitle = new("");
    private readonly ObservableValue<string> librarySectionStatus = new("");
    private readonly ObservableValue<bool> librarySectionRetry = new(false);
    private readonly List<LibraryItem> localRecent = [];
    private long overviewRefreshGeneration;
    private readonly HashSet<string> overviewPending = [];
    private readonly HashSet<string> overviewReady = [];
    private readonly Dictionary<string, LibraryLoadingView> overviewLoadingViews = [];
    private LibraryLoadingView collectionLoadingView = null!;
    private LibraryLoadingView likesLoadingView = null!, overviewLikesLoadingView = null!;
    private bool likesLoading;
    private TextBlock overviewLikesEmpty = null!;
    private ItemsControl collectionGrid = null!;
    private TrackPage? libraryLikes;
    private LibraryPage? activeCollection;
    private string activeLibrarySource = "";

    private static string SectionTitle(Page target) => target switch {
        Page.LibraryPlaylists => UiText.Get("library.playlists"), Page.LibraryAlbums => UiText.Get("library.albums"), Page.LibraryStations => UiText.Get("library.stations"),
        Page.LibraryFollowing => UiText.Get("library.following"), Page.LibraryHistory => UiText.Get("header.history"), Page.LibraryMixes => UiText.Get("library.mixes"), _ => UiText.Get("header.library") };
    private static string SectionSource(Page target) => target switch {
        Page.LibraryPlaylists or Page.LibraryAlbums => "collections", Page.LibraryStations => "stations",
        Page.LibraryFollowing => "following", Page.LibraryHistory => "history", Page.LibraryMixes => "mixes", _ => "recent" };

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
            new TextBlock().BindText(librarySectionStatus).FontSize(14).Foreground(Muted).TextWrapping(TextWrapping.Wrap),
            TrackButtons.Action(new TextBlock().Text(UiText.Get("common.retry")).FontSize(13), () => Run(RetryLibrarySectionAsync), TrackButtons.Tonal, 36)
                .Left().BindIsVisible(librarySectionRetry)).BindIsVisible(librarySectionStatus, value => !string.IsNullOrWhiteSpace(value));
        var ordinary = new DockPanel().LastChildFill().Spacing(22).Padding(0, 14, 0, 0).Children(
            new StackPanel().Vertical().Spacing(12).Children(new TextBlock().BindText(librarySectionTitle).FontSize(22).Bold(), statusPanel).DockTop(), collectionGrid)
            .BindIsVisible(playlistCollectionVisible, value => !value);
        var playlist = PlaylistCollectionPage().BindIsVisible(playlistCollectionVisible);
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
            visual.TrackMenu = AttachTrackQueueMenu(root, () => visual.Item?.Track);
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
            root.ContextMenu = item.Playlist != null ? (visual.PlaylistMenu ??= CreatePlaylistCardMenu(visual)).Model :
                item.Track != null ? visual.TrackMenu!.Model : null;
            playback.Reset();
            playback.IsVisible = item.Track != null || item.Playlist != null;
            playback.SetHovered(playback.IsVisible && root.IsMouseOver);
            RefreshCollectionCardPlayback(visual, animate: false);
            collectionCards[root] = (item, image, frame, title, author, playback);
            collectionCardPositions[root] = index;
            title.Text = item.Title; author.Text = item.Subtitle;
            SetCollectionArtist(title, context.Get<StackPanel>("subtitle"), context.Get<Image>("followers"), item.User != null);
            SetCollectionCardSize(root, image, frame);
            SetCollectionArtwork(image, item);
            Run(() => LoadCollectionImageAsync(root, item));
        }, (_, _, _, context) =>
        {
            var root = context.Get<Button>("root");
            if (root.ContextMenu != null) PopupAppearance.MenuFor(root).Close(immediate: true, restoreFocus: false);
            root.ContextMenu = null;
            ClearCardArtwork(context.Get<Image>("cover"));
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
        var source = await GetCollectionArtworkAsync(item);
        if (!disposed && collectionCards.TryGetValue(root, out var card) && card.Item.Key == item.Key &&
            CollectionArtworkUrl(card.Item) == CollectionArtworkUrl(item))
            SetCollectionArtwork(card.Cover, item, source, finished: true);
    }

    private void InvalidateLibrarySource(string source)
    {
        staleLibrarySources.Add(source);
        libraryLoads.Remove(source);
        libraryLoadedAt.Remove(source);
        if (page.Value == Page.Library || page.Value != Page.LibraryCollection && IsCollectionPage(page.Value) && activeLibrarySource == source)
            Run(() => RefreshLibrarySourceInPlaceAsync(source));
    }

    private async Task RefreshLibrarySourceInPlaceAsync(string source)
    {
        var generation = navigationGeneration;
        var result = await LoadLibrarySourceAsync(source);
        if (disposed || generation != navigationGeneration) return;
        if (page.Value == Page.Library) RefreshOverviewSections();
        else if (IsCollectionPage(page.Value) && page.Value != Page.LibraryCollection && activeLibrarySource == source)
        { activeCollection = result; RenderLibrarySection(); }
    }

    private async Task<LibraryPage> ReadLibraryWindowAsync(string source, long userId)
    {
        if (source == "mixes") return await LoadPersonalMixesAsync(userId);
        var depth = staleLibrarySources.Contains(source) ? libraryPageDepth.GetValueOrDefault(source, 1) : 1;
        var session = api.Session;
        var page = await api.GetLibraryAsync(source, userId, lifetime.Token);
        if (depth <= 1 || page.NextHref == null) return page;
        var items = page.Items.ToList();
        var cursors = new HashSet<string>();
        for (int i = 1; i < depth && page.NextHref is { } next && api.Session == session; i++)
        {
            if (!cursors.Add(next)) { page = page with { NextHref = null }; break; }
            page = await api.GetLibraryNextAsync(next, lifetime.Token);
            items.AddRange(page.Items);
        }
        return page with { Items = items.DistinctBy(item => item.Key).ToArray() };
    }

    private async Task<LibraryPage> LoadLibrarySourceAsync(string source)
    {
        if (libraryPages.TryGetValue(source, out var cached) && !staleLibrarySources.Contains(source) && (demo || source is not ("recent" or "history" or "mixes") ||
            libraryLoadedAt.TryGetValue(source, out var at) && DateTimeOffset.UtcNow - at < TimeSpan.FromSeconds(source == "mixes" ? 600 : source == "recent" ? 2 : 15))) return cached;
        if (demo || me == null) return new([], null);
        if (!libraryLoads.TryGetValue(source, out var request))
            libraryLoads[source] = request = ReadLibraryWindowAsync(source, me.Id);
        var session = api.Session;
        try
        {
            var result = await request;
            if (!disposed && api.Session == session && libraryLoads.GetValueOrDefault(source) != request)
                return await LoadLibrarySourceAsync(source);
            if (!disposed && api.Session == session) { staleLibrarySources.Remove(source); libraryPages[source] = result; libraryLoadedAt[source] = DateTimeOffset.UtcNow; overviewErrors.Remove(source); if (source == "collections") { overviewErrors.Remove("playlists"); overviewErrors.Remove("albums"); } }
            return result;
        }
        finally { if (libraryLoads.GetValueOrDefault(source) == request) libraryLoads.Remove(source); }
    }

    private async Task RefreshOverviewDataAsync()
    {
        var generation = ++overviewRefreshGeneration;
        var session = api.Session;
        bool Current() => !disposed && generation == overviewRefreshGeneration && api.Session == session;
        overviewPending.UnionWith(["mixes", "recent", "collections", "stations", "following"]);
        RefreshOverviewSections();
        try
        {
            foreach (var source in new[] { "mixes", "recent", "collections", "stations", "following" })
            {
                if (!Current()) return;
                try
                {
                    var result = await LoadLibrarySourceAsync(source);
                    if (!Current()) return;
                    if (source == "collections")
                        await Task.WhenAll(PrepareCollectionArtworkAsync(result.Items.Where(item => !item.IsAlbum), lifetime.Token, preview: true),
                            PrepareCollectionArtworkAsync(result.Items.Where(item => item.IsAlbum), lifetime.Token, preview: true));
                    else await PrepareCollectionArtworkAsync(result.Items, lifetime.Token, preview: true);
                }
                catch (OperationCanceledException) { return; }
                catch (SoundCloudException error)
                {
                    if (!Current()) return;
                    SetOverviewStatus(source, error.Message);
                    // A protection block must not trigger a chain of further requests.
                    if (error.StatusCode is 401 or 403 or 429 || error.RequiresBrowserVerification) return;
                    continue;
                }
                catch (Exception error) when (error is System.Text.Json.JsonException or InvalidOperationException or HttpRequestException)
                { if (!Current()) return; SetOverviewStatus(source, FriendlyError(error)); continue; }
                if (!Current()) return;
                overviewReady.Add(source);
                overviewPending.Remove(source);
                RefreshOverviewSections();
            }
        }
        finally { if (Current()) { overviewPending.Clear(); RefreshOverviewSections(); } }
    }

    private void SetOverviewStatus(string source, string message)
    {
        overviewPending.Remove(source);
        foreach (var key in source == "collections" ? new[] { "playlists", "albums" } : new[] { source })
        {
            overviewErrors[key] = message;
            if (overviewSections.TryGetValue(key, out var section)) section.Empty.Text = message;
        }
        RefreshOverviewSections();
    }

    private LibraryItem[] LibraryItems(string key)
    {
        var source = key is "playlists" or "albums" ? "collections" : key;
        var items = libraryPages.GetValueOrDefault(source)?.Items ?? [];
        return key switch {
            "playlists" => items.Where(item => !item.IsAlbum).ToArray(),
            "albums" => items.Where(item => item.IsAlbum).ToArray(),
            "recent" => demo ? localRecent.Concat(items).DistinctBy(item => item.Key).ToArray() : items,
            "history" => localRecent.Where(item => item.Track != null).Concat(items).DistinctBy(item => item.Key).ToArray(),
            _ => items };
    }

    private bool overviewRefreshPending;
    private void RefreshPendingOverview()
    {
        if (overviewRefreshPending && page.Value == Page.Library) RefreshOverviewSections();
    }

    private void RefreshOverviewSections()
    {
        if (expandedHost?.IsVisible == true) { overviewRefreshPending = true; return; }
        overviewRefreshPending = false;
        RefreshLibraryMixOverview();
        foreach (var (key, section) in overviewSections)
        {
            var items = LibraryItems(key).Take(6).ToArray();
            var source = key is "playlists" or "albums" ? "collections" : key;
            overviewLoadingViews[key].SetLoading(overviewPending.Contains(source) && !overviewReady.Contains(source));
            SetPageItems(section.Grid, items, LoadingRowStyle.Card);
            section.Grid.Height = Math.Max(1, Math.Ceiling(items.Length / (double)libraryColumns)) * (likedArtworkSize + 90);
            section.Grid.IsVisible = items.Length > 0;
            section.Empty.IsVisible = items.Length == 0 && !overviewErrors.ContainsKey(key) && !overviewPending.Contains(source);
            section.Empty.Text = me == null && !demo ? UiText.Get("auth.required.section") : UiText.Get("library.empty");
        }
        RefreshCachedCollectionArtwork();
    }

    private Task ShowLibrarySectionAsync(Page target) => NavigateRouteAsync(new(target), async generation =>
    {
        librarySectionTitle.Value = SectionTitle(target);
        activeLibrarySource = SectionSource(target);
        activeCollection = libraryPages.GetValueOrDefault(activeLibrarySource);
        var hasLocalHistory = target == Page.LibraryHistory && localRecent.Any(item => item.Track != null);
        RenderLibrarySection();
        librarySectionStatus.Value = "";
        collectionLoadingView.SetLoading(activeCollection == null && !hasLocalHistory && !demo && me != null);
        var session = api.Session;
        var source = activeLibrarySource;
        var token = loading?.Token ?? lifetime.Token;
        var result = await LoadLibrarySourceAsync(source);
        await PrepareCollectionArtworkAsync(target == Page.LibraryAlbums ? result.Items.Where(item => item.IsAlbum) :
            target == Page.LibraryPlaylists ? result.Items.Where(item => !item.IsAlbum) : result.Items, token);
        if (generation != navigationGeneration || disposed || api.Session != session) return;
        activeCollection = result;
        RenderLibrarySection();
    });

    private async Task RetryLibrarySectionAsync()
    {
        var target = page.Value;
        if (!librarySectionRetry.Value || !IsCollectionPage(target) || target == Page.LibraryCollection) return;
        var generation = navigationGeneration;
        librarySectionRetry.Value = false;
        if (browser is { } connected) await connected.ResetBlockedBrowserAsync(loading?.Token ?? lifetime.Token);
        if (!disposed && generation == navigationGeneration) await ShowLibrarySectionAsync(target);
    }

    private void RenderLibrarySection()
    {
        var items = page.Value == Page.LibraryCollection ? activeCollection?.Items ?? [] : LibraryItems(page.Value switch {
            Page.LibraryPlaylists => "playlists", Page.LibraryAlbums => "albums", _ => activeLibrarySource });
        var routeItem = page.Value == Page.LibraryCollection ? navigationHistory[navigationIndex].Route.Item : null;
        var detail = routeItem != null ? collectionDetails.GetValueOrDefault(routeItem.Key) : null;
        SetCollectionPresentation(detail?.Item ?? routeItem);
        SetPageItems(collectionGrid, playlistCollectionVisible.Value ? [] : items, LoadingRowStyle.Card);
        if (playlistCollectionVisible.Value) RefreshCollectionTracks();
        else ClearCollectionTrackViews();
        RefreshCachedCollectionArtwork();
        librarySectionStatus.Value = items.Length > 0 ? "" : me == null && !demo ? UiText.Get("auth.required.section") : UiText.Get("library.empty");
    }

    private async Task LoadMoreLibraryAsync()
    {
        if (activeCollection?.NextHref is not { } url) return;
        var previous = activeCollection; var target = page.Value; var session = api.Session;
        var generation = navigationGeneration;
        var token = loading?.Token ?? lifetime.Token;
        var next = await api.GetLibraryNextAsync(url, token);
        token.ThrowIfCancellationRequested();
        if (generation != navigationGeneration || page.Value != target || api.Session != session || disposed || activeCollection != previous) return;
        activeCollection = new(previous.Items.Concat(next.Items).DistinctBy(item => item.Key).ToArray(), next.NextHref);
        if (target != Page.LibraryCollection)
        {
            libraryPages[activeLibrarySource] = activeCollection;
            libraryPageDepth[activeLibrarySource] = libraryPageDepth.GetValueOrDefault(activeLibrarySource, 1) + 1;
        }
        RenderLibrarySection(); RefreshOverviewSections();
    }

    private Task OpenLibraryCardAsync(LibraryItem item) => item.Track is { } track ? OpenTrackPageAsync(track) : OpenLibraryItemAsync(item);

    private async Task OpenLibraryItemAsync(LibraryItem item, int? selectedIndex = null)
    {
        if (item.User is { } profileUser) { await OpenUserProfileAsync(profileUser); return; }
        if (item.Track is { } track)
        {
            if (page.Value == Page.UserProfile) { await PlayUserTrackAsync(track); return; }
            if (IsCurrentTrack(track)) { await ToggleAsync(); return; }
            if (page.Value is Page.Search or Page.LibraryCollection) { SetQueue(track, selectedIndex); await PlayAsync(track); return; }
            CaptureQueueOrigin(recent: page.Value == Page.Library);
            var source = activeCollection ?? libraryPages.GetValueOrDefault(page.Value == Page.LibraryHistory ? "history" : "recent");
            var data = (source?.Items ?? LibraryItems("recent")).Where(item => item.Track != null).Select(item => item.Track!).ToArray();
            var trackIndex = selectedIndex is { } cardIndex && source != null ? source.Items.Take(cardIndex).Count(item => item.Track != null) : (int?)null;
            StartQueueContext(new(page.Value == Page.LibraryHistory ? "history" : "recent", queueOriginTitle, queueOriginKind,
                source?.NextHref, LibraryCursor: true, Kind: page.Value == Page.LibraryHistory ? PlaybackContextKind.History : PlaybackContextKind.Recent), data, track, trackIndex);
            await PlayAsync(track); return;
        }
        await NavigateRouteAsync(new(Page.LibraryCollection, Item: item), async _ =>
        {
            librarySectionTitle.Value = item.Title; librarySectionStatus.Value = "";
            activeCollection = null; SetCollectionPresentation(item);
            SetPageItems(collectionGrid, Array.Empty<LibraryItem>(), LoadingRowStyle.Card);
            ClearCollectionTrackViews();
            collectionLoadingView.Skeleton.CompactList = collectionMode.Value == TrackViewMode.List;
            collectionLoadingView.Skeleton.SetGeometry(likedArtworkSize, libraryColumns, playlistCollectionVisible.Value && collectionMode.Value != TrackViewMode.Cards);
            collectionLoadingView.SetLoading(!demo && me != null);
            var token = BeginLoad(); var session = api.Session;
            if (demo) { librarySectionStatus.Value = UiText.Get("demo.collections.unavailable"); return; }
            var detail = await api.GetCollectionDetailAsync(item, token);
            var result = detail.Tracks;
            await PrepareTrackArtworkAsync(result.Tracks, token, mode: collectionMode.Value);
            if (disposed || token.IsCancellationRequested || api.Session != session) return;
            librarySectionTitle.Value = detail.Item.Title;
            collectionDetails[item.Key] = detail;
            activeCollection = new(result.Tracks.Select(LibraryItem.FromTrack).ToArray(), result.NextHref);
            Run(LoadFollowingAsync);
            RenderLibrarySection();
        });
    }

    private void ClearLibraryData()
    {
        revealedWaveforms.Clear();
        unavailableRecommendations.Clear();
        ++overviewRefreshGeneration;
        collectionDetails.Clear(); ResetCollectionActions();
        userProfileState = null; userArtworkKey = default; userArtworkReady = false;
        if (userOverviewBody != null) { ClearUserOverview(); ClearUserSidebar(); ClearUserComments(); }
        libraryPageDepth.Clear(); staleLibrarySources.Clear(); libraryPages.Clear(); libraryLoads.Clear(); libraryLoadedAt.Clear(); overviewErrors.Clear(); collectionImages.Clear(); collectionCardPositions.Clear(); localRecent.Clear(); libraryLikes = null; activeCollection = null;
        overviewPending.Clear(); overviewReady.Clear(); SetLikesLoading(false); collectionLoadingView.SetLoading(false);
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
        if (likesLoading == loading) return;
        likesLoading = loading;
        likesLoadingView.SetLoading(loading); overviewLikesLoadingView.SetLoading(loading);
        overviewLikesEmpty.IsVisible = !loading && !hasLibraryTracks.Value;
        RefreshLikedViews();
    }
}
