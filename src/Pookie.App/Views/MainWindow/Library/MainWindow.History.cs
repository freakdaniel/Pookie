using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly NavigationController<NavigationRoute, NavigationSnapshot> navigation;
    private IReadOnlyList<NavigationController<NavigationRoute, NavigationSnapshot>.Entry> navigationHistory => navigation.History;
    private int navigationIndex => navigation.Index;
    private long navigationGeneration => navigation.Generation;
    private readonly PageCoordinator pageCoordinator;
    private readonly PageScrollRestorer pageScroll = new();
    private readonly ObservableValue<bool> canGoBack = new(false), canGoForward = new(false);
    private Button backButton = null!, forwardButton = null!;
    private ScrollViewer overviewScroll = null!;

    private PageCoordinator CreatePageCoordinator() =>
        new(navigation, new PageDestinations(
            () => NavigateHomeAsync(), () => OpenFeedAsync(), () => chats.OpenAsync(), () => settingsSection.Value,
            ShowSettingsAsync, LikesAsync, ShowLibraryTracks, ShowLibrarySectionAsync, item => OpenLibraryItemAsync(item),
            (text, section) => { query.Value = text; return SearchAsync(section); },
            (track, section, origin) => trackDetails.OpenAsync(track, section, reload: true, originChart: origin),
            OpenUserProfileAsync), () => CanUseWorkspace, () => disposed, CaptureNavigation, ActivatePage,
            RestoreNavigationScroll, ReportPageFailure, FinishPageLoad, RestorePage, RefreshRestoredPageAsync,
            TimeProvider.System);

    private NavigationSnapshot CaptureNavigation() => new(new(tracks.ToArray(), nextHref), heading.Value, eyebrow.Value, status.Value,
        libraryState.Capture(likedFilter.Text, collectionFilter.Text), page.Value == Page.Chats ? 0 : shellScroll.VerticalOffset,
        searchResults, trackDetails.State, cachedProfile, feedReposts.Value);

    private ScrollViewer? NavigationScroll() => page.Value == Page.Chats || !shellPageScroll.IsReady ? null : shellScroll;

    private ScrollViewer? PageContentScroll() => page.Value switch
    {
        Page.Home => homeScroll,
        Page.Feed => feedList.FindVisualChild<ScrollViewer>() as ScrollViewer,
        Page.Library => overviewScroll,
        Page.Search => searchList.FindVisualChild<ScrollViewer>() as ScrollViewer,
        Page.Track => trackDetails.Scroll,
        Page.UserProfile => UserProfileScroll,
        Page.Chats => null,
        Page.Settings => settingsScroll,
        Page.LibraryTracks => (ScrollViewer?)LikedTrackView.FindVisualChild<ScrollViewer>(),
        var collection when NavigationRoute.IsCollectionPage(collection) => CollectionScroll,
        _ => (ScrollViewer?)list.FindVisualChild<ScrollViewer>()
    };

    private void PrepareNavigation()
    {
        libraryState.Retry.Value = false;
        ResetPageScrolling(); ResetHomeLoading(); searchLoading.Value = false;
        feedLoading = false; feedSkeleton.SetActive(false); ResetUserLoading();
        SetLikesLoading(false); collectionLoadingView.SetLoading(false); homeLoadingView.SetLoading(false);
        profileOpen.Value = false;
        CloseTopSearch(clear: false);
    }

    private void ActivatePage(Page target, bool fromHistory)
    {
        PrepareNavigation();
        if (!fromHistory && page.Value != target) list.SelectedIndex = -1;
        page.Value = target;
        RefreshNavVisuals();
        RefreshHistoryButtons();
    }

    private void ReportPageFailure(Page target, Exception error)
    {
        if (NavigationRoute.IsCollectionPage(target))
        {
            libraryState.Status.Value = FriendlyError(error);
            libraryState.Retry.Value = target != Page.LibraryCollection && error is not OperationCanceledException;
        }
        if (target == Page.Search) searchStatus.Value = "";
    }

    private void FinishPageLoad(Page target)
    {
        SetLikesLoading(false);
        // Paint a ready waveform mix directly. Fading a full interactive
        // viewport forces an extra OpenGL surface on its first scroll.
        var directMixReveal = OperatingSystem.IsLinux() && target == Page.LibraryCollection &&
            libraryState.CollectionMode.Value == TrackViewMode.Waveform && IsSystemCollection(libraryState.Displayed);
        collectionLoadingView.SetLoading(false, animateReveal: !directMixReveal);
        homeLoadingView.SetLoading(false);
        if (target == Page.Search) searchLoading.Value = false;
    }

    private void RestorePage(NavigationRoute route, NavigationSnapshot state)
    {
        feedLoading = false;
        feedReposts.Value = state.FeedReposts; feedError = "";
        if (route.Page == Page.Feed) RenderFeed();
        cachedProfile = state.UserProfile;
        if (userProfileState is { } profile) userProfileState = profile with { Loading = [] };
        if (route.Page == Page.UserProfile) { userSection.Value = route.UserSection; failedUserCursor = null; RenderUserProfile(); }
        trackDetails.Restore(state.Detail, route);
        heading.Value = UiText.Refresh(state.Heading); eyebrow.Value = UiText.Refresh(state.Eyebrow); status.Value = UiText.Refresh(state.Status);
        libraryState.Restore(state.Library);
        query.Value = route.Search ?? "";
        searchSection.Value = route.Section;
        searchResults = state.SearchResults;
        searchHeading.Value = UiText.Format("search.results.query", route.Search);
        RefreshSearchViews();
        likedFilter.Text = state.Library.LikesFilter; likedFilterDebounce.Flush();
        libraryState.LikesError.Value = "";
        ReplaceTracks((route.Page is Page.Library or Page.LibraryTracks) && libraryState.Likes != null ? libraryState.Likes : state.Tracks);
        if (route.Page == Page.Home) RefreshCachedHome();
        else if (route.Page == Page.Library) { RefreshLibraryCards(); RefreshOverviewSections(); }
        else if (route.Page == Page.Chats) Run(chats.Data.RefreshAsync);
        else if (route.Page == Page.Settings) { settingsSection.Value = route.SettingsSection; RefreshSettingsControls(); RefreshSettingsData(); }
        else if (NavigationRoute.IsCollectionPage(route.Page))
        {
            libraryState.ApplyLatest(route);
            RenderLibrarySection(); collectionFilter.Text = state.Library.CollectionFilter; collectionFilterDebounce.Flush();
            libraryState.RestoreStatus(state.Library);
        }
    }

    private async Task RefreshRestoredPageAsync(NavigationRoute route, NavigationSnapshot state)
    {
        Window.InvalidateVisual();
        await RefreshVisibleDataAsync();
        if (route.Page == Page.Library)
            await Task.WhenAll(library.StaleSources.Select(RefreshLibrarySourceInPlaceAsync));
        else if (route.Page == Page.LibraryCollection && route.Item is { Playlist: not null } playlist &&
            !libraryState.Details.ContainsKey(playlist.Key) && api.Session is { } session && !demo)
            await playlistEdits.ReloadAsync(playlist, session);
        else if (route.Page is Page.LibraryFollowing or Page.LibraryPlaylists or Page.LibraryAlbums)
            await RefreshLibrarySourceInPlaceAsync(state.Library.Source);
    }

    private Task RefreshVisibleDataAsync()
    {
        if (disposed || !Window.IsActive || api.Session == null || browser?.Embedded?.IsBlocked == true)
            return Task.CompletedTask;
        if (page.Value == Page.UserProfile) return RefreshVisibleProfileAsync();
        if (page.Value == Page.Feed && !feedLoading && feedState is { Loaded: true } feed &&
            pageCoordinator.TryRefreshFeed(feed.Checked))
            return LoadFeedAsync();
        return Task.CompletedTask;
    }

    private void RestoreNavigationScroll(double offset) =>
        pageScroll.Restore(offset, shellScroll, shellPageScroll, Window, RefreshSearchScrollLayout);

    private void ResetNavigationHistory()
    {
        navigation.Reset();
        trackDetails.State = null; userProfileState = null; feedState = null; feedLoading = false;
        ResetPageScrolling(); ResetHomeLoading(); searchLoading.Value = false; searchResults = null; RefreshSearchViews();
        page.Value = Page.Home;
        query.Value = ""; likedFilter.Text = "";
        ReplaceTracks(new([], null));
        eyebrow.Value = UiText.Get("home.eyebrow"); heading.Value = UiText.Get("header.home");
        RestoreNavigationScroll(0);
        RefreshNavVisuals(); RefreshHistoryButtons();
    }

    private void RefreshHistoryButtons()
    {
        canGoBack.Value = navigation.CanGoBack;
        canGoForward.Value = navigation.CanGoForward;
    }

    private FrameworkElement NavigationPill()
    {
        Button Arrow(string icon, ObservableValue<bool> enabled, int offset)
        {
            const double radius = ShellHeader.HistoryButtonSize / 2;
            var corners = offset < 0 ? new CornerRadius(radius, 6, 6, radius) : new CornerRadius(6, radius, radius, 6);
            return new HeaderButton(corners, dimDisabledContent: true).Width(ShellHeader.HistoryButtonSize).Height(ShellHeader.HistoryButtonSize)
                .Content(Icons.View(icon, 20, TrackButtons.OnSurface).Center()).BindIsEnabled(enabled)
                .OnClick(() => Run(() => pageCoordinator.MoveAsync(offset)));
        }
        backButton = Arrow("arrow-left", canGoBack, -1); forwardButton = Arrow("arrow-right", canGoForward, 1);
        ShortcutHint(backButton, ShortcutAction.Back); ShortcutHint(forwardButton, ShortcutAction.Forward);
        return new StackPanel().Horizontal().Spacing(2).Children(backButton, forwardButton).CenterVertical();
    }
}
