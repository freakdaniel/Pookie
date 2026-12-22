using Pookie.App.Browser;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class SocialActions
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        LikedTrackState LikesState,
        TrackRowState RowState,
        WindowNavigation Navigation,
        PlaybackSessionState PlaybackState,
        CollectionViewState CollectionView,
        LibraryControls LibraryView,
        LibraryPresentation Library,
        Func<SoundCloudTrack, bool, WebSession, Task> ApplyLibraryLikeAsync,
        Action<CompactTrackRow> RefreshCompactTrackRow,
        RefreshLikedRowsAction RefreshLikedRows,
        Action RefreshHomeShortcuts,
        Func<UserProfileState?> GetProfileState,
        Action RefreshUserPlaylistActions,
        Action<SoundCloudUser, SoundCloudUser, bool> UpdateProfileFollow,
        Action<long, UserSection, LibraryItem, bool> UpdateProfileMembership,
        Action<long, LibraryItem, bool> UpdateProfileRepost,
        Action InvalidateFollowing,
        Func<Task> RefreshVisibleDataAsync,
        InvalidatePlaylistLibraryAction InvalidatePlaylistLibrary,
        AttachBrowserAction AttachBrowser,
        Func<WebSession, NativeBrowserSession> CreateBrowserSession,
        Func<TrackDetailController> GetTrackDetails);

    private readonly Dependencies Ui;

    internal SocialActions(Dependencies dependencies) => Ui = dependencies;
}
