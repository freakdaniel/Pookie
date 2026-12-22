using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    // A collection's identity and a search's query belong to the route, not just its page type.
    private sealed record NavigationRoute(Page Page, string? Search = null, LibraryItem? Item = null, SearchSection Section = SearchSection.All, SoundCloudTrack? Track = null, TrackSection TrackSection = TrackSection.Overview, SettingsSection SettingsSection = SettingsSection.General, UserSection UserSection = UserSection.Overview)
    {
        internal ChartOrigin? OriginChart { get; init; }
        /// <summary>Tests whether another route refers to the same navigation destination.</summary>
        public bool Matches(NavigationRoute other) => Page == other.Page && Search == other.Search && Item?.Key == other.Item?.Key && Section == other.Section && Track?.Id == other.Track?.Id && OriginChart?.Chart.Item.Key == other.OriginChart?.Chart.Item.Key && OriginChart?.Filter == other.OriginChart?.Filter && TrackSection == other.TrackSection && SettingsSection == other.SettingsSection && UserSection == other.UserSection;
    }
    private sealed record NavigationSnapshot(TrackPage Tracks, string Heading, string Eyebrow, string Status,
        LibraryPage? Collection, string Source, string CollectionTitle, string CollectionStatus, bool CollectionRetry,
        string Filter, double Scroll, LibraryPage? SearchResults, TrackDetailState? Detail, string CollectionFilter, CachedProfile? UserProfile,
        bool FeedReposts);
    private sealed class NavigationEntry(NavigationRoute route)
    {
        /// <summary>Destination represented by this history entry.</summary>
        public NavigationRoute Route { get; } = route;
        /// <summary>Saved view state for restoring the destination.</summary>
        public NavigationSnapshot? Snapshot { get; set; }
        /// <summary>Indicates pending restoration work for this entry.</summary>
        public bool Pending { get; set; }
    }
    private readonly List<NavigationEntry> navigationHistory = [new(new(Page.Home))];
    private int navigationIndex;
    private long navigationGeneration;
    private double? pendingNavigationScroll;
    private readonly ObservableValue<bool> canGoBack = new(false), canGoForward = new(false);
    private Button backButton = null!, forwardButton = null!;
    private ScrollViewer overviewScroll = null!;

    private NavigationSnapshot CaptureNavigation() => new(new(tracks.ToArray(), nextHref), heading.Value, eyebrow.Value, status.Value,
        activeCollection, activeLibrarySource, librarySectionTitle.Value, librarySectionStatus.Value, librarySectionRetry.Value,
        likedFilter.Text, page.Value == Page.Chats ? 0 : shellScroll.VerticalOffset, searchResults, trackDetailState, collectionFilter.Text, cachedProfile, feedReposts.Value);

    private ScrollViewer? NavigationScroll() => page.Value == Page.Chats || !shellPageScroll.IsReady ? null : shellScroll;

    private ScrollViewer? PageContentScroll() => page.Value switch
    {
        Page.Home => homeScroll,
        Page.Feed => feedList.FindVisualChild<ScrollViewer>() as ScrollViewer,
        Page.Library => overviewScroll,
        Page.Search => searchList.FindVisualChild<ScrollViewer>() as ScrollViewer,
        Page.Track => trackDetailScroll,
        Page.UserProfile => UserProfileScroll,
        Page.Chats => null,
        Page.Settings => settingsScroll,
        Page.LibraryTracks => (ScrollViewer?)LikedTrackView.FindVisualChild<ScrollViewer>(),
        var collection when IsCollectionPage(collection) => CollectionScroll,
        _ => (ScrollViewer?)list.FindVisualChild<ScrollViewer>()
    };

    private long BeginNavigation(NavigationRoute route, bool pending = false)
    {
        var previous = navigationHistory[navigationIndex];
        previous.Snapshot = CaptureNavigation();
        if (!previous.Route.Matches(route))
        {
            navigationHistory.RemoveRange(navigationIndex + 1, navigationHistory.Count - navigationIndex - 1);
            navigationHistory.Add(new(route));
            navigationIndex++;
            // Keep memory bounded, including searches with many result pages.
            if (navigationHistory.Count > 100) { navigationHistory.RemoveAt(0); navigationIndex--; }
        }
        navigationHistory[navigationIndex].Pending = pending;
        librarySectionRetry.Value = false;
        RenewLoadToken();
        ResetPageScrolling(); ResetHomeLoading(); searchLoading.Value = false;
        feedLoading = false; feedSkeleton.SetActive(false); ResetUserLoading();
        SetLikesLoading(false); collectionLoadingView.SetLoading(false); homeLoadingView.SetLoading(false);
        var generation = ++navigationGeneration;
        profileOpen.Value = false;
        CloseTopSearch(clear: false);
        if (page.Value != route.Page) list.SelectedIndex = -1;
        page.Value = route.Page;
        RefreshNavVisuals(); RefreshHistoryButtons();
        return generation;
    }

    private async Task NavigateRouteAsync(NavigationRoute route, Func<long, Task> action)
    {
        if (!CanUseWorkspace) return;
        var generation = BeginNavigation(route, pending: true);
        try
        {
            // Route actions install the new content or its loading view before their first await.
            var load = action(generation);
            if (generation == navigationGeneration && !disposed) RestoreNavigationScroll(0);
            await load;
        }
        // Late replies/errors from a page we already left cannot replace the new page.
        catch (Exception) when (generation != navigationGeneration || disposed) { return; }
        catch (Exception error)
        {
            if (IsCollectionPage(route.Page))
            {
                librarySectionStatus.Value = FriendlyError(error);
                librarySectionRetry.Value = route.Page != Page.LibraryCollection && error is not OperationCanceledException;
            }
            if (route.Page == Page.Search) searchStatus.Value = "";
            throw;
        }
        finally
        {
            if (generation == navigationGeneration && !disposed)
            {
                navigationHistory[navigationIndex].Pending = false;
                SetLikesLoading(false);
                // Paint a ready waveform mix directly. Fading a full interactive
                // viewport forces an extra OpenGL surface on its first scroll.
                var directMixReveal = OperatingSystem.IsLinux() && route.Page == Page.LibraryCollection &&
                    collectionMode.Value == TrackViewMode.Waveform && IsSystemCollection(displayedCollection);
                collectionLoadingView.SetLoading(false, animateReveal: !directMixReveal);
                homeLoadingView.SetLoading(false);
                if (route.Page == Page.Search) searchLoading.Value = false;
            }
        }
    }

    private async Task MoveNavigationAsync(int offset)
    {
        if (!CanUseWorkspace) return;
        var index = navigationIndex + offset;
        if (index < 0 || index >= navigationHistory.Count) return;
        navigationHistory[navigationIndex].Snapshot = CaptureNavigation();
        RenewLoadToken();
        librarySectionRetry.Value = false;
        ResetPageScrolling(); ResetHomeLoading(); searchLoading.Value = false;
        feedLoading = false; feedSkeleton.SetActive(false); ResetUserLoading();
        SetLikesLoading(false); collectionLoadingView.SetLoading(false); homeLoadingView.SetLoading(false);
        ++navigationGeneration;
        navigationIndex = index;
        var entry = navigationHistory[index];
        profileOpen.Value = false;
        CloseTopSearch(clear: false);
        page.Value = entry.Route.Page;
        RefreshNavVisuals(); RefreshHistoryButtons();
        if (entry.Pending || entry.Snapshot == null)
        {
            // A page left before its response arrived needs a fresh load, using the same history entry.
            if (entry.Route.Track is { } track) await OpenTrackPageAsync(track, entry.Route.TrackSection, reload: true, originChart: entry.Route.OriginChart);
            else if (entry.Route.Page == Page.UserProfile && entry.Route.Item?.User is { } profileUser) await OpenUserProfileAsync(profileUser, entry.Route.UserSection);
            else if (entry.Route.Item is { } item) await OpenLibraryItemAsync(item);
            else if (entry.Route.Search is { } search) { query.Value = search; await SearchAsync(entry.Route.Section); }
            else if (IsCollectionPage(entry.Route.Page)) await ShowLibrarySectionAsync(entry.Route.Page);
            else if (entry.Route.Page == Page.Settings) await ShowSettingsAsync(entry.Route.SettingsSection);
            else if (entry.Route.Page == Page.LibraryTracks) await LikesAsync(true);
            else await NavigateAsync(entry.Route.Page);
            return;
        }
        var state = entry.Snapshot;
        feedLoading = false;
        feedReposts.Value = state.FeedReposts; feedError = "";
        if (entry.Route.Page == Page.Feed) RenderFeed();
        cachedProfile = state.UserProfile;
        if (userProfileState is { } profile) userProfileState = profile with { Loading = [] };
        if (entry.Route.Page == Page.UserProfile) { userSection.Value = entry.Route.UserSection; failedUserCursor = null; RenderUserProfile(); }
        trackDetailState = state.Detail is { } detail ? detail with { CommentsLoading = false, RelatedLoading = false, SidebarLoading = false, MetadataLoading = false, SectionLoading = false } : null;
        if (entry.Route.Page == Page.Track) { trackDetailSection.Value = entry.Route.TrackSection; failedTrackSectionCursor = null; RenderTrackDetail(); }
        heading.Value = UiText.Refresh(state.Heading); eyebrow.Value = UiText.Refresh(state.Eyebrow); status.Value = UiText.Refresh(state.Status);
        activeCollection = state.Collection; activeLibrarySource = state.Source;
        librarySectionTitle.Value = UiText.Refresh(state.CollectionTitle); librarySectionStatus.Value = UiText.Refresh(state.CollectionStatus);
        query.Value = entry.Route.Search ?? "";
        searchSection.Value = entry.Route.Section;
        searchResults = state.SearchResults;
        searchHeading.Value = UiText.Format("search.results.query", entry.Route.Search);
        RefreshSearchViews();
        likedFilter.Text = state.Filter; likedFilterDebounce.Flush();
        likedActionError.Value = "";
        ReplaceTracks((entry.Route.Page is Page.Library or Page.LibraryTracks) && libraryLikes != null ? libraryLikes : state.Tracks);
        if (entry.Route.Page == Page.Home) RefreshCachedHome();
        else if (entry.Route.Page == Page.Library) { RefreshLibraryCards(); RefreshOverviewSections(); }
        else if (entry.Route.Page == Page.Chats) Run(RefreshChatsAsync);
        else if (entry.Route.Page == Page.Settings) { settingsSection.Value = entry.Route.SettingsSection; RefreshSettingsControls(); RefreshSettingsData(); }
        else if (IsCollectionPage(entry.Route.Page))
        {
            if (entry.Route.Page == Page.LibraryCollection && entry.Route.Item is { } item &&
                collectionDetails.TryGetValue(item.Key, out var latest) && latest.Tracks.NextHref == null)
                activeCollection = new(latest.Tracks.Tracks.Select(LibraryItem.FromTrack).ToArray(), null);
            RenderLibrarySection(); collectionFilter.Text = state.CollectionFilter; collectionFilterDebounce.Flush();
            librarySectionStatus.Value = UiText.Refresh(state.CollectionStatus);
            librarySectionRetry.Value = state.CollectionRetry;
        }
        RestoreNavigationScroll(state.Scroll);
        Window.InvalidateVisual();
        await RefreshVisibleDataAsync();
        if (entry.Route.Page == Page.Library)
            await Task.WhenAll(staleLibrarySources.ToArray().Select(RefreshLibrarySourceInPlaceAsync));
        else if (entry.Route.Page == Page.LibraryCollection && entry.Route.Item is { Playlist: not null } playlist &&
            !collectionDetails.ContainsKey(playlist.Key) && api.Session is { } session && !demo)
            await ReloadEditedPlaylistAsync(playlist, session);
        else if (entry.Route.Page is Page.LibraryFollowing or Page.LibraryPlaylists or Page.LibraryAlbums)
            await RefreshLibrarySourceInPlaceAsync(state.Source);
    }

    private static readonly TimeSpan PageFreshness = TimeSpan.FromMinutes(2);
    private readonly DispatcherTimer pageRefreshTimer = new(TimeSpan.FromSeconds(30));
    private DateTimeOffset feedRefreshAttempt;
    private Task RefreshVisibleDataAsync()
    {
        if (disposed || !Window.IsActive || api.Session == null || browser?.Embedded?.IsBlocked == true)
            return Task.CompletedTask;
        if (page.Value == Page.UserProfile) return RefreshVisibleProfileAsync();
        if (page.Value == Page.Feed && !feedLoading && feedState is { Loaded: true } feed &&
            DateTimeOffset.UtcNow - feed.Checked >= PageFreshness && DateTimeOffset.UtcNow - feedRefreshAttempt >= TimeSpan.FromSeconds(30))
        {
            feedRefreshAttempt = DateTimeOffset.UtcNow;
            return LoadFeedAsync();
        }
        return Task.CompletedTask;
    }

    private void RestoreNavigationScroll(double offset)
    {
        pendingNavigationScroll = offset;
        try
        {
            if (offset == 0 && shellScroll.VerticalOffset != 0) shellScroll.SetScrollOffsets(0, 0);
            // Select the destination's inner viewer before arranging either viewport.
            shellPageScroll.Refresh(scheduleFrame: false);
            if (offset == 0) return;
            // The shell can only clamp against the new page after its virtualized
            // list has been arranged. Settle both scroll viewers before painting.
            for (var pass = 0; pass < 8; pass++)
            {
                Window.PerformLayout();
                RefreshSearchScrollLayout();
                shellPageScroll.Refresh(scheduleFrame: false);
                if (!shellPageScroll.IsReady) continue;
                var target = Math.Min(offset, SmoothScroll.Maximum(shellScroll));
                if (Math.Abs(shellScroll.VerticalOffset - target) < .5) return;
                shellScroll.SetScrollOffsets(0, target);
                shellPageScroll.Refresh(scheduleFrame: false);
            }
            Window.PerformLayout();
        }
        finally { pendingNavigationScroll = null; }
    }

    private void ResetNavigationHistory()
    {
        loading?.Cancel(); ++navigationGeneration;
        trackDetailState = null; userProfileState = null; feedState = null; feedLoading = false;
        ResetPageScrolling(); ResetHomeLoading(); searchLoading.Value = false; searchResults = null; RefreshSearchViews();
        navigationHistory.Clear(); navigationHistory.Add(new(new(Page.Home))); navigationIndex = 0;
        page.Value = Page.Home;
        query.Value = ""; likedFilter.Text = "";
        ReplaceTracks(new([], null));
        eyebrow.Value = UiText.Get("home.eyebrow"); heading.Value = UiText.Get("header.home");
        RestoreNavigationScroll(0);
        RefreshNavVisuals(); RefreshHistoryButtons();
    }

    private void RefreshHistoryButtons()
    {
        canGoBack.Value = navigationIndex > 0;
        canGoForward.Value = navigationIndex < navigationHistory.Count - 1;
    }

    private FrameworkElement NavigationPill()
    {
        Button Arrow(string icon, ObservableValue<bool> enabled, int offset)
        {
            const double radius = ShellHeader.HistoryButtonSize / 2;
            var corners = offset < 0 ? new CornerRadius(radius, 6, 6, radius) : new CornerRadius(6, radius, radius, 6);
            return new HeaderButton(corners, dimDisabledContent: true).Width(ShellHeader.HistoryButtonSize).Height(ShellHeader.HistoryButtonSize)
                .Content(Icons.View(icon, 20, TrackButtons.OnSurface).Center()).BindIsEnabled(enabled)
                .OnClick(() => Run(() => MoveNavigationAsync(offset)));
        }
        backButton = Arrow("arrow-left", canGoBack, -1); forwardButton = Arrow("arrow-right", canGoForward, 1);
        ShortcutHint(backButton, ShortcutAction.Back); ShortcutHint(forwardButton, ShortcutAction.Forward);
        return new StackPanel().Horizontal().Spacing(2).Children(backButton, forwardButton).CenterVertical();
    }
}
