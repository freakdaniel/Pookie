using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal delegate Task OpenUserProfileHandler(SoundCloudUser user, UserSection section = UserSection.Overview);

internal sealed partial class ProfilePresentation
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        PageLists Lists,
        TrackRowState RowState,
        WindowNavigation Navigation,
        PlaybackSessionState PlaybackState,
        PlaylistDialogState DialogsView,
        LibraryControls LibraryView,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SocialActions Social,
        PlaybackCoordinator Playback,
        LikesPage Likes,
        TrackRows Rows,
        HomePresentation Home,
        Action<LikedTrackRow> ConfigureScrollingWaveRow,
        Func<List<UserPlaylistActionView>> GetFeedPlaylistActions,
        Action RefreshFeedPlayback,
        Action<TextBlock, Func<SoundCloudTrack?>> AttachTrackTitle,
        Action<string, Action> OpenExternalUrl,
        Func<MouseWheelEventArgs, bool> ScrollShellWheel);

    private readonly Dependencies Ui;

    internal ProfilePresentation(Dependencies dependencies) => Ui = dependencies;

    internal void DisposeProfileLinks()
    {
        musicDebounce.Dispose();
        UserDescriptionLinks.Dispose();
        UserBioLinks.Dispose();
    }

    internal void ResetProfile()
    {
        ProfileState = null;
        UserArtworkKey = default;
        UserArtworkReady = false;
        if (UserOverviewBody == null) return;
        ClearUserOverview();
        ClearUserSidebar();
        ClearUserComments();
    }
}
