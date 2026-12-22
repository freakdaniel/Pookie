using Aprillz.MewUI;
using Pookie.App.Auth;
using Pookie.App.Browser;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal delegate Task DisconnectSoundCloudHandler(bool forgetAccount);
internal delegate void AttachBrowserAction(NativeBrowserSession connected, bool useNativeHttp = true);

internal sealed partial class AccountSession
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        WindowSettings Options,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        PlaylistDialogState DialogsView,
        StartupControls StartupView,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SocialActions Social,
        PlaybackCoordinator Playback,
        LikesPage Likes,
        SearchPresentation Search,
        ApplicationSettings Settings,
        PageNavigation Pages,
        PlaylistDialogs Dialogs,
        Func<int, Func<double, double>, Action<double>, Task> AnimateStartupAsync,
        CloseTopSearchAction CloseTopSearch,
        Action RefreshNavVisuals,
        Func<bool> ChatsClosing,
        Action ResetChats);

    private readonly Dependencies Ui;

    internal AccountSession(Dependencies dependencies) => Ui = dependencies;

    internal CancellationTokenSource? LoginRequest;

    private async Task ConnectSoundCloudAsync()
    {
        if (Ui.Runtime.Demo) { Ui.Navigation.Status.Value = UiText.Get("demo.auth.restart"); return; }
        LoginRequest?.Cancel(); LoginRequest?.Dispose();
        LoginRequest = CancellationTokenSource.CreateLinkedTokenSource(Ui.Runtime.Lifetime.Token);
        LoginRequest.CancelAfter(TimeSpan.FromMinutes(10));
        var token = LoginRequest.Token;
        await Ui.Identity.Sessions.Disconnect();
        WebSession session;
        try
        {
            LoginView.SetState(LoginButtonState.Waiting);
            session = (WebSession)await AuthorizeEmbeddedAsync(token);
            token.ThrowIfCancellationRequested();
            LoginView.SetState(LoginButtonState.Connecting);
        }
        catch (OperationCanceledException) when (!Ui.Runtime.Lifetime.IsCancellationRequested && LoginRequest?.Token == token)
        { Ui.Navigation.Status.Value = UiText.Get("auth.connection.expired"); return; }
        var connectedBrowser = CreateBrowserSession(session);
        var connectedProfile = await SessionController.VerifyLoginAsync(connectedBrowser, token);
        AttachBrowser(connectedBrowser);
        Ui.Social.LikedLoading?.Cancel(); Ui.Social.LikedTask = null;
        Ui.Social.LikedIds.Clear(); Ui.Social.LikedIdsReady = false; Ui.Social.ResetReposts(); Ui.Social.ResetFollowing();
        Ui.Runtime.Api.Session = connectedBrowser.Account;
        Ui.Identity.User = connectedProfile;
        Ui.Library.ClearLibraryData();
        Ui.Pages.ResetNavigationHistory();
        Ui.Identity.ProfileName.Value = Ui.Identity.User.Username;
        Ui.Identity.SignedIn.Value = true;
        Ui.Artwork.UpdateProfileAvatar(Ui.Identity.User);
        Ui.ShellControls.ProfileOpen.Value = false;
        Ui.Playback.RestoreLastPlayerTrack();
        await ShowWorkspaceAsync();
        Ui.Runtime.Run(Ui.Social.LoadLikedIdsAsync); Ui.Runtime.Run(Ui.Social.LoadRepostedIdsAsync);
        var saved = await Ui.Identity.Sessions.PersistAsync(connectedBrowser, connectedProfile.Id, token);
        token.ThrowIfCancellationRequested();
        await Ui.Navigation.PageCoordinator.OpenAsync(Ui.Options.Preferences.StartupPage == "library" ? Page.Library : Page.Home);
        token.ThrowIfCancellationRequested();
        Ui.Navigation.Status.Value = saved ? UiText.Get("auth.status.saved") : UiText.Get("auth.session.temporary");
    }

    internal Task LogoutAsync() => DisconnectSoundCloudAsync(forgetAccount: true);

    internal async Task DisconnectSoundCloudAsync(bool forgetAccount)
    {
        if (Ui.Runtime.IsDisposed || Ui.ChatsClosing()) return;
        Ui.Identity.Workspace.IsEnabled = false;
        Ui.Identity.Workspace.IsHitTestVisible = false;
        LoginView.Busy.Value = true;
        Ui.DialogsView.ShareDialog.Close(true); Ui.Dialogs.ClosePlaylistPicker(); Ui.DialogsView.Editor.Reset(); Ui.ShellControls.ProfileOpen.Value = Ui.Queue.QueueOpen.Value = false;
        Ui.CloseTopSearch(clear: true);
        Ui.Search.ClearLinkPreviews();
        try
        {
            Ui.Playback.CancelSeek();
            LoginRequest?.Cancel(); Ui.Navigation.History.CancelLoad(); Ui.PlaybackState.Controller.Stop(); Ui.Social.LikedLoading?.Cancel();
            Ui.Social.LikedTask = null;
            var browserClosed = Ui.Identity.Sessions.Disconnect();
            Ui.ResetChats();
            if (forgetAccount && Ui.Options.Preferences.LastTrack is { } saved && saved.AccountId == Ui.Identity.User?.Id)
            {
                Ui.Options.Preferences = Ui.Options.Preferences with { LastTrack = null };
                Ui.Settings.SaveConfiguration();
            }
            Ui.Identity.User = null;
            Ui.Library.ClearLibraryData();
            Ui.Pages.ResetNavigationHistory();
            Ui.Identity.SignedIn.Value = false;
            Ui.Artwork.ResetProfileAvatar();
            Ui.Identity.ProfileName.Value = UiText.Get("account.status.signedOut");
            Ui.PlaybackState.CurrentTrack = null; Ui.PlaybackState.IsPlaying.Value = false;
            Ui.Playback.UpdateSystemMedia();
            Ui.PlaybackState.Loading.Value = false;
            Ui.Likes.RefreshLikedPlayback();
            Ui.PlayerControls.PlayerVisible.Value = false;
            Ui.Social.LikedIds.Clear(); Ui.Social.LikedIdsReady = false; Ui.Social.ResetReposts(); Ui.Social.ResetFollowing(); Ui.Social.UpdateLikeState();
            Ui.Queue.State.Clear(); Ui.Queue.QueueLoader.ContextChanged(); Ui.Queue.RefreshQueue();
            Ui.PlaybackState.Presence?.Clear();
            Ui.Runtime.RunSync(() => Ui.PlaybackState.AudioPlayer?.Stop());
            Ui.PlayerControls.Title.Value = UiText.Get("player.chooseTrack"); Ui.PlayerControls.Artist.Value = UiText.Get("player.soundcloudMusic");
            Ui.PlayerControls.CurrentTime.Value = "0:00"; Ui.PlayerControls.TotalTime.Value = "0:00";
            Ui.PlayerControls.Progress.Value = 0; Ui.PlayerControls.Progress.Maximum = 1;
            Ui.PlayerControls.Timeline.Buffer.Reset();
            Ui.PlayerControls.Expanded.Buffer.Reset();
            Ui.Artwork.ResetMiniArtwork();
            Ui.PlayerControls.Backdrop.Reset();
            Ui.Navigation.CurrentPage.Value = Page.Home; Ui.RefreshNavVisuals(); Ui.Navigation.Eyebrow.Value = UiText.Get("home.eyebrow"); Ui.Navigation.Heading.Value = UiText.Get("header.home");
            Ui.Likes.ReplaceTracks(new TrackPage([], null));
            Ui.Navigation.Status.Value = forgetAccount ? UiText.Get("auth.logout.signedOut") :
                UiText.Get("auth.session.signInUnconfirmed");
            LoginView.SetError(forgetAccount ? null : Ui.Navigation.Status.Value);
            await ShowLoginScreenAsync();
            await browserClosed;
            if (Ui.Runtime.IsDisposed || !forgetAccount) return;
            try { await Ui.Identity.Sessions.ForgetAsync(Ui.Runtime.DataPaths); }
            catch (InvalidOperationException)
            {
                if (!Ui.Runtime.IsDisposed) Ui.Navigation.Status.Value = UiText.Get("auth.logout.sessionRemovalFailed");
                return;
            }
            if (!Ui.Runtime.IsDisposed) Ui.Navigation.Status.Value = UiText.Get("auth.logout.signedOut");
        }
        finally { if (!Ui.Runtime.IsDisposed) LoginView.Busy.Value = false; }
    }

    internal Task<SoundCloudUser> RestoreSoundCloudProfileAsync(NativeBrowserSession connected, CancellationToken token) =>
        Ui.Identity.Sessions.RestoreProfileAsync(connected, token);

    internal Task PersistBrowserSessionAsync(NativeBrowserSession connected) =>
        Ui.Identity.Sessions.PersistAsync(connected, Ui.Identity.User?.Id, Ui.Runtime.Lifetime.Token);

    internal void AttachBrowser(NativeBrowserSession connected, bool useNativeHttp = true)
    {
        var dispatcher = Application.Current.Dispatcher;
        Ui.Identity.Sessions.Attach(connected, useNativeHttp, action => dispatcher?.BeginInvoke(action),
            active => Ui.Runtime.Run(() => PersistBrowserSessionAsync(active)), Notify);

        void Notify(BrowserRequestEvent message)
        {
            if (message.Kind == "blocked") Ui.Navigation.Status.Value = UiText.Get("soundcloud.browser.restrictedStopped");
            if (message.Kind == "checking" && message.Interactive && connected.Embedded is { } web)
                Ui.Runtime.Run(() => ShowEmbeddedChallengeAsync(web));
            if (message.Kind == "checking") Ui.Navigation.Status.Value = message.ChallengeType == "hard_block"
                ? UiText.Get("soundcloud.browser.blockedDetails")
                : message.Interactive
                ? UiText.Get("auth.verification.sitePrompt")
                : UiText.Get("auth.verification.waiting");
            if (message.Kind == "passed") Ui.Navigation.Status.Value = Ui.Social.LikeBusy ? UiText.Get("auth.verification.finishingAction") : UiText.Get("auth.verification.passed");
            if (message.Kind == "challenge-error") Ui.Navigation.Status.Value = UiText.Get("auth.verification.displayFailed");
        }
    }

    internal NativeBrowserSession CreateBrowserSession(WebSession account)
    {
        var connected = new NativeBrowserSession(account);
        connected.UseEmbedded(new EmbeddedWebWorker(Ui.Runtime.Window, account));
        return connected;
    }

    internal void SetBrand(string brandFontFamily)
    {
        this.brandFontFamily = brandFontFamily;
    }

    internal void Initialize()
    {
        Ui.Identity.Sessions = new(Ui.Runtime.Api, Ui.Runtime.Http, Ui.Runtime.Lifetime.Token);
    }
}
