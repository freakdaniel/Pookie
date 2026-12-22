using Aprillz.MewUI;

namespace Pookie.App;

internal sealed partial class TrackPageHost
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        PageLists Lists,
        TrackRowState RowState,
        WindowSettings Options,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        PlaylistDialogState DialogsView,
        LibraryControls LibraryView,
        CanvasPresentation Canvas,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SettingsPage SettingsView,
        SocialActions Social,
        PlaybackCoordinator Playback,
        LikesPage Likes,
        TrackRows Rows,
        HomePresentation Home,
        ProfilePresentation Profiles,
        CollectionPresentation Collection,
        PlaylistDialogs Dialogs,
        Action<string, Action> OpenExternalUrl,
        Func<MouseWheelEventArgs, bool> ScrollShellWheel);

    private readonly Dependencies Ui;

    internal TrackPageHost(Dependencies dependencies) => Ui = dependencies;

    internal void Initialize()
    {
        Details = CreateTrackDetails();
    }
}
