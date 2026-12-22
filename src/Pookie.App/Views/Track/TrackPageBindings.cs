using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Storage;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed record TrackPageContext(
    SoundCloudWebClient Api,
    PageCoordinator Pages,
    NavigationController<NavigationRoute, NavigationSnapshot> Navigation,
    ObservableValue<Page> Page,
    ObservableValue<string> Status,
    ArtworkLoader Artwork,
    ArtworkPresenter Covers,
    bool Demo,
    CancellationToken Lifetime,
    Func<bool> Disposed,
    Func<AppConfiguration> Preferences,
    Func<SoundCloudUser?> User,
    Action<Func<Task>> Run,
    Func<Exception, string> Error);

internal sealed record TrackPageShell(
    Func<Window> Window,
    Func<PlayerWorkspace> Workspace,
    Func<ScrollViewer> Scroll,
    Func<ShellHeader> Header,
    ShellMenus Menus,
    PlayerBackdrop PlayerBackdrop,
    Func<Button> PlayButton,
    Func<bool> Scrolling,
    Func<MouseWheelEventArgs, bool> Wheel,
    Action<string> OpenUrl,
    Action<string, Action> External,
    Action<string> Copy,
    Func<string, string, Window, Task<bool>> Confirm);

internal sealed record TrackPagePlayback(
    Func<SoundCloudTrack?> Current,
    Func<bool> Ready,
    ObservableValue<bool> Playing,
    Func<double> Position,
    Func<double> Progress,
    Func<bool> PreviewingSeek,
    Func<ExpandedPlayerController> Player,
    TrackCanvasLayer Canvas,
    Action RefreshCanvas,
    Action ClearCanvas,
    Action<SoundCloudTrack> Select,
    Func<SoundCloudTrack, double, Task> SeekAsync,
    Func<SoundCloudTrack, Task<float[]?>> WaveformAsync,
    Action<SoundCloudTrack, bool> Enqueue);

internal sealed record TrackPageSocial(
    Func<Task> LoadFollowing,
    Action RefreshFollowing,
    Action RefreshRepost,
    Func<SoundCloudTrack, bool> Liked,
    Func<SoundCloudTrack, bool> CanLike,
    Func<SoundCloudTrack, bool> Pending,
    Func<SoundCloudTrack, Task> ToggleLike,
    Func<SoundCloudTrack, Task> ToggleRepost,
    Func<long, bool> Reposted,
    Func<LibraryPage, LibraryItem, bool, LibraryPage> ChangeMembership,
    Func<SoundCloudUser, LibraryItem> UserItem,
    Action<long, SoundCloudTrack, SoundCloudComment, bool> UpdateComment);

internal sealed record TrackPageViews(
    ShareDialog Sharing,
    TrackContextMenu Menu,
    Func<Func<SoundCloudUser?>, Button> Follow,
    Func<Func<SoundCloudTrack?>, string, double, Button> Playlist,
    Action<UIElement, Func<SoundCloudUser?>> UserLink,
    Func<string, Action, Button> Header,
    Func<Image, Func<string?>, Func<string?>, Button> Preview,
    Func<TrackPageColumns, Image, CoverGlassBackdrop> Glass,
    Func<Uri, CancellationToken, Task<ImageSource?>> Icon,
    Func<LibraryItem, Task> OpenItem,
    Func<CompactTrackRow> Compact,
    Action<CompactTrackRow, SoundCloudTrack?> BindCompact,
    Func<LikedTrackRow> CreateRow,
    Action<LikedTrackRow, SoundCloudTrack> BindRow,
    Action<LikedTrackRow> ClearRow,
    Action<Grid> ForgetRow,
    Func<CollectionCardView> Card,
    Action<CollectionCardView> RefreshCard,
    Func<ItemsControl> List,
    Action<ScrollableItemsBase, IEnumerable<SoundCloudTrack>> Tracks,
    Action<ScrollableItemsBase, IEnumerable<TrackDetailController.TrackSectionCardRow>, Func<object, object, bool>> Cards);
