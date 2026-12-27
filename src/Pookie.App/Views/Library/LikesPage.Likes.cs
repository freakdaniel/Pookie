using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class LikesPage
{
    internal readonly Dictionary<Button, LikedTrackTile> LikedTiles = [];
    internal readonly Dictionary<Image, (long Id, string? Url)> LikedArtworkTracks = [];

    internal ItemsControl LikedGrid { get; private set; } = null!;

    internal ItemsControl LikedList { get; private set; } = null!;

    internal ItemsControl LikedCompactList { get; private set; } = null!;
    internal ItemsControl LikedTrackView => Ui.LibraryView.State.LikesMode.Value switch { TrackViewMode.Waveform => LikedList, TrackViewMode.List => LikedCompactList, _ => LikedGrid };

    internal TextBox LikedFilter { get; private set; } = null!;

    internal StackPanel LikedFilterNotice { get; private set; } = null!;

    internal TextBlock LikedFilterStatus { get; private set; } = null!;

    internal Button LikedFilterRetry { get; private set; } = null!;

    internal SearchActivityGlyph LikedFilterGlyph { get; private set; } = null!;

    internal DebouncedAction LikedFilterDebounce { get; private set; } = null!;
    internal bool FilteringLikes => Ui.Navigation.CurrentPage.Value == Page.LibraryTracks && !string.IsNullOrWhiteSpace(Ui.LibraryView.State.LikesFilter);

    internal StackPanel Tabs { get; private set; } = null!;

    private static bool ShowsLibraryTabs(Page value) => LibraryItemRules.IsLibrary(value) && value != Page.LibraryCollection;

    internal FrameworkElement LibraryTabs() => Tabs = new StackPanel().Horizontal().Spacing(22)
        .BindIsVisible(Ui.Navigation.CurrentPage, ShowsLibraryTabs).Children(
            LibraryTab(UiText.Get("library.overview"), Page.Library, () =>
            {
                if (!Ui.Runtime.Demo && Ui.Identity.User != null && Ui.LibraryView.State.Likes == null) { Ui.Runtime.Run(() => LikesAsync()); return; }
                Ui.Navigation.PageCoordinator.Begin(new(Page.Library));
                Ui.RefreshNavVisuals();
                if (Ui.LibraryView.State.Likes != null) ReplaceTracks(Ui.LibraryView.State.Likes);
                Ui.Library.RefreshLibraryCards();
                Ui.Library.RefreshOverviewSections();
                Ui.RestoreNavigationScroll(0);
                Ui.Runtime.Run(Ui.Library.Overview.RefreshAsync);
            }),
            LibraryTab(UiText.Get("library.likes"), Page.LibraryTracks, ShowLibraryTracks),
            LibraryTab(UiText.Get("library.mixes"), Page.LibraryMixes, () => Ui.Runtime.Run(() => Ui.Library.ShowLibrarySectionAsync(Page.LibraryMixes))),
            LibraryTab(UiText.Get("library.playlists"), Page.LibraryPlaylists, () => Ui.Runtime.Run(() => Ui.Library.ShowLibrarySectionAsync(Page.LibraryPlaylists))),
            LibraryTab(UiText.Get("library.albums"), Page.LibraryAlbums, () => Ui.Runtime.Run(() => Ui.Library.ShowLibrarySectionAsync(Page.LibraryAlbums))),
            LibraryTab(UiText.Get("library.stations"), Page.LibraryStations, () => Ui.Runtime.Run(() => Ui.Library.ShowLibrarySectionAsync(Page.LibraryStations))),
            LibraryTab(UiText.Get("library.following"), Page.LibraryFollowing, () => Ui.Runtime.Run(() => Ui.Library.ShowLibrarySectionAsync(Page.LibraryFollowing))),
            LibraryTab(UiText.Get("header.history"), Page.LibraryHistory, () => Ui.Runtime.Run(() => Ui.Library.ShowLibrarySectionAsync(Page.LibraryHistory))));

    private Button LibraryTab(string label, Page target, Action action) =>
        SectionTabs.Create(label, Ui.Navigation.CurrentPage, target, action, showsTabs: ShowsLibraryTabs);

    internal LikedTrackTile CreateTrackTile(Action<SoundCloudTrack> select, Action<SoundCloudTrack> open,
        string marker = "heart-filled", Func<bool>? pauseHover = null)
    {
        var tile = new LikedTrackTile(Ui.Artwork.Covers.ArtworkLayer, (cover, play) => Ui.Artwork.Covers.CreateCoverPlayback(cover, play),
            select, open, marker, pauseHover);
        Ui.AttachUserLink(tile.Author, () => tile.Track?.User);
        return tile;
    }

    internal ItemsControl CreateLikedGrid(Dictionary<Button, LikedTrackTile> tiles)
    {
        var grid = new ItemsControl().Items(Array.Empty<SoundCloudTrack>(), track => track.Title)
            .Background(Color.Transparent).BorderThickness(0).Padding(0)
            .ItemPadding(new Thickness(0, 0, 24, 0)).ItemsLayout(new WrapLayout { ItemWidth = Ui.LikesState.LikedArtworkSize + 24, ItemHeight = Ui.LikesState.LikedArtworkSize + 90 });
        grid.ItemTemplate = new DelegateTemplate<SoundCloudTrack>(context =>
        {
            var tile = CreateTrackTile(SelectLibraryTrack, track => Ui.Runtime.Run(() => Ui.OpenTrackAsync(track)),
                pauseHover: () => Ui.GetLibraryPointerPaused() && Ui.Navigation.CurrentPage.Value == Page.LibraryTracks);
            tile.SetSize(Ui.LikesState.LikedArtworkSize);
            Ui.RowState.Menu.Attach(tile.Root, () => tile.Track);
            Ui.AttachTrackTitle(tile.Title, () => tile.Track);
            context.Register("tile", tile.Root);
            tiles.Add(tile.Root, tile);
            return CreateLikedItemMotion(tile.Root, grid, context);
        }, (_, track, _, context) =>
        {
            var tile = tiles[context.Get<Button>("tile")];
            BindLikedItemMotion(context, track.Id);
            tile.Track = track;
            tile.PlaybackButton.IsEnabled = Ui.Queue.State.CanPlay(track);
            tile.Title.Text = track.Title;
            tile.Author.Text = track.Author;
            tile.SetSize(Ui.LikesState.LikedArtworkSize);
            tile.SetPlaying(LibraryTrackSelected(track), Ui.PlaybackState.IsPlaying.Value, animate: false);
            Ui.Artwork.Covers.SetCardArtwork(tile.Cover, Ui.Artwork.Loader.LibraryCoverCache.GetValueOrDefault(track.Id), track.ArtworkUrl ?? track.User?.AvatarUrl);
            LikedArtworkTracks[tile.Cover] = (track.Id, track.ArtworkUrl ?? track.User?.AvatarUrl);
            Ui.Runtime.Run(() => LoadLikedArtworkAsync(tile.Cover, track));
        }, (_, _, _, context) =>
        {
            LibraryCards.ClearLikedItemMotion(context);
            var tile = tiles[context.Get<Button>("tile")];
            tile.Track = null;
            tile.Reset();
            Ui.Artwork.Covers.ClearCardArtwork(tile.Cover);
            LikedArtworkTracks.Remove(tile.Cover);
        });
        grid.SizeChanged += e => UpdateLikedGridSize(e.NewSize.Width);
        return grid;
    }

    internal FrameworkElement LikedTracksPage()
    {
        LikedGrid = CreateLikedGrid(LikedTiles);
        LikedList = Ui.CreateLikedList();
        LikedCompactList = CreateLikedCompactList();
        Ui.Library.LikesLoadingView = Ui.Library.CreateLibraryLoadingView(new Grid().Columns("*").Rows("*").Children(
            LikedGrid.BindIsVisible(Ui.LibraryView.State.LikesMode, value => value == TrackViewMode.Cards),
            LikedList.BindIsVisible(Ui.LibraryView.State.LikesMode, value => value == TrackViewMode.Waveform),
            LikedCompactList.IsVisible(false)));
        Ui.Library.LikesLoadingView.Skeleton.CompactList = Ui.LibraryView.State.LikesMode.Value == TrackViewMode.List;
        Ui.Library.LikesLoadingView.Skeleton.SetGeometry(Ui.LikesState.LikedArtworkSize, Ui.LikesState.LibraryColumns, Ui.LibraryView.State.LikesMode.Value != TrackViewMode.Cards);
        Ui.LibraryView.State.LikesMode.Changed += () =>
        {
            Ui.Library.LikesLoadingView.Skeleton.CompactList = Ui.LibraryView.State.LikesMode.Value == TrackViewMode.List;
            Ui.Library.LikesLoadingView.Skeleton.SetGeometry(Ui.LikesState.LikedArtworkSize, Ui.LikesState.LibraryColumns, Ui.LibraryView.State.LikesMode.Value != TrackViewMode.Cards);
            RefreshLikedFilterState();
            if (Ui.Navigation.PaginationLoading.Value && Ui.Navigation.CurrentPage.Value == Page.LibraryTracks) Ui.RefreshPaginationSkeletons(true);
        };
        LikedFilterDebounce = new(() =>
        {
            Ui.LibraryView.State.LikesFilter = LikedFilter.Text;
            if (Ui.Navigation.CurrentPage.Value == Page.LibraryTracks) { Ui.Navigation.Pagination.Resume(); }
            RefreshLikedViews();
        });
        LikedFilter = new TextBox().Placeholder(UiText.Get("collection.filter.placeholder")).OnTextChanged(value =>
        {
            LikedFilterDebounce.Schedule(string.IsNullOrWhiteSpace(value));
            RefreshLikedFilterState();
        });
        LikedFilter.OnKeyDown(e => { if (e.Key == Key.Enter) { e.Handled = true; LikedFilterDebounce.Flush(); } });
        LikedFilterGlyph = new SearchActivityGlyph(TrackButtons.OnSurface);
        Ui.Navigation.CurrentPage.Changed += () =>
        {
            if (Ui.Navigation.CurrentPage.Value == Page.LibraryTracks) RefreshLikedFilterState();
            else
            {
                if (LikedFilterDebounce.Pending) LikedFilterDebounce.Flush();
                LikedFilterGlyph.SetLoading(false);
            }
        };
        LikedFilterStatus = new TextBlock().Foreground(ShellAppearance.Muted).FontSize(13).CenterVertical();
        LikedFilterRetry = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.retry")).FontSize(13),
            RetryLikedFilter, TrackButtons.Text, 32);
        LikedFilterNotice = new StackPanel().Horizontal().Spacing(12).DockTop().IsVisible(false)
            .Children(LikedFilterStatus, LikedFilterRetry);
        Ui.Navigation.PaginationLoading.Changed += RefreshLikedFilterState;
        Ui.Library.LikesLoadingView.ContentRevealed += RefreshLikedFilterState;
        var tools = TrackViewSwitch(Ui.LibraryView.State.LikesMode);
        var filterField = MaterialSearchField.CreateGlass(LikedFilter, liveGlass: true, activity: LikedFilterGlyph);
        return new DockPanel().LastChildFill().Spacing(22).Padding(0, 14, 0, 0).Children(
            new Grid().Columns("*,Auto,320").Rows("Auto").Spacing(16).DockTop().Children(
                LikedSectionTitle().Column(0),
                tools.Column(1), filterField.Column(2)),
            LikedFilterNotice,
            new Grid().Columns("*").Rows("*").Children(
                Ui.Library.LikesLoadingView.Root,
                new TextBlock().Text(UiText.Get("collection.filter.empty"))
                    .Foreground(ShellAppearance.Muted).FontSize(14)
                    .TextWrapping(TextWrapping.Wrap).Top().Margin(0, 24).BindIsVisible(Ui.LibraryView.State.LikesEmpty)));
    }

    internal FrameworkElement TrackViewSwitch(ObservableValue<TrackViewMode> mode) =>
        new StackPanel().Horizontal().Spacing(12).CenterVertical().Children(
            new TextBlock().Text(UiText.Get("common.view")).FontSize(13).SemiBold().Foreground(ShellAppearance.Muted).CenterVertical(),
            new GlassToolGroup(new StackPanel().Horizontal().Spacing(4).Children(
                TrackViewButton("squares-four", TrackViewMode.Cards, mode), TrackViewButton("waveform", TrackViewMode.Waveform, mode),
                TrackViewButton("list-bullets", TrackViewMode.List, mode)), new Thickness(4)));

    private HeaderButton TrackViewButton(string icon, TrackViewMode selected, ObservableValue<TrackViewMode> mode)
    {
        var image = Icons.TintableView(icon, 20, out var ink);
        var button = new HeaderButton(new CornerRadius(16)).Width(40).Height(32)
            .Content(image.Center()).OnClick(() => mode.Value = selected)
            .Hint(selected switch { TrackViewMode.Cards => UiText.Get("library.layout.square"), TrackViewMode.Waveform => UiText.Get("library.layout.waveform"), _ => UiText.Get("library.layout.list") });
        button.UseAnimatedInk(ink, ShellAppearance.NavInk, ShellAppearance.NavHover, Color.White);
        void Refresh() => button.SetSelected(mode.Value == selected);
        mode.Changed += Refresh; Refresh();
        return button;
    }

    internal void RefreshLikedViews()
    {
        if (Ui.Navigation.CurrentPage.Value != Page.LibraryTracks) return;
        var visible = Ui.LibraryView.State.FilteredLikes(Ui.LikesState.Tracks);
        Ui.Lists.SetPageItems(LikedGrid, visible, LoadingRowStyle.Card);
        Ui.Lists.SetPageItems(LikedList, visible, LoadingRowStyle.Waveform);
        Ui.Lists.SetPageItems(LikedCompactList, visible, LoadingRowStyle.Compact);
        if (Ui.Navigation.PaginationLoading.Value) Ui.RefreshPaginationSkeletons(true);
        RefreshLikedFilterState();
    }

    private void RefreshLikedFilterState()
    {
        if (Ui.Navigation.CurrentPage.Value != Page.LibraryTracks) return;
        // A fixed-height presenter can retain its last arranged empty row.
        LikedCompactList.IsVisible = Ui.LibraryView.State.LikesMode.Value == TrackViewMode.List && Ui.Lists.PageItems.TryGetValue(LikedCompactList, out var compact) && compact.DataCount > 0;
        var incomplete = FilteringLikes && Ui.LikesState.NextHref != null;
        var failed = incomplete && !Ui.Navigation.PaginationLoading.Value &&
            Ui.Navigation.Pagination.HasAttempted(Ui.LikesState.NextHref!);
        var pending = LikedFilterDebounce.Pending;
        LikedFilterGlyph.SetLoading(Ui.LibraryView.State.LikesLoading || pending || incomplete && !failed);
        LikedFilterNotice.IsVisible = !Ui.LibraryView.State.LikesLoading && failed && !pending;
        LikedFilterStatus.IsVisible = failed && !pending;
        LikedFilterStatus.Text = UiText.Get("likes.verifyFailed");
        LikedFilterRetry.IsVisible = failed && !pending;
        Ui.LibraryView.State.LikesEmpty.Value = !pending && !Ui.LibraryView.State.LikesLoading && !Ui.Library.LikesLoadingView.Skeleton.IsVisible && !Ui.Navigation.PaginationLoading.Value && !incomplete &&
            Ui.Lists.PageItems.TryGetValue(LikedList, out var source) && source.DataCount == 0;
    }

    internal void RetryLikedFilter()
    {
        if (!FilteringLikes || Ui.Navigation.PaginationLoading.Value || Ui.LikesState.NextHref == null) return;
        Ui.Navigation.Pagination.Retry(Ui.LikesState.NextHref);
        RefreshLikedFilterState();
        Ui.CheckPageEnd();
    }

    internal void UpdateLikedGridSize(double width)
    {
        if (LikedGrid == null || width <= 0) return;
        // Native scrollbars overlay the viewport and do not reduce its layout width.
        var available = Math.Max(200, width);
        var columns = Math.Clamp((int)Math.Floor((available + 24) / (170 + 24)), 1, 6);
        var columnsChanged = Ui.LikesState.LibraryColumns != columns;
        if (columnsChanged) Ui.SearchState.SearchLayoutPending = true;
        Ui.LikesState.LibraryColumns = columns;
        var cellWidth = Math.Floor(available / columns);
        var artworkSize = cellWidth - 24;
        if (!columnsChanged && Math.Abs(artworkSize - Ui.LikesState.LikedArtworkSize) < 0.1) return;
        Ui.LikesState.LikedArtworkSize = artworkSize;
        if (columnsChanged) Ui.ReflowRecommendations();
        foreach (var view in Ui.Library.LibraryLoadingViews)
        {
            var useRows = view == Ui.Navigation.HomeLoadingView ||
                (view == Ui.SearchState.SearchLoadingView
                    ? Ui.SearchState.Section.Value == SearchSection.Tracks
                    : view == Ui.Library.LikesLoadingView && Ui.LibraryView.State.LikesMode.Value != TrackViewMode.Cards ||
                      view == Ui.Library.CollectionLoadingView && Ui.LibraryView.State.PlaylistVisible.Value &&
                      Ui.LibraryView.State.CollectionMode.Value != TrackViewMode.Cards);
            view.Skeleton.SetGeometry(artworkSize, columns, useRows);
        }
        foreach (var grid in new[] { Ui.Library.LibraryGrid, LikedGrid })
            if (grid != null) { grid.ItemsLayout(new WrapLayout { ItemWidth = cellWidth, ItemHeight = artworkSize + 90 }); grid.InvalidateMeasure(); }
        foreach (var tile in LikedTiles.Values.Concat(Ui.Library.LibraryTiles.Values)) tile.SetSize(artworkSize);
        Ui.Library.LibraryGrid?.Height = Math.Max(1, Math.Ceiling(Math.Min(6, Ui.LikesState.Tracks.Count) / (double)columns)) * (artworkSize + 90);
        foreach (var (grid, preview, compactRows) in Ui.Library.CollectionGrids)
        {
            grid.ItemsLayout(new WrapLayout { ItemWidth = cellWidth, ItemHeight = Ui.Library.CollectionRowHeight(compactRows) }); grid.InvalidateMeasure();
            if (preview) Ui.Library.SetCollectionPreviewHeight(grid, compactRows);
        }
        foreach (var (root, card) in Ui.LibraryView.CollectionCards) Ui.Library.SetCollectionCardSize(root, card.Cover, card.Frame);
    }

    internal void RefreshLikedPlayback()
    {
        foreach (var tile in LikedTiles.Values.Concat(Ui.Library.LibraryTiles.Values)) tile.SetPlaying(tile.Track != null && LibraryTrackSelected(tile.Track), Ui.PlaybackState.IsPlaying.Value);
        Ui.Library.RefreshCollectionCardsPlayback();
        Ui.RefreshHomeMixPlayback();
        Ui.RefreshUserProfilePlayback();
        Ui.RefreshLikedRows();
    }

    // Content pages reflect the recording, independently of its queue origin.
    internal bool IsCurrentTrack(SoundCloudTrack? track) => track != null && Ui.PlaybackState.CurrentTrack?.Id == track.Id;

    private bool LibraryTrackSelected(SoundCloudTrack track) => IsCurrentTrack(track);

    internal async Task LoadLikedArtworkAsync(Image image, SoundCloudTrack track)
    {
        var url = track.ArtworkUrl ?? track.User?.AvatarUrl;
        var source = await Ui.Artwork.Loader.GetLibraryArtworkAsync(track);
        if (!Ui.Runtime.IsDisposed && LikedArtworkTracks.TryGetValue(image, out var binding) && binding == (track.Id, url))
            Ui.Artwork.Covers.SetCardArtwork(image, source, url, finished: true);
    }
}
