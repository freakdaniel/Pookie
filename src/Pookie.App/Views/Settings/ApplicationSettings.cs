using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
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
        if (Ui.Options.Preferences.RememberWindowSize)
        {
            var window = Ui.Runtime.Window;
            var size = window.WindowState == WindowState.Normal ? window.ClientSize : window.RestoreBounds.Size;
            // Starting maximized can leave RestoreBounds at the framework's pre-layout size.
            if (size.Width < SavedWindowSize.MinWidth || size.Height < SavedWindowSize.MinHeight)
                size = new Size(window.WindowSize.Width, window.WindowSize.Height);
            Ui.Options.Preferences = Ui.Options.Preferences with
            {
                LastWindowSize = new(size.Width, size.Height, window.WindowState == WindowState.Maximized)
            };
        }
        SaveConfiguration();
        Ui.Options.ConfigurationTimer.Dispose();
    }
}
