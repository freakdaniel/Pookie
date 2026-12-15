using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly Dictionary<ScrollViewer, SmoothScroll> smoothScrolls = [];
    private bool presentNewPage;

    private bool PresentScrollingPage()
    {
        if (!workspace.IsVisible || expandedHost.IsVisible || TrackDialogVisible) return false;
        // The first paint after navigation already replaces the viewport.
        // Realize its resources on the same target used by wheel frames.
        if (!presentNewPage) return TrackScrollInMotion();
        presentNewPage = false;
        return true;
    }

    private readonly ObservableValue<bool> paginationLoading = new(false);
    private string? failedPageCursor;
    private readonly HashSet<string> loadedPageCursors = [];
    private int emptyPageStreak;

    private LibraryLoadingView homeLoadingView = null!;
    private FrameworkElement CreateHomeLoadingView()
    {
        homeLoadingView = CreateLibraryLoadingView(list);
        homeLoadingView.Skeleton.CompactList = true;
        homeLoadingView.Skeleton.SetGeometry(likedArtworkSize, libraryColumns, true);
        return homeLoadingView.Root;
    }
    private readonly Dictionary<ScrollableItemsBase, PaginationItems> pageItems = [];
    private readonly List<(LibrarySkeleton Skeleton, PaginationItems Source)> pageSkeletons = [];

    private void SetPageItems<T>(ScrollableItemsBase control, IEnumerable<T> items, LoadingRowStyle style,
        Func<object, object, bool>? equal = null)
    {
        if (!pageItems.TryGetValue(control, out var source))
        {
            source = new PaginationItems(style, PageItemKey, equal); pageItems[control] = source;
            LibrarySkeleton CreateSkeleton()
            {
                var skeleton = new LibrarySkeleton();
                skeleton.ConfigureLoadingRow(likedArtworkSize, libraryColumns, source.Style);
                pageSkeletons.Add((skeleton, source));
                return skeleton;
            }
            if (control is ItemsControl grid)
            { grid.ItemTemplate = new PaginationTemplate(grid.ItemTemplate, CreateSkeleton); grid.ItemsSource = source.View; }
            else if (control is ListBox listBox)
            { listBox.ItemTemplate = new PaginationTemplate(listBox.ItemTemplate, CreateSkeleton); listBox.ItemsSource = source.View; }
        }
        source.Style = style;
        source.SetData(items.Cast<object>());
    }

    private static object PageItemKey(object item) => item switch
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

    private void RefreshPaginationSkeletons(bool loading)
    {
        foreach (var existing in pageItems.Values) existing.SetLoading(0);
        // A filtered library scans metadata pages. Its search-field spinner
        // reports progress without appending unrelated track placeholders.
        if (!loading || FilteringLikes) return;
        var control = page.Value switch
        {
            Page.Search => searchList,
            Page.Feed => feedList,
            Page.LibraryTracks => LikedTrackView,
            var collection when IsCollectionPage(collection) => playlistCollectionVisible.Value ? CollectionTrackView : collectionGrid,
            _ => (ScrollableItemsBase)list
        };
        if (pageItems.TryGetValue(control, out var source))
            source.SetLoading(source.Style switch
            { LoadingRowStyle.Card => libraryColumns, LoadingRowStyle.CardRow => 1, _ => 3 });
    }

    private void ObservePageScrolling()
    {
        if (disposed) return;
        ClearUnboundExpandedQueueRows();
        if (expandedQueueAnchor == null) expandedQueuePositions.Clear();
        RefreshHomeMixMotion();
        // The expanded player owns input throughout its reveal. Resume page
        // maintenance when the underlying viewport is interactive again.
        if (!workspace.IsVisible || expandedAnimation.IsRunning) { trackTimelineVisible = false; return; }
        shellPageScroll.Refresh();
        RefreshTrackTimelineViewport();
        contentBottomFade.IsVisible = page.Value != Page.Chats;
        if (playlistCollectionVisible.Value && collectionDescriptionExpanded) RefreshCollectionDescriptionGeometry();
        RefreshSearchScrollLayout();
        foreach (var (skeleton, source) in pageSkeletons)
            skeleton.ConfigureLoadingRow(likedArtworkSize, libraryColumns, source.Style);
        if (page.Value is Page.Home or Page.Library or Page.Search)
        {
            DisablePreviewGridScrolling(libraryGrid);
            foreach (var (grid, preview, _) in collectionGrids)
                if (preview) DisablePreviewGridScrolling(grid);
        }
        foreach (var viewer in new[] { NavigationScroll(), queueList.FindVisualChild<ScrollViewer>() as ScrollViewer })
            if (viewer != null && !smoothScrolls.ContainsKey(viewer))
            {
                Func<bool>? responsiveWheel = OperatingSystem.IsLinux() && ReferenceEquals(viewer, shellScroll)
                    ? () => page.Value is Page.Home or Page.Library or Page.UserProfile ||
                        page.Value == Page.LibraryCollection && playlistCollectionVisible.Value
                    : null;
                smoothScrolls[viewer] = new SmoothScroll(viewer, responsiveWheel);
                viewer.ScrollChanged += CheckPageEnd;
                viewer.MouseWheel += OnPageWheel;
            }
        foreach (var motion in smoothScrolls.Values) motion.Enabled = preferences.SmoothScrolling;
        // Positions belong to this edit's first layout, never to rows realized
        // later by scrolling or pagination.
        likedEditPositions.Clear();
        CheckPageEnd(); CheckTrackSectionEnd(); CheckUserProfileEnd();
    }

    private void RefreshSearchScrollLayout()
    {
        if (page.Value != Page.Search || !searchLayoutPending) return;
        searchLayoutPending = false;
        if (renderedSearchColumns != libraryColumns) RefreshSearchViews();
        UpdateSearchHeroGeometry(searchList.ActualWidth);
        // Apply the new row geometry after the current arrange has finished.
        // Invalidating during SizeChanged can be swallowed by that arrange pass.
        foreach (var view in searchViews.Values) view.Hero?.Root.InvalidateMeasure();
        searchList.InvalidateMeasure();
    }

    private static void DisablePreviewGridScrolling(ItemsControl grid)
    {
        grid.CornerRadius = 0;
        if (grid.FindVisualChild<ScrollViewer>() is ScrollViewer viewer)
        { viewer.CornerRadius = 0; viewer.VerticalScroll = ScrollMode.Disabled; }
    }

    private string? PageCursor() => page.Value switch
    {
        Page.Home => null,
        Page.Feed => feedLoading ? null : feedState?.Cursor,
        Page.Library => null,
        Page.Track => null,
        Page.UserProfile => null,
        Page.Chats => null,
        Page.Settings => null,
        Page.Search => searchResults?.NextHref,
        var collection when IsCollectionPage(collection) => activeCollection?.NextHref,
        _ => nextHref
    };

    private int PageItemCount() => page.Value == Page.Feed ? VisibleFeedEntries.Length : page.Value == Page.Search ? searchResults?.Items.Length ?? 0 :
        IsCollectionPage(page.Value) ? pageItems.GetValueOrDefault(playlistCollectionVisible.Value ? CollectionTrackView : collectionGrid)?.DataCount ?? 0 :
        page.Value == Page.LibraryTracks ? pageItems.GetValueOrDefault(LikedTrackView)?.DataCount ?? 0 : tracks.Count;

    private void OnPageWheel(MouseWheelEventArgs args)
    {
        if (args.Delta.Y < 0 && !paginationLoading.Value)
        {
            failedPageCursor = null; emptyPageStreak = 0;
            CheckPageEnd();
        }
    }

    private void CheckPageEnd()
    {
        if (page.Value == Page.LibraryTracks && likedFilterDebounce.Pending) return;
        if (disposed || !CanUseWorkspace || paginationLoading.Value || navigationHistory[navigationIndex].Pending ||
            pendingNavigationScroll != null || likesLoading || searchLoading.Value || collectionLoadingView.Loading) return;
        var viewer = NavigationScroll();
        var cursor = PageCursor();
        if (viewer == null || viewer.ViewportHeight <= 0 || cursor == null) return;
        var remaining = SmoothScroll.Maximum(viewer) - viewer.VerticalOffset;
        var threshold = Math.Max(160, viewer.ViewportHeight * .5);
        if (!FilteringLikes && remaining > threshold)
        {
            failedPageCursor = null; emptyPageStreak = 0;
            return;
        }
        // No matches on a page does not mean older likes cannot match. Follow
        // every distinct library cursor while filtering, even with a full viewport.
        if (cursor == failedPageCursor || loadedPageCursors.Contains(cursor) || !FilteringLikes && emptyPageStreak >= 3) return;
        Run(LoadNextVisiblePageAsync);
    }

    private async Task LoadNextVisiblePageAsync()
    {
        if (paginationLoading.Value || PageCursor() is not { } cursor) return;
        var generation = navigationGeneration;
        var count = PageItemCount();
        paginationLoading.Value = true;
        RefreshPaginationSkeletons(true);
        try
        {
            if (page.Value == Page.Feed) await LoadFeedAsync(append: true);
            else if (page.Value == Page.Search) await LoadMoreSearchAsync();
            else if (IsCollectionPage(page.Value)) await LoadMoreLibraryAsync();
            else await MoreAsync();
            if (disposed || generation != navigationGeneration) return;
            loadedPageCursors.Add(cursor);
            emptyPageStreak = PageItemCount() > count ? 0 : emptyPageStreak + 1;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            if (disposed || generation != navigationGeneration) return;
            failedPageCursor = cursor;
            if (error is Pookie.SoundCloud.SoundCloudException { StatusCode: 401 }) throw;
        }
        finally
        {
            if (!disposed && generation == navigationGeneration)
            {
                RefreshPaginationSkeletons(false); paginationLoading.Value = false;
                // Even a page with no tracks/matches must schedule the next scan.
                if (FilteringLikes) Window.InvalidateVisual();
            }
        }
    }

    private void ResetPageScrolling()
    {
        startupHeader.InvalidateBackdrop();
        trackDetailSectionSkeleton?.SetActive(false);
        likedEditPositions.Clear();
        foreach (var motion in likedItemMotions.Keys) motion.ResetMotion();
        searchScrollAnchor = null;
        foreach (var motion in smoothScrolls.Values) motion.Stop();
        foreach (var source in pageItems.Values) source.SetLoading(0);
        paginationLoading.Value = false;
        failedPageCursor = null; loadedPageCursors.Clear(); emptyPageStreak = 0;
    }

    private void DisposePageScrolling()
    {
        shellScroll.ScrollChanged -= ObserveLibraryPointerMotion;
        libraryHoverTimer?.Dispose();
        foreach (var motion in likedItemMotions.Keys) motion.ResetMotion();
        Window.FrameRendered -= ObservePageScrolling;
        foreach (var (viewer, motion) in smoothScrolls)
        { viewer.ScrollChanged -= CheckPageEnd; viewer.MouseWheel -= OnPageWheel; motion.Dispose(); }
        smoothScrolls.Clear();
        foreach (var (skeleton, _) in pageSkeletons) skeleton.SetActive(false);
        foreach (var (cover, _) in artworkLoading) StopCardArtwork(cover);
    }
}
