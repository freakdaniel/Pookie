namespace Pookie.App;

internal sealed partial class ChatPageHost
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        TrackRowState RowState,
        WindowSettings Options,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        PlaylistDialogState DialogsView,
        LibraryControls LibraryView,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SettingsPage SettingsView,
        SocialActions Social,
        PlaybackCoordinator Playback,
        TrackRows Rows,
        SearchPresentation Search,
        ProfilePresentation Profiles,
        PlaylistDialogs Dialogs,
        TrackPageHost Track,
        PlayerPresentation Player,
        ShellLayout Shell);

    private readonly Dependencies Ui;

    internal ChatPageHost(Dependencies dependencies) => Ui = dependencies;

    internal void Initialize()
    {
        Page = CreateChatPage();
    }
}
