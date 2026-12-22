namespace Pookie.App;

internal sealed partial class FeedPresentation
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        PageLists Lists,
        LikedTrackState LikesState,
        TrackRowState RowState,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        LibraryControls LibraryView,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SocialActions Social,
        PlaybackCoordinator Playback,
        LikesPage Likes,
        TrackRows Rows,
        HomePresentation Home,
        ProfilePresentation Profiles,
        Func<Task> LoadNextVisiblePageAsync);

    private readonly Dependencies Ui;

    internal FeedPresentation(Dependencies dependencies) => Ui = dependencies;
}
