using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class CollectionPresentation : IDisposable
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        PageLists Lists,
        TrackRowState RowState,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        CollectionViewState CollectionView,
        PlaylistDialogState DialogsView,
        LibraryControls LibraryView,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SocialActions Social,
        PlaybackCoordinator Playback,
        LikesPage Likes,
        TrackRows Rows,
        SearchPresentation Search,
        HomePresentation Home,
        ProfilePresentation Profiles,
        Action<TextBlock, Func<SoundCloudTrack?>> AttachTrackTitle,
        Action<string?> OpenSoundCloudPage,
        Func<SoundCloudTrack, FrameworkElement, Task> OpenTrackFromRowAsync);

    private readonly Dependencies Ui;

    internal CollectionPresentation(Dependencies dependencies) => Ui = dependencies;

    /// <inheritdoc/>
    public void Dispose()
    {
        CollectionFilterDebounce.Dispose();
        CollectionWaveButtonSheen.Dispose();
    }
}
