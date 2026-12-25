using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class PageNavigation
{
    internal int NavigationIndex => Ui.Navigation.History.Index;
    internal readonly PageScrollRestorer PageScroll = new();
    internal readonly ObservableValue<bool> CanGoBack = new(false), CanGoForward = new(false);

    internal Button BackButton { get; private set; } = null!;
    internal Button ForwardButton { get; private set; } = null!;

    private PageCoordinator CreatePageCoordinator() =>
        new(Ui.Navigation.History, new PageDestinations(
            () => Ui.Home.NavigateHomeAsync(), () => Ui.Feed.OpenFeedAsync(), () => Ui.OpenChatsAsync(), () => Ui.SettingsView.SelectedSection.Value,
            Ui.SettingsView.ShowSettingsAsync, Ui.Likes.LikesAsync, Ui.Likes.ShowLibraryTracks, Ui.Library.ShowLibrarySectionAsync, item => Ui.Library.OpenLibraryItemAsync(item),
            (text, section) => { Ui.SearchState.Query.Value = text; return Ui.Search.SearchAsync(section); },
            (track, section, origin) => Ui.GetTrackDetails().OpenAsync(track, section, reload: true, originChart: origin),
            Ui.Profiles.OpenUserProfileAsync, Studio.OpenAsync), () => Ui.Identity.CanUseWorkspace, () => Ui.Runtime.IsDisposed, CaptureNavigation, ActivatePage,
            RestoreNavigationScroll, ReportPageFailure, FinishPageLoad, RestorePage, RefreshRestoredPageAsync,
            TimeProvider.System);

    private NavigationSnapshot CaptureNavigation() => new(new(Ui.LikesState.Tracks.ToArray(), Ui.LikesState.NextHref), Ui.Navigation.Heading.Value, Ui.Navigation.Eyebrow.Value, Ui.Navigation.Status.Value,
        Ui.LibraryView.State.Capture(Ui.Likes.LikedFilter.Text, Ui.Collection.CollectionFilter.Text), Ui.Navigation.CurrentPage.Value == Page.Chats ? 0 : Ui.ShellControls.ShellScroll.VerticalOffset,
        Ui.SearchState.Results, Ui.GetTrackDetails().State, Ui.Profiles.CachedProfile, Ui.Feed.FeedReposts.Value);

    internal ScrollViewer? NavigationScroll() => Ui.Navigation.CurrentPage.Value == Page.Chats || !Ui.ShellControls.ShellPageScroll.IsReady ? null : Ui.ShellControls.ShellScroll;

    internal ScrollViewer? PageContentScroll() => Ui.Navigation.CurrentPage.Value switch
    {
        Page.Home => Ui.Home.HomeScroll,
        Page.Feed => Ui.Feed.FeedList.FindVisualChild<ScrollViewer>() as ScrollViewer,
        Page.Library => Ui.Library.OverviewScroll,
        Page.Studio => Studio.DraftScroll ?? Studio.List.FindVisualChild<ScrollViewer>() as ScrollViewer,
        Page.Search => Ui.Search.SearchList.FindVisualChild<ScrollViewer>() as ScrollViewer,
        Page.Track => Ui.GetTrackDetails().Scroll,
        Page.UserProfile => Ui.Profiles.UserProfileScroll,
        Page.Chats => null,
        Page.Settings => Ui.SettingsView.SettingsScroll,
        Page.LibraryTracks => (ScrollViewer?)Ui.Likes.LikedTrackView.FindVisualChild<ScrollViewer>(),
        var collection when NavigationRoute.IsCollectionPage(collection) => Ui.Collection.CollectionScroll,
        _ => (ScrollViewer?)Ui.RowState.TrackList.FindVisualChild<ScrollViewer>()
    };

    private void PrepareNavigation()
    {
        if (Ui.Navigation.CurrentPage.Value == Page.Studio) Studio.Leave();
        Ui.LibraryView.State.Retry.Value = false;
        ResetPageScrolling(); Ui.Home.ResetHomeLoading(); Ui.Search.SearchLoading.Value = false;
        Ui.Feed.FeedLoading = false; Ui.Feed.FeedSkeleton.SetActive(false); Ui.Profiles.ResetUserLoading();
        Ui.Library.SetLikesLoading(false); Ui.Library.CollectionLoadingView.SetLoading(false); Ui.Navigation.HomeLoadingView.SetLoading(false);
        Ui.ShellControls.ProfileOpen.Value = false;
        Ui.CloseTopSearch(clear: false);
    }

    private void ActivatePage(Page target, bool fromHistory)
    {
        PrepareNavigation();
        if (!fromHistory && Ui.Navigation.CurrentPage.Value != target) Ui.RowState.TrackList.SelectedIndex = -1;
        Ui.Navigation.CurrentPage.Value = target;
        Ui.RefreshNavVisuals();
        RefreshHistoryButtons();
    }

    private void ReportPageFailure(Page target, Exception error)
    {
        if (NavigationRoute.IsCollectionPage(target))
        {
            Ui.LibraryView.State.Status.Value = WindowFeedback.FriendlyError(error);
            Ui.LibraryView.State.Retry.Value = target != Page.LibraryCollection && error is not OperationCanceledException;
        }
        if (target == Page.Studio) Studio.ShowError(error);
        if (target == Page.Search) Ui.Search.SearchStatus.Value = "";
    }

    private void FinishPageLoad(Page target)
    {
        Ui.Library.SetLikesLoading(false);
        // Paint a ready waveform mix directly. Fading a full interactive
        // viewport forces an extra OpenGL surface on its first scroll.
        var directMixReveal = OperatingSystem.IsLinux() && target == Page.LibraryCollection &&
            Ui.LibraryView.State.CollectionMode.Value == TrackViewMode.Waveform && LibraryItemRules.IsSystemCollection(Ui.LibraryView.State.Displayed);
        Ui.Library.CollectionLoadingView.SetLoading(false, animateReveal: !directMixReveal);
        Ui.Navigation.HomeLoadingView.SetLoading(false);
        if (target == Page.Studio) Studio.TrackLoading.SetLoading(false);
        if (target == Page.Search) Ui.Search.SearchLoading.Value = false;
    }

    private void RestorePage(NavigationRoute route, NavigationSnapshot state)
    {
        Ui.Feed.FeedLoading = false;
        Ui.Feed.FeedReposts.Value = state.FeedReposts; Ui.Feed.FeedError = "";
        if (route.Page == Page.Feed) Ui.Feed.RenderFeed();
        Ui.Profiles.CachedProfile = state.UserProfile;
        if (Ui.Profiles.ProfileState is { } profile) Ui.Profiles.ProfileState = profile with { Loading = [] };
        if (route.Page == Page.UserProfile) { Ui.Profiles.SelectedSection.Value = route.UserSection; Ui.Profiles.FailedUserCursor = null; Ui.Profiles.RenderUserProfile(); }
        Ui.GetTrackDetails().Restore(state.Detail, route);
        Ui.Navigation.Heading.Value = UiText.Refresh(state.Heading); Ui.Navigation.Eyebrow.Value = UiText.Refresh(state.Eyebrow); Ui.Navigation.Status.Value = UiText.Refresh(state.Status);
        Ui.LibraryView.State.Restore(state.Library);
        Ui.SearchState.Query.Value = route.Search ?? "";
        Ui.SearchState.Section.Value = route.Section;
        Ui.SearchState.Results = state.SearchResults;
        Ui.Search.SearchHeading.Value = UiText.Format("search.results.query", route.Search);
        Ui.Search.RefreshSearchViews();
        Ui.Likes.LikedFilter.Text = state.Library.LikesFilter; Ui.Likes.LikedFilterDebounce.Flush();
        Ui.LibraryView.State.LikesError.Value = "";
        Ui.Likes.ReplaceTracks((route.Page is Page.Library or Page.LibraryTracks) && Ui.LibraryView.State.Likes != null ? Ui.LibraryView.State.Likes : state.Tracks);
        if (route.Page == Page.Home) Ui.Home.RefreshCachedHome();
        else if (route.Page == Page.Library) { Ui.Library.RefreshLibraryCards(); Ui.Library.RefreshOverviewSections(); }
        else if (route.Page == Page.Studio) Studio.Resume();
        else if (route.Page == Page.Chats) Ui.Runtime.Run(Ui.RefreshChatsAsync);
        else if (route.Page == Page.Settings) { Ui.SettingsView.SelectedSection.Value = route.SettingsSection; Ui.SettingsView.RefreshSettingsControls(); Ui.SettingsView.RefreshSettingsData(); }
        else if (NavigationRoute.IsCollectionPage(route.Page))
        {
            Ui.LibraryView.State.ApplyLatest(route);
            Ui.Library.RenderLibrarySection(); Ui.Collection.CollectionFilter.Text = state.Library.CollectionFilter; Ui.Collection.CollectionFilterDebounce.Flush();
            Ui.LibraryView.State.RestoreStatus(state.Library);
        }
    }

    private async Task RefreshRestoredPageAsync(NavigationRoute route, NavigationSnapshot state)
    {
        Ui.Runtime.Window.InvalidateVisual();
        await RefreshVisibleDataAsync();
        if (route.Page == Page.Library)
            await Task.WhenAll(Ui.Library.Catalog.StaleSources.Select(Ui.Library.RefreshLibrarySourceInPlaceAsync));
        else if (route.Page == Page.LibraryCollection && route.Item is { Playlist: not null } playlist &&
            !Ui.LibraryView.State.Details.ContainsKey(playlist.Key) && Ui.Runtime.Api.Session is { } session && !Ui.Runtime.Demo)
            await Ui.DialogsView.Edits.ReloadAsync(playlist, session);
        else if (route.Page is Page.LibraryFollowing or Page.LibraryPlaylists or Page.LibraryAlbums)
            await Ui.Library.RefreshLibrarySourceInPlaceAsync(state.Library.Source);
    }

    internal Task RefreshVisibleDataAsync()
    {
        if (Ui.Runtime.IsDisposed || !Ui.Runtime.Window.IsActive || Ui.Runtime.Api.Session == null || Ui.Identity.BrowserSession?.Embedded?.IsBlocked == true)
            return Task.CompletedTask;
        if (Ui.Navigation.CurrentPage.Value == Page.Studio) return Studio.RefreshIfDueAsync();
        if (Ui.Navigation.CurrentPage.Value == Page.UserProfile) return Ui.Profiles.RefreshVisibleProfileAsync();
        if (Ui.Navigation.CurrentPage.Value == Page.Feed && !Ui.Feed.FeedLoading && Ui.Feed.State is { Loaded: true } feed &&
            Ui.Navigation.PageCoordinator.TryRefreshFeed(feed.Checked))
            return Ui.Feed.LoadFeedAsync();
        return Task.CompletedTask;
    }

    internal void RestoreNavigationScroll(double offset) =>
        PageScroll.Restore(offset, Ui.ShellControls.ShellScroll, Ui.ShellControls.ShellPageScroll, Ui.Runtime.Window, RefreshSearchScrollLayout);

    internal void ResetNavigationHistory()
    {
        Ui.Navigation.History.Reset();
        Studio.Reset();
        Ui.GetTrackDetails().State = null; Ui.Profiles.ProfileState = null; Ui.Feed.State = null; Ui.Feed.FeedLoading = false;
        ResetPageScrolling(); Ui.Home.ResetHomeLoading(); Ui.Search.SearchLoading.Value = false; Ui.SearchState.Results = null; Ui.Search.RefreshSearchViews();
        Ui.Navigation.CurrentPage.Value = Page.Home;
        Ui.SearchState.Query.Value = ""; Ui.Likes.LikedFilter.Text = "";
        Ui.Likes.ReplaceTracks(new([], null));
        Ui.Navigation.Eyebrow.Value = UiText.Get("home.eyebrow"); Ui.Navigation.Heading.Value = UiText.Get("header.home");
        RestoreNavigationScroll(0);
        Ui.RefreshNavVisuals(); RefreshHistoryButtons();
    }

    internal void RefreshHistoryButtons()
    {
        CanGoBack.Value = Ui.Navigation.History.CanGoBack;
        CanGoForward.Value = Ui.Navigation.History.CanGoForward;
    }

    internal FrameworkElement NavigationPill()
    {
        Button Arrow(string icon, ObservableValue<bool> enabled, int offset)
        {
            const double radius = ShellHeader.HistoryButtonSize / 2;
            var corners = offset < 0 ? new CornerRadius(radius, 6, 6, radius) : new CornerRadius(6, radius, radius, 6);
            return new HeaderButton(corners, dimDisabledContent: true).Width(ShellHeader.HistoryButtonSize).Height(ShellHeader.HistoryButtonSize)
                .Content(Icons.View(icon, 20, TrackButtons.OnSurface).Center()).BindIsEnabled(enabled)
                .OnClick(() => Ui.Runtime.Run(() => Ui.Navigation.PageCoordinator.MoveAsync(offset)));
        }
        BackButton = Arrow("arrow-left", CanGoBack, -1); ForwardButton = Arrow("arrow-right", CanGoForward, 1);
        Ui.SettingsView.ShortcutHint(BackButton, ShortcutAction.Back); Ui.SettingsView.ShortcutHint(ForwardButton, ShortcutAction.Forward);
        return new StackPanel().Horizontal().Spacing(2).Children(BackButton, ForwardButton).CenterVertical();
    }
}
