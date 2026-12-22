using Pookie.App.Diagnostics;
using Pookie.App.Hosting;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class WindowLifecycle
{
    private ApplicationStartup CreateStartup(AppRunOptions options) => new(options, Ui.Runtime.DataPaths, Ui.Runtime.Api, Ui.Identity.Sessions, new(
        PrepareRuntime: Ui.Splash.Widevine == null ? null : Ui.Splash.PrepareWidevineAtStartupAsync,
        HideSplashAsync: Ui.Splash.HideStartupSplashAsync, DemoAsync: ShowDemoAsync,
        RejectSessionAsync: () => Ui.Account.DisconnectSoundCloudAsync(forgetAccount: false), LoginAsync: Ui.Account.LoginAsync,
        SignedIn: () => Ui.Identity.SignedIn.Value, HasUser: () => Ui.Identity.User != null,
        RefreshSocial: () => { Ui.Runtime.Run(Ui.Social.LoadLikedIdsAsync); Ui.Runtime.Run(Ui.Social.LoadRepostedIdsAsync); },
        Initialized: () => Ui.Hooks.OnInitialized(), Resume: ResumeSession,
        CreateBrowser: Ui.Account.CreateBrowserSession, Attach: connected => Ui.Account.AttachBrowser(connected),
        Persist: connected => Ui.Runtime.Run(() => Ui.Account.PersistBrowserSessionAsync(connected)),
        SetProfile: user =>
        {
            Ui.Identity.User = user;
            Ui.Identity.ProfileName.Value = user.Username;
            Ui.Identity.SignedIn.Value = true;
            StartupLog.Event("session.authenticated");
            Ui.Artwork.UpdateProfileAvatar(user);
        },
        LoginError: text => Ui.Account.LoginView.SetError(text), Status: Ui.Navigation.Status, AudioStatus: Ui.PlaybackState.AudioStatus), Ui.Runtime.Lifetime.Token);

    private async Task ShowDemoAsync()
    {
        Ui.Navigation.Heading.Value = UiText.Get("header.home");
        Ui.Likes.ReplaceTracks(new TrackPage(Enumerable.Range(1, 3).Select(i => new SoundCloudTrack
        { Id = i, Title = UiText.Format("demo.audio.trackTitle", i), Duration = 12000, User = new() { Username = "Pookie audio test" } }).ToArray(), null));
        await Ui.Home.LoadHomeAsync();
        Ui.Navigation.Status.Value = UiText.Get("demo.audio.description");
    }

    private void ResumeSession()
    {
        Ui.Playback.RestoreLastPlayerTrack();
        Ui.Runtime.Run(() => StartupLog.RunAsync("startup.page", () => Ui.Navigation.PageCoordinator.OpenAsync(Ui.Options.Preferences.StartupPage == "library" ? Page.Library : Page.Home)));
    }

    private void ReleaseWindowResources()
    {
        WindowEvents.Dispose();
        Ui.Shell.TopSearchMotion.Stop();
        Ui.Account.EmbeddedLogin?.Stop();
        Ui.SettingsView.Recorder.Dialog.Close(immediate: true);
        Ui.ShellControls.TooltipLayer.Dispose();
        Ui.Canvas.ReleaseCanvas();
        Ui.Player.ReleaseExpandedPlayer();
        Ui.Feed.DisposeFeed();
        Ui.Profiles.DisposeUserPublicationViews();
        Ui.Track.Details.Dispose();
        Ui.Artwork.DisposeBackdrops(Ui.Profiles.UserHeader);
        Ui.Rows.ReleaseRenderingResources();
        Ui.Collection.CollectionWaveButtonSheen.Dispose();
        Ui.Profiles.DisposeProfileLinks();
        Ui.Artwork.DescriptionFavicons?.Dispose();
        Ui.Playback.DisposeSystemMedia();
        Ui.Queue.QueueLoader.Dispose();
        Ui.Dialogs.ReleaseDialogs();
        Ui.PlayerControls.Lyrics.Dispose();
        Ui.Social.ResetReposts();
        Ui.Social.ResetFollowing();
        Ui.Chat.Page.Dispose();
        Ui.Identity.Sessions.Dispose();
        Ui.Chat.Page.MediaView.Dispose();
        Ui.Likes.LikedFilterDebounce.Dispose();
        Ui.Collection.CollectionFilterDebounce.Dispose();
        Ui.Pages.DisposePageScrolling();
        Ui.Queue.PopupQueueAnimation.Dispose();
        Ui.Splash.CloseWidevine();
        Ui.Hooks.OnDisposed();
        Ui.Account.LoginView.Spinner.IsActive = false;
        Ui.Playback.DisposeSeeking();
        Ui.Player.DisposeTimeline();
        Ui.Home.StopHome();
        Ui.Library.DisposeLoadingViews();
        Ui.Shell.ReleaseInput();
        Ui.Search.ReleasePreviews();
        Ui.Settings.StopSaving();
        Ui.PlaybackState.Loading.Value = false;
        Ui.PlayerControls.Timeline.Buffer.Reset();
        Ui.PlayerControls.Backdrop.Reset();
        Ui.Artwork.AvatarLoading?.Cancel();
    }

    private void ReleaseServices()
    {
        Ui.Navigation.History.Dispose();
        Ui.Account.LoginRequest?.Cancel();
        Ui.PlaybackState.Controller.Dispose();
        Ui.Social.LikedLoading?.Cancel();
        Ui.Playback.DisposeAudio();
        Ui.Runtime.DisposeNetwork();
    }
}
