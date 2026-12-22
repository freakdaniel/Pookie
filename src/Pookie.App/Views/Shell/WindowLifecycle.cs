using Pookie.App.Hosting;

namespace Pookie.App;

internal sealed partial class WindowLifecycle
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
        CanvasPresentation Canvas,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SettingsPage SettingsView,
        SocialActions Social,
        PlaybackCoordinator Playback,
        LikesPage Likes,
        TrackRows Rows,
        SearchPresentation Search,
        HomePresentation Home,
        ProfilePresentation Profiles,
        CollectionPresentation Collection,
        ApplicationSettings Settings,
        FeedPresentation Feed,
        PageNavigation Pages,
        PlaylistDialogs Dialogs,
        AccountSession Account,
        TrackPageHost Track,
        PlayerPresentation Player,
        StartupPresentation Splash,
        ShellLayout Shell,
        ChatPageHost Chat,
        WindowHooks Hooks);

    private readonly Dependencies Ui;

    internal WindowLifecycle(Dependencies dependencies) => Ui = dependencies;

    internal WindowEventController WindowEvents { get; private set; } = null!;
    internal Platform.DisplayMetrics Display => WindowEvents.Display;
    private ApplicationStartup startup = null!;

    internal void Dispose()
    {
        Ui.Runtime.AppLifetime.Stop(ReleaseWindowResources, ReleaseServices);
    }

    internal Task FinishShutdownAsync()
    {
        Dispose();
        return Ui.Runtime.AppLifetime.FinishAsync(Ui.Chat.Page.Resources.Dispose, Ui.Chat.Page.Data.FlushAsync, Ui.Settings.Configuration.FlushAsync,
            () => Ui.Identity.Sessions.Closing, () => Ui.Canvas.CanvasCleanup, () => Ui.DialogsView.ShareDialog.Shutdown,
            () => Ui.PlaybackState.AudioPlayer?.DisposeAsync().AsTask() ?? Task.CompletedTask);
    }

    internal void CleanupIsolatedData() => Ui.Runtime.AppLifetime.CleanupIsolatedData();

    internal void InitializeStartup(AppRunOptions options)
    {
        startup = CreateStartup(options);
    }

    internal void BindEvents()
    {
        WindowEvents = CreateWindowEvents();
    }
}
