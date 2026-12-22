using Aprillz.MewUI;
using Pookie.App.Hosting;
using Pookie.App.Diagnostics;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    // Optional host extensions; unimplemented hooks are erased from the production assembly.
    partial void OnWindowReady();
    partial void OnInitialized();
    partial void OnStartupTransitionCompleted();
    partial void OnDisposed();

    private ApplicationStartup CreateStartup(AppRunOptions options) => new(options, dataPaths, api, sessions, new(
        PrepareRuntime: widevineSetup == null ? null : PrepareWidevineAtStartupAsync,
        HideSplashAsync: HideStartupSplashAsync, DemoAsync: ShowDemoAsync,
        RejectSessionAsync: () => DisconnectSoundCloudAsync(forgetAccount: false), LoginAsync: LoginAsync,
        SignedIn: () => signedIn.Value, HasUser: () => me != null,
        RefreshSocial: () => { Run(LoadLikedIdsAsync); Run(LoadRepostedIdsAsync); },
        Initialized: () => OnInitialized(), Resume: ResumeSession,
        CreateBrowser: CreateBrowserSession, Attach: connected => AttachBrowser(connected),
        Persist: connected => Run(() => PersistBrowserSessionAsync(connected)),
        SetProfile: user =>
        {
            me = user;
            profile.Value = user.Username;
            signedIn.Value = true;
            StartupLog.Event("session.authenticated");
            UpdateProfileAvatar(user);
        },
        LoginError: text => loginView.SetError(text), Status: status, AudioStatus: audioStatus), lifetime.Token);

    private async Task ShowDemoAsync()
    {
        heading.Value = UiText.Get("header.home");
        ReplaceTracks(new TrackPage(Enumerable.Range(1, 3).Select(i => new SoundCloudTrack
        { Id = i, Title = UiText.Format("demo.audio.trackTitle", i), Duration = 12000, User = new() { Username = "Pookie audio test" } }).ToArray(), null));
        await LoadHomeAsync();
        status.Value = UiText.Get("demo.audio.description");
    }

    private void ResumeSession()
    {
        RestoreLastPlayerTrack();
        Run(() => StartupLog.RunAsync("startup.page", () => pageCoordinator.OpenAsync(preferences.StartupPage == "library" ? Page.Library : Page.Home)));
    }

    private void ReleaseWindowResources()
    {
        windowEvents.Dispose();
        topSearchMotion.Stop();
        embeddedLogin?.Stop();
        shortcutRecorder.Dialog.Close(immediate: true);
        tooltipLayer.Dispose();
        UnsubscribeCanvasNetwork();
        ClearTrackCanvas();
        fullPlayer.Dispose();
        hiddenPlayerWarmup?.Dispose();
        DisposeFeed();
        DisposeUserPublicationViews(); trackDetails.Dispose();
        collectionGlass?.Dispose();
        if (userHeaderGlass != null) { userHeader.BackgroundChanged -= userHeaderGlass.Invalidate; userHeaderGlass.Dispose(); }
        foreach (var row in likedRows.Values) row.ReleaseRenderingResources();
        collectionWaveButtonSheen.Dispose();
        userDescriptionLinks.Dispose(); userBioLinks.Dispose();
        descriptionFavicons?.Dispose();
        DisposeSystemMedia();
        queueLoader.Dispose();
        sharing.Dispose(); ClosePlaylistPicker(); playlistEditor.Reset(); lyricPanel.Dispose(); ResetReposts(); ResetFollowing(); chats.Dispose();
        sessions.Dispose();
        chats.MediaView.Dispose();
        likedFilterDebounce.Dispose(); collectionFilterDebounce.Dispose();
        DisposePageScrolling();
        popupQueueAnimation.Dispose();
        if (widevineSetup != null)
        {
            widevineDialog.Close(immediate: true);
            widevineLicenseLinks.Dispose();
        }
        OnDisposed();
        loginView.Spinner.IsActive = false;
        CancelSeek(); seekTimer.Dispose(); timeline.Dispose();
        foreach (var hover in hoverReveals) hover.Dispose();
        CancelHomeChartRequest();
        homeMix?.Carousel.SetMotionActive(false);
        foreach (var view in libraryLoadingViews) view.Dispose();
        searchInput?.Dispose(); windowClipboard?.Dispose(); clipboardTimer?.Dispose();
        query.Changed -= RefreshSearchLinkPreview; ClearSearchLink();
        ClearLinkPreviews();
        SaveConfiguration(); configurationTimer.Dispose();
        playbackLoading.Value = false;
        timeline.Buffer.Reset();
        playerBackdrop.Reset();
        avatarLoading?.Cancel();
    }

    private void ReleaseServices()
    {
        navigation.Dispose(); login?.Cancel(); playbackController.Dispose(); likedLoading?.Cancel();
        videoMusicFade.Stop();
        timer.Dispose(); player?.Dispose(); presence?.Dispose();
        regionalPlayback?.Dispose();
        http.Dispose();
    }
}
