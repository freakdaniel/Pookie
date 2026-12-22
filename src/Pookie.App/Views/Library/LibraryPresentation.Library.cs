using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.App.Playback;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class LibraryPresentation
{
    internal LibraryController Catalog { get; private set; } = null!;

    internal LibraryOverview Overview { get; private set; } = null!;

    internal IReadOnlyDictionary<string, LibraryPage> LibraryPages => Catalog.Pages;
    internal IReadOnlyList<LibraryItem> LocalRecent => Catalog.Recent;
    internal readonly List<(ItemsControl Grid, bool Preview, bool CompactRows)> CollectionGrids = [];
    internal readonly Dictionary<string, (ItemsControl Grid, TextBlock Empty)> OverviewSections = [];
    private readonly Dictionary<Button, int> collectionCardPositions = [];
    private readonly Dictionary<string, LibraryLoadingView> overviewLoadingViews = [];

    internal LibraryLoadingView CollectionLoadingView { get; private set; } = null!;
    internal LibraryLoadingView LikesLoadingView = null!;
    internal LibraryLoadingView OverviewLikesLoadingView { get; private set; } = null!;
    private TextBlock overviewLikesEmpty = null!;

    internal ItemsControl CollectionGrid { get; private set; } = null!;

    internal static Button SectionHeader(string title, Action click, double fontSize = 22)
    {
        var hover = new ObservableValue<bool>(false);
        var arrow = Icons.View("arrow-right", fontSize + 4).Bind(UIElement.OpacityProperty, hover, value => value ? 1d : 0d);
        arrow.Transitions = [Transition.Create(UIElement.OpacityProperty, 160)];
        return new Button().Background(Color.Transparent).BorderThickness(0).Padding(0).Height(fontSize + 12).Left()
            .Content(new StackPanel().Horizontal().Spacing(8).Children(
                new TextBlock().Text(title).FontSize(fontSize).Bold().CenterVertical(), arrow.CenterVertical()))
            .OnMouseEnter(_ => hover.Value = true).OnMouseLeave(_ => hover.Value = false).OnClick(click);
    }

    private StackPanel OverviewSection(string title, string source, Page target)
    {
        var grid = CreateCollectionGrid(true);
        var empty = new TextBlock().Text("").FontSize(13).Foreground(ShellAppearance.Muted).Margin(0, 8);
        OverviewSections[source] = (grid, empty);
        var loadingView = CreateLibraryLoadingView(new Grid().Columns("*").Rows("Auto").Children(grid, empty), preview: true);
        overviewLoadingViews[source] = loadingView;
        return new StackPanel().Vertical().Spacing(18).Children(
            SectionHeader(title, () => Ui.Runtime.Run(() => ShowLibrarySectionAsync(target))), loadingView.Root);
    }

    internal FrameworkElement CollectionPage()
    {
        CollectionGrid = CreateCollectionGrid(false);
        var statusPanel = new StackPanel().Vertical().Spacing(10).Children(
            new TextBlock().BindText(Ui.LibraryView.State.Status).FontSize(14).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap),
            TrackButtons.Action(new TextBlock().Text(UiText.Get("common.retry")).FontSize(13), () => Ui.Runtime.Run(RetryLibrarySectionAsync), TrackButtons.Tonal, 36)
                .Left().BindIsVisible(Ui.LibraryView.State.Retry)).BindIsVisible(Ui.LibraryView.State.Status, value => !string.IsNullOrWhiteSpace(value));
        var ordinary = new DockPanel().LastChildFill().Spacing(22).Padding(0, 14, 0, 0).Children(
            new StackPanel().Vertical().Spacing(12).Children(new TextBlock().BindText(Ui.LibraryView.State.Title).FontSize(22).Bold(), statusPanel).DockTop(), CollectionGrid)
            .BindIsVisible(Ui.LibraryView.State.PlaylistVisible, value => !value);
        var playlist = Ui.PlaylistCollectionPage().BindIsVisible(Ui.LibraryView.State.PlaylistVisible);
        CollectionLoadingView = CreateLibraryLoadingView(new Grid().Columns("*").Rows("*").Children(ordinary, playlist));
        CollectionLoadingView.Skeleton.CompactList = true;
        return CollectionLoadingView.Root;
    }

    internal double CollectionRowHeight(bool compactRows) =>
        Ui.LikesState.LikedArtworkSize + (compactRows ? LibraryCards.CompactCardFooter + LibraryCards.CompactCardRowGap : 90);

    internal void SetCollectionPreviewHeight(ItemsControl grid, bool compactRows)
    {
        var rows = Math.Max(1, Math.Ceiling(grid.ItemsSource.Count / (double)Ui.LikesState.LibraryColumns));
        grid.Height = rows * CollectionRowHeight(compactRows) - (compactRows ? LibraryCards.CompactCardRowGap : 0);
    }

    internal ItemsControl CreateCollectionGrid(bool preview, bool compactRows = false)
    {
        var grid = new ItemsControl().Items(Array.Empty<LibraryItem>(), item => item.Title)
            .Background(Color.Transparent).BorderThickness(0).Padding(0).ItemPadding(new Thickness(0, 0, 24, 0))
            .ItemsLayout(new WrapLayout { ItemWidth = Ui.LikesState.LikedArtworkSize + 24, ItemHeight = CollectionRowHeight(compactRows) });
        CollectionGrids.Add((grid, preview, compactRows));
        if (preview) SetCollectionPreviewHeight(grid, compactRows);
        grid.ItemTemplate = new DelegateTemplate<LibraryItem>(context =>
        {
            var visual = CreateCollectionCardView();
            var image = visual.Cover; var playback = visual.Playback; var frame = visual.Frame;
            var title = visual.Title; var author = visual.Author; var followersIcon = visual.Followers;
            var subtitle = visual.Subtitle; var root = visual.Root;
            visual.TrackMenu = Ui.RowState.Menu.Attach(root, () => visual.Item?.Track);
            Ui.AttachTrackTitle(title, () => Ui.LibraryView.CollectionCards.TryGetValue(root, out var bound) ? bound.Item.Track : null);
            root.Click += () => { if (Ui.LibraryView.CollectionCards.TryGetValue(root, out var card)) Ui.Runtime.Run(() => OpenLibraryCardAsync(card.Item)); };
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
                ShareContent.TrackLink, item => Ui.Runtime.Run(() => OpenLibraryItemAsync(item)), item => Ui.Runtime.Run(() => PlayLibraryCollectionAsync(item)),
                item => Ui.Runtime.Run(() => EnqueueLibraryCollectionAsync(item)), () => !Ui.Runtime.Demo && Ui.Runtime.Api.Session != null,
                Ui.DialogsView.ShareDialog.Open, Ui.CopyText, Ui.OpenSoundCloudPage)).Model :
                item.Track != null ? visual.TrackMenu!.Model : null;
            playback.Reset();
            playback.IsVisible = item.Track != null || item.Playlist != null;
            playback.SetHovered(playback.IsVisible && root.IsMouseOver);
            RefreshCollectionCardPlayback(visual, animate: false);
            Ui.LibraryView.CollectionCards[root] = (item, image, frame, title, author, playback);
            collectionCardPositions[root] = index;
            title.Text = item.Title; author.Text = item.Subtitle;
            CollectionCardView.SetCollectionArtist(title, context.Get<StackPanel>("subtitle"), context.Get<Image>("followers"), item.User != null);
            SetCollectionCardSize(root, image, frame);
            Ui.Artwork.Covers.SetCollectionArtwork(image, item);
            Ui.Runtime.Run(() => LoadCollectionImageAsync(root, item));
        }, (_, _, _, context) =>
        {
            var root = context.Get<Button>("root");
            if (root.ContextMenu != null) PopupAppearance.MenuFor(root).Close(immediate: true, restoreFocus: false);
            root.ContextMenu = null;
            Ui.Artwork.Covers.ClearCardArtwork(context.Get<Image>("cover"));
            CollectionCard(root).Item = null;
            context.Get<TrackArtworkOverlay>("playback").Reset();
            Ui.LibraryView.CollectionCards.Remove(root);
            collectionCardPositions.Remove(root);
        });
        return grid;
    }

    internal void SetCollectionCardSize(Button root, Image image, Border frame)
    {
        root.Width = Ui.LikesState.LikedArtworkSize; frame.Width = frame.Height = Ui.LikesState.LikedArtworkSize;
        image.Width = image.Height = Ui.LikesState.LikedArtworkSize;
        if (Ui.LibraryView.CollectionCards.TryGetValue(root, out var card))
        {
            card.Title.Width = Ui.LikesState.LikedArtworkSize;
            card.Author.MaxWidth = Ui.LikesState.LikedArtworkSize - (card.Item.User != null ? 17 : 0);
            if (card.Item.User != null) frame.CornerRadius = Ui.LikesState.LikedArtworkSize / 2;
            else frame.CornerRadius = 6;
        }
    }

    private async Task LoadCollectionImageAsync(Button root, LibraryItem item)
    {
        var source = await Ui.Artwork.Loader.GetCollectionArtworkAsync(item);
        if (!Ui.Runtime.IsDisposed && Ui.LibraryView.CollectionCards.TryGetValue(root, out var card) && card.Item.Key == item.Key &&
            ArtworkLoader.CollectionArtworkUrl(card.Item) == ArtworkLoader.CollectionArtworkUrl(item))
            Ui.Artwork.Covers.SetCollectionArtwork(card.Cover, item, source, finished: true);
    }

    internal void InvalidateLibrarySource(string source)
    {
        Catalog.Invalidate(source);
        if (Ui.Navigation.CurrentPage.Value == Page.Library || Ui.Navigation.CurrentPage.Value != Page.LibraryCollection && NavigationRoute.IsCollectionPage(Ui.Navigation.CurrentPage.Value) && Ui.LibraryView.State.Source == source)
            Ui.Runtime.Run(() => RefreshLibrarySourceInPlaceAsync(source));
    }

    internal async Task RefreshLibrarySourceInPlaceAsync(string source)
    {
        var generation = Ui.Navigation.NavigationGeneration;
        var result = await Overview.LoadAsync(source);
        if (Ui.Runtime.IsDisposed || generation != Ui.Navigation.NavigationGeneration) return;
        if (Ui.Navigation.CurrentPage.Value == Page.Library) RefreshOverviewSections();
        else if (NavigationRoute.IsCollectionPage(Ui.Navigation.CurrentPage.Value) && Ui.Navigation.CurrentPage.Value != Page.LibraryCollection && Ui.LibraryView.State.Source == source)
        { Ui.LibraryView.State.Collection = result; RenderLibrarySection(); }
    }

    internal LibraryItem[] LibraryItems(string key) => Catalog.Items(key);

    internal void RefreshPendingOverview()
    {
        if (Overview.Deferred && Ui.Navigation.CurrentPage.Value == Page.Library) RefreshOverviewSections();
    }

    internal void RefreshOverviewSections()
    {
        if (Ui.PlayerControls.Expanded?.Host?.IsVisible == true) { Overview.Deferred = true; return; }
        Overview.Deferred = false;
        RefreshLibraryMixOverview();
        foreach (var (key, section) in OverviewSections)
        {
            var items = LibraryItems(key).Take(6).ToArray();
            var source = key is "playlists" or "albums" ? "collections" : key;
            overviewLoadingViews[key].SetLoading(Overview.Pending.Contains(source) && !Overview.Ready.Contains(source));
            Ui.Lists.SetPageItems(section.Grid, items, LoadingRowStyle.Card);
            section.Grid.Height = Math.Max(1, Math.Ceiling(items.Length / (double)Ui.LikesState.LibraryColumns)) * (Ui.LikesState.LikedArtworkSize + 90);
            section.Grid.IsVisible = items.Length > 0;
            section.Empty.IsVisible = items.Length == 0 && !Overview.Errors.ContainsKey(key) && !Overview.Pending.Contains(source);
            section.Empty.Text = Ui.Identity.User == null && !Ui.Runtime.Demo ? UiText.Get("auth.required.section") : UiText.Get("library.empty");
        }
        Ui.Artwork.RefreshCachedCollectionArtwork();
    }

    internal Task ShowLibrarySectionAsync(Page target) => Ui.Navigation.PageCoordinator.LoadAsync(new(target), async generation =>
    {
        Ui.LibraryView.State.Open(target, LibraryPages);
        var hasLocalHistory = target == Page.LibraryHistory && LocalRecent.Any(item => item.Track != null);
        RenderLibrarySection();
        Ui.LibraryView.State.Status.Value = "";
        CollectionLoadingView.SetLoading(Ui.LibraryView.State.Collection == null && !hasLocalHistory && !Ui.Runtime.Demo && Ui.Identity.User != null);
        var session = Ui.Runtime.Api.Session;
        var source = Ui.LibraryView.State.Source;
        var token = Ui.Navigation.History.Token;
        var result = await Overview.LoadAsync(source);
        await Ui.Artwork.PrepareCollectionArtworkAsync(target == Page.LibraryAlbums ? result.Items.Where(item => item.IsAlbum) :
            target == Page.LibraryPlaylists ? result.Items.Where(item => !item.IsAlbum) : result.Items, token);
        if (generation != Ui.Navigation.NavigationGeneration || Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session) return;
        Ui.LibraryView.State.Collection = result;
        RenderLibrarySection();
    });

    internal async Task RetryLibrarySectionAsync()
    {
        var target = Ui.Navigation.CurrentPage.Value;
        if (!Ui.LibraryView.State.Retry.Value || !NavigationRoute.IsCollectionPage(target) || target == Page.LibraryCollection) return;
        var generation = Ui.Navigation.NavigationGeneration;
        Ui.LibraryView.State.Retry.Value = false;
        if (Ui.Identity.BrowserSession is { } connected) await connected.ResetBlockedBrowserAsync(Ui.Navigation.History.Token);
        if (!Ui.Runtime.IsDisposed && generation == Ui.Navigation.NavigationGeneration) await ShowLibrarySectionAsync(target);
    }

    internal void RenderLibrarySection()
    {
        var items = Ui.Navigation.CurrentPage.Value == Page.LibraryCollection ? Ui.LibraryView.State.Collection?.Items ?? [] : LibraryItems(Ui.Navigation.CurrentPage.Value switch {
            Page.LibraryPlaylists => "playlists", Page.LibraryAlbums => "albums", _ => Ui.LibraryView.State.Source });
        var routeItem = Ui.Navigation.CurrentPage.Value == Page.LibraryCollection ? Ui.Navigation.History.Current.Route.Item : null;
        var detail = routeItem != null ? Ui.LibraryView.State.Details.GetValueOrDefault(routeItem.Key) : null;
        Ui.SetCollectionPresentation(detail?.Item ?? routeItem);
        Ui.Lists.SetPageItems(CollectionGrid, Ui.LibraryView.State.PlaylistVisible.Value ? [] : items, LoadingRowStyle.Card);
        if (Ui.LibraryView.State.PlaylistVisible.Value) Ui.RefreshCollectionTracks();
        else Ui.ClearCollectionTrackViews();
        Ui.Artwork.RefreshCachedCollectionArtwork();
        Ui.LibraryView.State.Status.Value = items.Length > 0 ? "" : Ui.Identity.User == null && !Ui.Runtime.Demo ? UiText.Get("auth.required.section") : UiText.Get("library.empty");
    }

    internal async Task LoadMoreLibraryAsync()
    {
        if (Ui.LibraryView.State.Collection?.NextHref is not { } url) return;
        var previous = Ui.LibraryView.State.Collection; var target = Ui.Navigation.CurrentPage.Value; var session = Ui.Runtime.Api.Session;
        var generation = Ui.Navigation.NavigationGeneration;
        var token = Ui.Navigation.History.Token;
        var next = await Ui.Runtime.Api.GetLibraryNextAsync(url, token);
        token.ThrowIfCancellationRequested();
        if (generation != Ui.Navigation.NavigationGeneration || Ui.Navigation.CurrentPage.Value != target || Ui.Runtime.Api.Session != session || Ui.Runtime.IsDisposed || Ui.LibraryView.State.Collection != previous) return;
        Ui.LibraryView.State.Append(next);
        if (target != Page.LibraryCollection) Catalog.Expanded(Ui.LibraryView.State.Source, Ui.LibraryView.State.Collection!);
        RenderLibrarySection(); RefreshOverviewSections();
    }

    internal Task OpenLibraryCardAsync(LibraryItem item) => item.Track is { } track ? Ui.OpenTrackAsync(track) : OpenLibraryItemAsync(item);

    internal async Task OpenLibraryItemAsync(LibraryItem item, int? selectedIndex = null)
    {
        if (item.User is { } profileUser) { await Ui.OpenUserProfileAsync(profileUser); return; }
        if (item.Track is { } track)
        {
            if (Ui.Navigation.CurrentPage.Value == Page.UserProfile) { await Ui.PlayUserTrackAsync(track); return; }
            if (Ui.IsCurrentTrack(track)) { await Ui.ToggleAsync(); return; }
            if (Ui.Navigation.CurrentPage.Value is Page.Search or Page.LibraryCollection) { Ui.Queue.SetQueue(track, selectedIndex); await Ui.PlayAsync(track); return; }
            Ui.Queue.CaptureQueueOrigin(recent: Ui.Navigation.CurrentPage.Value == Page.Library);
            var source = Ui.LibraryView.State.Collection ?? LibraryPages.GetValueOrDefault(Ui.Navigation.CurrentPage.Value == Page.LibraryHistory ? "history" : "recent");
            var data = (source?.Items ?? LibraryItems("recent")).Where(item => item.Track != null).Select(item => item.Track!).ToArray();
            var trackIndex = selectedIndex is { } cardIndex && source != null ? source.Items.Take(cardIndex).Count(item => item.Track != null) : (int?)null;
            Ui.Queue.StartQueueContext(new(Ui.Navigation.CurrentPage.Value == Page.LibraryHistory ? "history" : "recent", Ui.Queue.QueueOriginTitle, Ui.Queue.QueueOriginKind,
                source?.NextHref, LibraryCursor: true, Kind: Ui.Navigation.CurrentPage.Value == Page.LibraryHistory ? PlaybackContextKind.History : PlaybackContextKind.Recent), data, track, trackIndex);
            await Ui.PlayAsync(track); return;
        }
        await Ui.Navigation.PageCoordinator.LoadAsync(new(Page.LibraryCollection, Item: item), async _ =>
        {
            Ui.LibraryView.State.Title.Value = item.Title; Ui.LibraryView.State.Status.Value = "";
            Ui.LibraryView.State.Collection = null; Ui.SetCollectionPresentation(item);
            Ui.Lists.SetPageItems(CollectionGrid, Array.Empty<LibraryItem>(), LoadingRowStyle.Card);
            Ui.ClearCollectionTrackViews();
            CollectionLoadingView.Skeleton.CompactList = Ui.LibraryView.State.CollectionMode.Value == TrackViewMode.List;
            CollectionLoadingView.Skeleton.SetGeometry(Ui.LikesState.LikedArtworkSize, Ui.LikesState.LibraryColumns, Ui.LibraryView.State.PlaylistVisible.Value && Ui.LibraryView.State.CollectionMode.Value != TrackViewMode.Cards);
            CollectionLoadingView.SetLoading(!Ui.Runtime.Demo && Ui.Identity.User != null);
            var token = Ui.BeginLoad(); var session = Ui.Runtime.Api.Session;
            if (Ui.Runtime.Demo) { Ui.LibraryView.State.Status.Value = UiText.Get("demo.collections.unavailable"); return; }
            var detail = await Ui.Runtime.Api.GetCollectionDetailAsync(item, token);
            var result = detail.Tracks;
            await Ui.Artwork.PrepareTrackArtworkAsync(result.Tracks, token, mode: Ui.LibraryView.State.CollectionMode.Value);
            if (Ui.Runtime.IsDisposed || token.IsCancellationRequested || Ui.Runtime.Api.Session != session) return;
            Ui.LibraryView.State.Title.Value = detail.Item.Title;
            Ui.LibraryView.State.Details[item.Key] = detail;
            Ui.LibraryView.State.Collection = new(result.Tracks.Select(LibraryItem.FromTrack).ToArray(), result.NextHref);
            Ui.Runtime.Run(Ui.LoadFollowingAsync);
            RenderLibrarySection();
        });
    }

    internal void ClearLibraryData()
    {
        Ui.RowState.RevealedWaveforms.Clear();
        Ui.PlaybackState.UnavailableRecommendations.Clear();
        Overview.Clear();
        Ui.LibraryView.State.Clear(); Ui.ResetCollectionActions();
        Ui.ResetProfile();
        Catalog.Clear(); Ui.Artwork.Loader.CollectionImages.Clear(); collectionCardPositions.Clear();
        SetLikesLoading(false); CollectionLoadingView.SetLoading(false);
        Ui.ClearHome();
        RefreshOverviewSections();
    }
    internal readonly List<LibraryLoadingView> LibraryLoadingViews = [];

    internal LibraryLoadingView CreateLibraryLoadingView(FrameworkElement content, bool preview = false)
    {
        var view = new LibraryLoadingView(content, preview);
        view.Skeleton.SetGeometry(Ui.LikesState.LikedArtworkSize, Ui.LikesState.LibraryColumns, false);
        LibraryLoadingViews.Add(view);
        return view;
    }

    internal void SetLikesLoading(bool loading)
    {
        if (Ui.LibraryView.State.LikesLoading == loading) return;
        Ui.LibraryView.State.LikesLoading = loading;
        LikesLoadingView.SetLoading(loading); OverviewLikesLoadingView.SetLoading(loading);
        overviewLikesEmpty.IsVisible = !loading && !Ui.LibraryView.State.HasTracks.Value;
        Ui.RefreshLikedViews();
    }
}
