using Aprillz.MewUI;
using Pookie.App.Storage;

namespace Pookie.App;

internal sealed partial class ApplicationSettings
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        WindowSettings Options,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        PlaybackSessionState PlaybackState,
        LibraryControls LibraryView,
        QueuePresentation Queue,
        SettingsPage SettingsView,
        PlaybackCoordinator Playback,
        SearchPresentation Search,
        Func<TrackCommentsController> TrackComments,
        Action<Storage.AppConfiguration> ApplyChatPreferences,
        Func<ObservableValue<string>> InboxStatus,
        Func<ObservableValue<string>> ThreadStatus);

    private readonly Dependencies Ui;

    internal ApplicationSettings(Dependencies dependencies) => Ui = dependencies;

    internal void OpenStore()
    {
        Configuration = new ConfigurationStore(Ui.Runtime.DataPaths);
    }

    internal void CreateSaveTimer()
    {
        Ui.Options.ConfigurationTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(300));
        Ui.Options.ConfigurationTimer.Tick += SaveConfiguration;
    }

    internal void Initialize()
    {
        RestoreConfiguration();
        ObserveConfiguration();
        SaveConfiguration();
    }

    internal void StopSaving()
    {
        SaveConfiguration();
        Ui.Options.ConfigurationTimer.Dispose();
    }
}
