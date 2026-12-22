using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;
using Pookie.App.Playback;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly Dictionary<Button, LikedTrackTile> likedTiles = [];
    private readonly Dictionary<Image, (long Id, string? Url)> likedArtworkTracks = [];
    private ItemsControl likedGrid = null!;
    private ItemsControl likedList = null!;
    private ItemsControl likedCompactList = null!;
    private ItemsControl LikedTrackView => libraryState.LikesMode.Value switch { TrackViewMode.Waveform => likedList, TrackViewMode.List => likedCompactList, _ => likedGrid };
    private TextBox likedFilter = null!;
    private StackPanel likedFilterNotice = null!;
    private TextBlock likedFilterStatus = null!;
    private Button likedFilterRetry = null!;
    private SearchActivityGlyph likedFilterGlyph = null!;
    private DebouncedAction likedFilterDebounce = null!;
    private bool FilteringLikes => page.Value == Page.LibraryTracks && !string.IsNullOrWhiteSpace(libraryState.LikesFilter);
    private double likedArtworkSize = 176;
    private int libraryColumns = 6;

    private StackPanel libraryTabs = null!;
    private static bool ShowsLibraryTabs(Page value) => IsLibrary(value) && value != Page.LibraryCollection;

    private FrameworkElement LibraryTabs() => libraryTabs = new StackPanel().Horizontal().Spacing(22)
        .BindIsVisible(page, ShowsLibraryTabs).Children(
            LibraryTab(UiText.Get("library.overview"), Page.Library, () =>
            {
                if (!demo && me != null && libraryState.Likes == null) { Run(() => LikesAsync()); return; }
                pageCoordinator.Begin(new(Page.Library));
                RefreshNavVisuals();
                if (libraryState.Likes != null) ReplaceTracks(libraryState.Likes);
                RefreshLibraryCards();
                RefreshOverviewSections();
                RestoreNavigationScroll(0);
                Run(overview.RefreshAsync);
            }),
            LibraryTab(UiText.Get("library.likes"), Page.LibraryTracks, ShowLibraryTracks),
            LibraryTab(UiText.Get("library.mixes"), Page.LibraryMixes, () => Run(() => ShowLibrarySectionAsync(Page.LibraryMixes))),
            LibraryTab(UiText.Get("library.playlists"), Page.LibraryPlaylists, () => Run(() => ShowLibrarySectionAsync(Page.LibraryPlaylists))),
            LibraryTab(UiText.Get("library.albums"), Page.LibraryAlbums, () => Run(() => ShowLibrarySectionAsync(Page.LibraryAlbums))),
            LibraryTab(UiText.Get("library.stations"), Page.LibraryStations, () => Run(() => ShowLibrarySectionAsync(Page.LibraryStations))),
            LibraryTab(UiText.Get("library.following"), Page.LibraryFollowing, () => Run(() => ShowLibrarySectionAsync(Page.LibraryFollowing))),
            LibraryTab(UiText.Get("header.history"), Page.LibraryHistory, () => Run(() => ShowLibrarySectionAsync(Page.LibraryHistory))));

    private Button LibraryTab(string label, Page target, Action action) =>
        SectionTabs.Create(label, page, target, action, showsTabs: ShowsLibraryTabs);

    private LikedTrackTile CreateTrackTile(Action<SoundCloudTrack> select, Action<SoundCloudTrack> open,
        string marker = "heart-filled", Func<bool>? pauseHover = null)
    {
        var tile = new LikedTrackTile(covers.ArtworkLayer, (cover, play) => covers.CreateCoverPlayback(cover, play),
            select, open, marker, pauseHover);
        AttachUserLink(tile.Author, () => tile.Track?.User);
        return tile;
    }

    private ItemsControl CreateLikedGrid(Dictionary<Button, LikedTrackTile> tiles)
    {
        var grid = new ItemsControl().Items(Array.Empty<SoundCloudTrack>(), track => track.Title)
            .Background(Color.Transparent).BorderThickness(0).Padding(0)
            .ItemPadding(new Thickness(0, 0, 24, 0)).ItemsLayout(new WrapLayout { ItemWidth = likedArtworkSize + 24, ItemHeight = likedArtworkSize + 90 });
        grid.ItemTemplate = new DelegateTemplate<SoundCloudTrack>(context =>
        {
            var tile = CreateTrackTile(SelectLibraryTrack, track => Run(() => trackDetails.OpenAsync(track)),
                pauseHover: () => LibraryPointerPaused && page.Value == Page.LibraryTracks);
            tile.SetSize(likedArtworkSize);
            trackMenu.Attach(tile.Root, () => tile.Track);
            AttachTrackTitle(tile.Title, () => tile.Track);
            context.Register("tile", tile.Root);
            tiles.Add(tile.Root, tile);
            return CreateLikedItemMotion(tile.Root, grid, context);
        }, (_, track, _, context) =>
        {
            var tile = tiles[context.Get<Button>("tile")];
            BindLikedItemMotion(context, track.Id);
            tile.Track = track;
            tile.Title.Text = track.Title;
            tile.Author.Text = track.Author;
            tile.SetSize(likedArtworkSize);
            tile.SetPlaying(LibraryTrackSelected(track), isPlaying.Value, animate: false);
            covers.SetCardArtwork(tile.Cover, artworkLoader.LibraryCoverCache.GetValueOrDefault(track.Id), track.ArtworkUrl ?? track.User?.AvatarUrl);
            likedArtworkTracks[tile.Cover] = (track.Id, track.ArtworkUrl ?? track.User?.AvatarUrl);
            Run(() => LoadLikedArtworkAsync(tile.Cover, track));
        }, (_, _, _, context) =>
        {
            ClearLikedItemMotion(context);
            var tile = tiles[context.Get<Button>("tile")];
            tile.Track = null;
            tile.Reset();
            covers.ClearCardArtwork(tile.Cover);
            likedArtworkTracks.Remove(tile.Cover);
        });
        grid.SizeChanged += e => UpdateLikedGridSize(e.NewSize.Width);
        return grid;
    }

    private FrameworkElement LikedTracksPage()
    {
        likedGrid = CreateLikedGrid(likedTiles);
        likedList = CreateLikedList();
        likedCompactList = CreateLikedCompactList();
        likesLoadingView = CreateLibraryLoadingView(new Grid().Columns("*").Rows("*").Children(
            likedGrid.BindIsVisible(libraryState.LikesMode, value => value == TrackViewMode.Cards),
            likedList.BindIsVisible(libraryState.LikesMode, value => value == TrackViewMode.Waveform),
            likedCompactList.IsVisible(false)));
        likesLoadingView.Skeleton.CompactList = libraryState.LikesMode.Value == TrackViewMode.List;
        likesLoadingView.Skeleton.SetGeometry(likedArtworkSize, libraryColumns, libraryState.LikesMode.Value != TrackViewMode.Cards);
        libraryState.LikesMode.Changed += () =>
        {
            likesLoadingView.Skeleton.CompactList = libraryState.LikesMode.Value == TrackViewMode.List;
            likesLoadingView.Skeleton.SetGeometry(likedArtworkSize, libraryColumns, libraryState.LikesMode.Value != TrackViewMode.Cards);
            RefreshLikedFilterState();
            if (paginationLoading.Value && page.Value == Page.LibraryTracks) RefreshPaginationSkeletons(true);
        };
        likedFilterDebounce = new(() =>
        {
            libraryState.LikesFilter = likedFilter.Text;
            if (page.Value == Page.LibraryTracks) { failedPageCursor = null; emptyPageStreak = 0; }
            RefreshLikedViews();
        });
        likedFilter = new TextBox().Placeholder(UiText.Get("collection.filter.placeholder")).OnTextChanged(value =>
        {
            likedFilterDebounce.Schedule(string.IsNullOrWhiteSpace(value));
            RefreshLikedFilterState();
        });
        likedFilter.OnKeyDown(e => { if (e.Key == Key.Enter) { e.Handled = true; likedFilterDebounce.Flush(); } });
        likedFilterGlyph = new SearchActivityGlyph(TrackButtons.OnSurface);
        page.Changed += () =>
        {
            if (page.Value == Page.LibraryTracks) RefreshLikedFilterState();
            else
            {
                if (likedFilterDebounce.Pending) likedFilterDebounce.Flush();
                likedFilterGlyph.SetLoading(false);
            }
        };
        likedFilterStatus = new TextBlock().Foreground(Muted).FontSize(13).CenterVertical();
        likedFilterRetry = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.retry")).FontSize(13),
            RetryLikedFilter, TrackButtons.Text, 32);
        likedFilterNotice = new StackPanel().Horizontal().Spacing(12).DockTop().IsVisible(false)
            .Children(likedFilterStatus, likedFilterRetry);
        paginationLoading.Changed += RefreshLikedFilterState;
        likesLoadingView.ContentRevealed += RefreshLikedFilterState;
        var tools = TrackViewSwitch(libraryState.LikesMode);
        var filterField = MaterialSearchField.CreateGlass(likedFilter, liveGlass: true, activity: likedFilterGlyph);
        return new DockPanel().LastChildFill().Spacing(22).Padding(0, 14, 0, 0).Children(
            new Grid().Columns("*,Auto,320").Rows("Auto").Spacing(16).DockTop().Children(
                LikedSectionTitle().Column(0),
                tools.Column(1), filterField.Column(2)),
            likedFilterNotice,
            new Grid().Columns("*").Rows("*").Children(
                likesLoadingView.Root,
                new TextBlock().Text(UiText.Get("collection.filter.empty"))
                    .Foreground(Muted).FontSize(14)
                    .TextWrapping(TextWrapping.Wrap).Top().Margin(0, 24).BindIsVisible(libraryState.LikesEmpty)));
    }

    private FrameworkElement TrackViewSwitch(ObservableValue<TrackViewMode> mode) =>
        new StackPanel().Horizontal().Spacing(12).CenterVertical().Children(
            new TextBlock().Text(UiText.Get("common.view")).FontSize(13).SemiBold().Foreground(Muted).CenterVertical(),
            new GlassToolGroup(new StackPanel().Horizontal().Spacing(4).Children(
                TrackViewButton("squares-four", TrackViewMode.Cards, mode), TrackViewButton("waveform", TrackViewMode.Waveform, mode),
                TrackViewButton("list-bullets", TrackViewMode.List, mode)), new Thickness(4)));

    private Button TrackViewButton(string icon, TrackViewMode selected, ObservableValue<TrackViewMode> mode)
    {
        var image = Icons.TintableView(icon, 20, out var ink);
        var button = new HeaderButton(new CornerRadius(16)).Width(40).Height(32)
            .Content(image.Center()).OnClick(() => mode.Value = selected)
            .Hint(selected switch { TrackViewMode.Cards => UiText.Get("library.layout.square"), TrackViewMode.Waveform => UiText.Get("library.layout.waveform"), _ => UiText.Get("library.layout.list") });
        button.UseAnimatedInk(ink, NavInk, NavHover, Color.White);
        void Refresh() => button.SetSelected(mode.Value == selected);
        mode.Changed += Refresh; Refresh();
        return button;
    }

    private void RefreshLikedViews()
    {
        if (page.Value != Page.LibraryTracks) return;
        var visible = libraryState.FilteredLikes(tracks);
        SetPageItems(likedGrid, visible, LoadingRowStyle.Card);
        SetPageItems(likedList, visible, LoadingRowStyle.Waveform);
        SetPageItems(likedCompactList, visible, LoadingRowStyle.Compact);
        if (paginationLoading.Value) RefreshPaginationSkeletons(true);
        RefreshLikedFilterState();
    }

    private void RefreshLikedFilterState()
    {
        if (page.Value != Page.LibraryTracks) return;
        // A fixed-height presenter can retain its last arranged empty row.
        likedCompactList.IsVisible = libraryState.LikesMode.Value == TrackViewMode.List && pageItems.TryGetValue(likedCompactList, out var compact) && compact.DataCount > 0;
        var incomplete = FilteringLikes && nextHref != null;
        var failed = incomplete && !paginationLoading.Value &&
            (failedPageCursor == nextHref || loadedPageCursors.Contains(nextHref!));
        var pending = likedFilterDebounce.Pending;
        likedFilterGlyph.SetLoading(libraryState.LikesLoading || pending || incomplete && !failed);
        likedFilterNotice.IsVisible = !libraryState.LikesLoading && failed && !pending;
        likedFilterStatus.IsVisible = failed && !pending;
        likedFilterStatus.Text = UiText.Get("likes.verifyFailed");
        likedFilterRetry.IsVisible = failed && !pending;
        libraryState.LikesEmpty.Value = !pending && !libraryState.LikesLoading && !likesLoadingView.Skeleton.IsVisible && !paginationLoading.Value && !incomplete &&
            pageItems.TryGetValue(likedList, out var source) && source.DataCount == 0;
    }

    private void RetryLikedFilter()
    {
        if (!FilteringLikes || paginationLoading.Value || nextHref == null) return;
        failedPageCursor = null; emptyPageStreak = 0; loadedPageCursors.Remove(nextHref);
        RefreshLikedFilterState();
        CheckPageEnd();
    }

    private void UpdateLikedGridSize(double width)
    {
        if (likedGrid == null || width <= 0) return;
        // Native scrollbars overlay the viewport and do not reduce its layout width.
        var available = Math.Max(200, width);
        var columns = Math.Clamp((int)Math.Floor((available + 24) / (170 + 24)), 1, 6);
        var columnsChanged = libraryColumns != columns;
        if (columnsChanged) searchLayoutPending = true;
        libraryColumns = columns;
        var cellWidth = Math.Floor(available / columns);
        var artworkSize = cellWidth - 24;
        if (!columnsChanged && Math.Abs(artworkSize - likedArtworkSize) < 0.1) return;
        likedArtworkSize = artworkSize;
        if (columnsChanged && homeSections.FirstOrDefault(section => section.Key == "recommendations") is { } discovery)
            BindHomeSectionItems(discovery);
        foreach (var view in libraryLoadingViews)
            view.Skeleton.SetGeometry(artworkSize, columns, view == homeLoadingView || (view == searchLoadingView ? searchSection.Value == SearchSection.Tracks : (view == likesLoadingView && libraryState.LikesMode.Value != TrackViewMode.Cards || view == collectionLoadingView && libraryState.PlaylistVisible.Value && libraryState.CollectionMode.Value != TrackViewMode.Cards)));
        foreach (var grid in new[] { libraryGrid, likedGrid })
            if (grid != null) { grid.ItemsLayout(new WrapLayout { ItemWidth = cellWidth, ItemHeight = artworkSize + 90 }); grid.InvalidateMeasure(); }
        foreach (var tile in likedTiles.Values.Concat(libraryTiles.Values)) tile.SetSize(artworkSize);
        if (libraryGrid != null) libraryGrid.Height = Math.Max(1, Math.Ceiling(Math.Min(6, tracks.Count) / (double)columns)) * (artworkSize + 90);
        foreach (var (grid, preview, compactRows) in collectionGrids)
        {
            grid.ItemsLayout(new WrapLayout { ItemWidth = cellWidth, ItemHeight = CollectionRowHeight(compactRows) }); grid.InvalidateMeasure();
            if (preview) SetCollectionPreviewHeight(grid, compactRows);
        }
        foreach (var (root, card) in collectionCards) SetCollectionCardSize(root, card.Cover, card.Frame);
    }

    private void RefreshLikedPlayback()
    {
        foreach (var tile in likedTiles.Values.Concat(libraryTiles.Values)) tile.SetPlaying(tile.Track != null && LibraryTrackSelected(tile.Track), isPlaying.Value);
        RefreshCollectionCardsPlayback();
        RefreshHomeMixPlayback();
        RefreshUserProfilePlayback();
        RefreshLikedRows();
    }

    // Content pages reflect the recording, independently of its queue origin.
    private bool IsCurrentTrack(SoundCloudTrack? track) => track != null && current?.Id == track.Id;
    private bool LibraryTrackSelected(SoundCloudTrack track) => IsCurrentTrack(track);

    private async Task LoadLikedArtworkAsync(Image image, SoundCloudTrack track)
    {
        var url = track.ArtworkUrl ?? track.User?.AvatarUrl;
        var source = await artworkLoader.GetLibraryArtworkAsync(track);
        if (!disposed && likedArtworkTracks.TryGetValue(image, out var binding) && binding == (track.Id, url))
            covers.SetCardArtwork(image, source, url, finished: true);
    }
}
