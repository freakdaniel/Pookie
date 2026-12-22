using Pookie.App.Storage;

namespace Pookie.App;

internal sealed partial class SettingsPage
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        WindowSettings Options,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        LibraryControls LibraryView,
        QueuePresentation Queue,
        Action<string> CopyText,
        Action SaveConfiguration,
        Action<Func<AppConfiguration, AppConfiguration>> UpdatePreferences,
        Func<Task> LogoutAsync,
        Action<string, Action> OpenExternalUrl,
        Action OpenIllustrationCredits,
        Func<Task> ClearDraftsAsync,
        Func<ChatPreferencesController> ChatPreferences);

    private readonly Dependencies Ui;

    internal SettingsPage(Dependencies dependencies) => Ui = dependencies;
}
