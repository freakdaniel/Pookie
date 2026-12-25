using Aprillz.MewUI.Controls;
using Aprillz.MewUI;

namespace Pookie.App;

internal sealed partial class PageNavigation
{

    internal FrameworkElement CreateHomeLoadingView()
    {
        Ui.Navigation.HomeLoadingView = Ui.Library.CreateLibraryLoadingView(Ui.RowState.TrackList);
        Ui.Navigation.HomeLoadingView.Skeleton.CompactList = true;
        Ui.Navigation.HomeLoadingView.Skeleton.SetGeometry(Ui.LikesState.LikedArtworkSize, Ui.LikesState.LibraryColumns, true);
        return Ui.Navigation.HomeLoadingView.Root;
    }

    internal void RefreshPaginationSkeletons(bool loading)
    {
        foreach (var existing in Ui.Lists.PageItems.Values) existing.SetLoading(0);
        // A filtered library scans metadata pages. Its search-field spinner
        // reports progress without appending unrelated track placeholders.
        if (Ui.Navigation.CurrentPage.Value == Page.Studio && Studio.Filtering)
        {
            Studio.Search.SetLoading(loading);
            return;
        }
        if (!loading || Ui.Likes.FilteringLikes) return;
        var control = Ui.Navigation.CurrentPage.Value switch
        {
            Page.Search => Ui.Search.SearchList,
            Page.Feed => Ui.Feed.FeedList,
            Page.Studio => Studio.List,
            Page.LibraryTracks => Ui.Likes.LikedTrackView,
            var collection when NavigationRoute.IsCollectionPage(collection) => Ui.LibraryView.State.PlaylistVisible.Value ? Ui.Collection.CollectionTrackView : Ui.Library.CollectionGrid,
            _ => (ScrollableItemsBase)Ui.RowState.TrackList
        };
        if (Ui.Lists.PageItems.TryGetValue(control, out var source))
            source.SetLoading(source.Style switch
            { LoadingRowStyle.Card => Ui.LikesState.LibraryColumns, LoadingRowStyle.CardRow => 1, _ => 3 });
    }

    internal void ObservePageScrolling()
    {
        if (Ui.Runtime.IsDisposed) return;
        Ui.PlayerControls.Expanded.Queue.AfterLayout();
        Ui.Home.RefreshHomeMixMotion();
        if (Ui.Navigation.CurrentPage.Value == Page.Track) Ui.Canvas.ObserveTrackCanvasViewport();
        // The expanded player owns input throughout its reveal. Resume page
        // maintenance when the underlying viewport is interactive again.
        if (!Ui.Identity.Workspace.IsVisible || Ui.PlayerControls.Expanded.Animation.IsRunning) { Ui.GetTrackDetails().TimelineVisible = false; return; }
        Ui.ShellControls.ShellPageScroll.Refresh();
        Ui.GetTrackDetails().RefreshTrackTimelineViewport();
        Ui.ShellControls.ContentBottomFade.IsVisible = Ui.Navigation.CurrentPage.Value != Page.Chats;
        if (Ui.LibraryView.State.PlaylistVisible.Value && Ui.LibraryView.State.DescriptionExpanded) Ui.Collection.RefreshCollectionDescriptionGeometry();
        RefreshSearchScrollLayout();
        foreach (var (skeleton, source) in Ui.Lists.PageSkeletons)
            skeleton.ConfigureLoadingRow(Ui.LikesState.LikedArtworkSize, Ui.LikesState.LibraryColumns, source.Style);
        if (Ui.Navigation.CurrentPage.Value is Page.Home or Page.Library or Page.Search)
        {
            DisablePreviewGridScrolling(Ui.Library.LibraryGrid);
            foreach (var (grid, preview, _) in Ui.Library.CollectionGrids)
                if (preview) DisablePreviewGridScrolling(grid);
        }
        foreach (var viewer in new[] { NavigationScroll(), Ui.Queue.QueueList.FindVisualChild<ScrollViewer>() as ScrollViewer })
            if (viewer != null && !Ui.Navigation.SmoothScrolls.ContainsKey(viewer))
            {
                Func<bool>? responsiveWheel = OperatingSystem.IsLinux() && ReferenceEquals(viewer, Ui.ShellControls.ShellScroll)
                    ? () => Ui.Navigation.CurrentPage.Value is Page.Home or Page.Library or Page.UserProfile ||
                        Ui.Navigation.CurrentPage.Value == Page.LibraryCollection && Ui.LibraryView.State.PlaylistVisible.Value
                    : null;
                Ui.Navigation.SmoothScrolls[viewer] = new SmoothScroll(viewer, responsiveWheel);
                viewer.ScrollChanged += CheckPageEnd;
                viewer.MouseWheel += OnPageWheel;
            }
        foreach (var motion in Ui.Navigation.SmoothScrolls.Values) motion.Enabled = Ui.Options.Preferences.SmoothScrolling;
        // Positions belong to this edit's first layout, never to rows realized
        // later by scrolling or pagination.
        Ui.Likes.LikedEditPositions.Clear();
        CheckPageEnd(); Ui.GetTrackDetails().CheckTrackSectionEnd(); Ui.Profiles.CheckUserProfileEnd();
    }

    private void RefreshSearchScrollLayout()
    {
        if (Ui.Navigation.CurrentPage.Value != Page.Search || !Ui.SearchState.SearchLayoutPending) return;
        Ui.SearchState.SearchLayoutPending = false;
        if (Ui.Search.RenderedSearchColumns != Ui.LikesState.LibraryColumns) Ui.Search.RefreshSearchViews();
        Ui.Search.UpdateSearchHeroGeometry(Ui.Search.SearchList.ActualWidth);
        // Apply the new row geometry after the current arrange has finished.
        // Invalidating during SizeChanged can be swallowed by that arrange pass.
        foreach (var view in Ui.Search.SearchViews.Values) view.Hero?.Root.InvalidateMeasure();
        Ui.Search.SearchList.InvalidateMeasure();
    }

    private static void DisablePreviewGridScrolling(ItemsControl grid)
    {
        grid.CornerRadius = 0;
        if (grid.FindVisualChild<ScrollViewer>() is ScrollViewer viewer)
        { viewer.CornerRadius = 0; viewer.VerticalScroll = ScrollMode.Disabled; }
    }

    internal string? PageCursor() => Ui.Navigation.CurrentPage.Value switch
    {
        Page.Home => null,
        Page.Feed => Ui.Feed.FeedLoading ? null : Ui.Feed.State?.Cursor,
        Page.Library => null,
        Page.Track => null,
        Page.UserProfile => null,
        Page.Chats => null,
        Page.Settings => null,
        Page.Studio => !Studio.Refreshing && Studio.DraftScroll == null ? Studio.State?.Tracks.NextHref : null,
        Page.Search => Ui.SearchState.Results?.NextHref,
        var collection when NavigationRoute.IsCollectionPage(collection) => Ui.LibraryView.State.Collection?.NextHref,
        _ => Ui.LikesState.NextHref
    };

    private int PageItemCount() => Ui.Navigation.CurrentPage.Value switch
    {
        Page.Studio => Studio.State?.Tracks.Items.Length ?? 0,
        Page.Feed => Ui.Feed.VisibleFeedEntries.Length,
        Page.Search => Ui.SearchState.Results?.Items.Length ?? 0,
        Page.LibraryTracks => Ui.Lists.PageItems.GetValueOrDefault(Ui.Likes.LikedTrackView)?.DataCount ?? 0,
        var collection when NavigationRoute.IsCollectionPage(collection) => Ui.Lists.PageItems.GetValueOrDefault(
            Ui.LibraryView.State.PlaylistVisible.Value ? Ui.Collection.CollectionTrackView : Ui.Library.CollectionGrid)?.DataCount ?? 0,
        _ => Ui.LikesState.Tracks.Count
    };

    private void OnPageWheel(MouseWheelEventArgs args)
    {
        if (args.Delta.Y < 0 && !Ui.Navigation.PaginationLoading.Value)
        {
            Ui.Navigation.Pagination.Resume();
            CheckPageEnd();
        }
    }

    internal void CheckPageEnd()
    {
        if (Ui.Navigation.CurrentPage.Value == Page.LibraryTracks && Ui.Likes.LikedFilterDebounce.Pending) return;
        if (Ui.Runtime.IsDisposed || !Ui.Identity.CanUseWorkspace || Ui.Navigation.PaginationLoading.Value || Ui.Navigation.History.Current.Pending ||
            PageScroll.PendingOffset != null || Ui.LibraryView.State.LikesLoading || Ui.Search.SearchLoading.Value || Ui.Library.CollectionLoadingView.Loading) return;
        var viewer = NavigationScroll();
        var cursor = PageCursor();
        if (viewer == null || viewer.ViewportHeight <= 0 || cursor == null) return;
        var remaining = SmoothScroll.Maximum(viewer) - viewer.VerticalOffset;
        var threshold = Math.Max(160, viewer.ViewportHeight * .5);
        if (!Ui.Likes.FilteringLikes && remaining > threshold)
        {
            Ui.Navigation.Pagination.Resume();
            return;
        }
        // No matches on a page does not mean older likes cannot match. Follow
        // every distinct library cursor while filtering, even with a full viewport.
        var filteringStudio = Ui.Navigation.CurrentPage.Value == Page.Studio && Studio.Filtering;
        if (!Ui.Navigation.Pagination.CanLoad(cursor, Ui.Likes.FilteringLikes || filteringStudio)) return;
        Ui.Runtime.Run(LoadNextVisiblePageAsync);
    }

    internal async Task LoadNextVisiblePageAsync()
    {
        if (Ui.Navigation.PaginationLoading.Value || PageCursor() is not { } cursor) return;
        var generation = Ui.Navigation.NavigationGeneration;
        var count = PageItemCount();
        Ui.Navigation.PaginationLoading.Value = true;
        RefreshPaginationSkeletons(true);
        try
        {
            if (Ui.Navigation.CurrentPage.Value == Page.Feed) await Ui.Feed.LoadFeedAsync(append: true);
            else if (Ui.Navigation.CurrentPage.Value == Page.Studio) await Studio.LoadMoreAsync(cursor);
            else if (Ui.Navigation.CurrentPage.Value == Page.Search) await Ui.Search.LoadMoreSearchAsync();
            else if (NavigationRoute.IsCollectionPage(Ui.Navigation.CurrentPage.Value)) await Ui.Library.LoadMoreLibraryAsync();
            else await Ui.Likes.MoreAsync();
            if (Ui.Runtime.IsDisposed || generation != Ui.Navigation.NavigationGeneration) return;
            Ui.Navigation.Pagination.RecordSuccess(cursor, PageItemCount() > count);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            if (Ui.Runtime.IsDisposed || generation != Ui.Navigation.NavigationGeneration) return;
            Ui.Navigation.Pagination.RecordFailure(cursor);
            if (Ui.Navigation.CurrentPage.Value == Page.Studio) Studio.ShowError(error);
            if (error is Pookie.SoundCloud.SoundCloudException { StatusCode: 401 }) throw;
        }
        finally
        {
            if (!Ui.Runtime.IsDisposed && generation == Ui.Navigation.NavigationGeneration)
            {
                RefreshPaginationSkeletons(false); Ui.Navigation.PaginationLoading.Value = false;
                // Even a page with no tracks/matches must schedule the next scan.
                if (Ui.Likes.FilteringLikes || Ui.Navigation.CurrentPage.Value == Page.Studio && Studio.Filtering) Ui.Runtime.Window.InvalidateVisual();
            }
        }
    }

    internal void ResetPageScrolling()
    {
        Ui.ShellControls.StartupHeader.InvalidateBackdrop();
        Ui.GetTrackDetails().SectionSkeleton?.SetActive(false);
        Ui.Likes.LikedEditPositions.Clear();
        foreach (var motion in Ui.Likes.LikedItemMotions.Keys) motion.ResetMotion();
        Ui.Search.SearchScrollAnchor = null;
        foreach (var motion in Ui.Navigation.SmoothScrolls.Values) motion.Stop();
        foreach (var source in Ui.Lists.PageItems.Values) source.SetLoading(0);
        Ui.Navigation.PaginationLoading.Value = false;
        Ui.Navigation.Pagination.Clear();
    }

    internal void DisposePageScrolling()
    {
        Studio.Leave();
        Studio.QuotaPopup.Dispose();
        Ui.ShellControls.ShellScroll.ScrollChanged -= Ui.Collection.ObserveLibraryPointerMotion;
        Ui.Collection.LibraryHoverTimer?.Dispose();
        foreach (var motion in Ui.Likes.LikedItemMotions.Keys) motion.ResetMotion();
        foreach (var (viewer, motion) in Ui.Navigation.SmoothScrolls)
        { viewer.ScrollChanged -= CheckPageEnd; viewer.MouseWheel -= OnPageWheel; motion.Dispose(); }
        Ui.Navigation.SmoothScrolls.Clear();
        foreach (var (skeleton, _) in Ui.Lists.PageSkeletons) skeleton.SetActive(false);
        foreach (var (cover, _) in Ui.Artwork.Covers.Layers) Ui.Artwork.Covers.StopCardArtwork(cover);
    }
}
