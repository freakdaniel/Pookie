using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Storage;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly TrackDetailController trackDetails;

    private TrackDetailController CreateTrackDetails() => new(
        new TrackPageContext(
            Api: api,
            Pages: pageCoordinator,
            Navigation: navigation,
            Page: page,
            Status: status,
            Artwork: artworkLoader,
            Covers: covers,
            Demo: demo,
            Lifetime: lifetime.Token,
            Disposed: () => disposed,
            Preferences: () => preferences,
            User: () => me,
            Run: Run,
            Error: FriendlyError),
        new TrackPageShell(
            Window: () => Window,
            Workspace: () => workspace,
            Scroll: () => shellScroll,
            Header: () => startupHeader,
            Menus: menus,
            PlayerBackdrop: playerBackdrop,
            PlayButton: () => playerPlayButton,
            Scrolling: TrackScrollInMotion,
            Wheel: ScrollShellWheel,
            OpenUrl: OpenSettingsUrl,
            External: OpenExternalUrl,
            Copy: CopyText,
            Confirm: ConfirmAsync),
        new TrackPagePlayback(
            Current: () => current,
            Ready: () => audioReady,
            Playing: isPlaying,
            Position: () => likedPlaybackPosition,
            Progress: () => progress.Value,
            PreviewingSeek: () => seekDragging || pendingSeek != null || seeking,
            Player: () => fullPlayer,
            Canvas: trackCanvasLayer,
            RefreshCanvas: RefreshTrackCanvas,
            ClearCanvas: ClearTrackCanvas,
            Select: SelectLibraryTrack,
            SeekAsync: SeekLikedTrackAsync,
            WaveformAsync: GetTrackWaveformAsync,
            Enqueue: EnqueueTrack),
        new TrackPageSocial(
            LoadFollowing: LoadFollowingAsync,
            RefreshFollowing: RefreshFollowingButtons,
            RefreshRepost: RefreshRepostState,
            Liked: IsTrackLiked,
            CanLike: CanLikeTrack,
            Pending: IsLikePending,
            ToggleLike: ToggleTrackLikeAsync,
            ToggleRepost: ToggleTrackRepostAsync,
            Reposted: id => repostedIds.Contains(id),
            ChangeMembership: ChangeMembership,
            UserItem: UserItem,
            UpdateComment: UpdateProfileComment),
        new TrackPageViews(
            Sharing: sharing,
            Menu: trackMenu,
            Follow: user => ArtistFollowButton(user),
            Playlist: AddToPlaylistButton,
            UserLink: AttachUserLink,
            Header: (title, action) => SectionHeader(title, action),
            Preview: (cover, title, url) => ArtworkPreviewButton(cover, title, url, out trackCoverMenu, flipCanvas: true),
            Glass: (columns, image) => AttachCardGlass(columns, image, deferRefraction: true),
            Icon: (uri, token) => (descriptionFavicons ??= new(imageDiskCache)).LoadAsync(uri, token),
            OpenItem: item => OpenLibraryItemAsync(item),
            Compact: () => CreateCompactTrackRow(),
            BindCompact: (row, track) => BindCompactTrackRow(row, track),
            CreateRow: () => CreatePooledLibraryTrackRow(),
            BindRow: BindLibraryTrackRow,
            ClearRow: ClearLibraryTrackRow,
            ForgetRow: root => likedRows.Remove(root),
            Card: () => CreateCollectionCardView(responsive: true),
            RefreshCard: card => RefreshCollectionCardPlayback(card, animate: false),
            List: ViewportList,
            Tracks: (list, items) => SetPageItems(list, items, LoadingRowStyle.Waveform),
            Cards: (list, items, equal) => SetPageItems(list, items, LoadingRowStyle.CardRow, equal)));
}
