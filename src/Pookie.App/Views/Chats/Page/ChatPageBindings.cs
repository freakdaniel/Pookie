using System.Runtime.CompilerServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Platform;
using Pookie.App.Playback;
using Pookie.App.Storage;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed record ChatPageContext(
    SoundCloudWebClient Api,
    Func<Window> Window,
    Func<SoundCloudUser?> User,
    bool Demo,
    Func<bool> Disposed,
    Func<bool> Blocked,
    CancellationToken Lifetime,
    AppDataPaths Paths,
    Func<AppConfiguration> Settings,
    ObservableValue<Page> Page,
    PageCoordinator Pages,
    ObservableValue<bool> SignedIn,
    Action<Func<Task>> Run,
    Func<Exception, string> Error);

internal sealed record ChatPageShell(
    Func<PlayerWorkspace> Workspace,
    Func<Image> Avatar,
    ShellMenus Menus,
    ArtworkContextMenu ArtworkMenu,
    Dictionary<ScrollViewer, SmoothScroll> Scrolls,
    Func<LinuxWindowClipboard?> Clipboard,
    Func<Button, ShortcutAction, string?, Button> Shortcut,
    Action<string, Action> External,
    Action<string> Copy,
    Func<SettingsSection, Task> ShowSettings,
    Func<long, string> Bytes,
    Func<Func<Task<string>>, Task> SettingsOperation,
    Func<string, string, Window, Task<bool>> Confirm,
    Color NavInk,
    Color NavHover);

internal sealed record ChatPagePlayback(
    Func<SoundCloudTrack?> Current,
    Func<bool> Ready,
    ObservableValue<bool> Playing,
    Func<double> Position,
    Func<bool> Expanded,
    PlaybackQueue Queue,
    Func<long> Generation,
    Action RefreshQueue,
    Func<Task> Toggle,
    Func<SoundCloudTrack, Task> Play,
    Action<PlaybackContext, SoundCloudTrack[], SoundCloudTrack, int?> StartQueue,
    Func<LibraryItem, Task> PlayCollection,
    Func<Task> Suspend,
    Action Restore,
    Action<double> Seek);

internal sealed record ChatPageLibrary(
    ArtworkLoader Artwork,
    ArtworkPresenter Covers,
    LibraryPageState State,
    Func<ShareDialog> Sharing,
    ConditionalWeakTable<ImageSource, Task<PlayerPalette>> Palettes,
    Func<LibraryItem, Task> OpenItem,
    Func<SoundCloudTrack, Task> OpenTrack,
    Func<SoundCloudUser, Task> OpenUser,
    Func<SoundCloudTrack, Task> ToggleLike,
    Func<SoundCloudTrack, Task> ToggleRepost,
    Func<SoundCloudTrack, Task> AddToPlaylist,
    Func<string, CancellationToken, Task<LibraryItem>> Resolve,
    Func<string, CancellationToken, Task<(LibraryItem Item, ImageSource? Cover)>> Preview);

internal sealed record ChatPageViews(
    Func<Action<SoundCloudTrack>, Action, bool, CompactTrackRow> Compact,
    Action<CompactTrackRow, SoundCloudTrack?, bool> Bind,
    Func<CompactTrackRow, string?, string, Task<ImageSource?>> LoadCompactArt,
    List<CompactTrackRow> CompactRows,
    Func<FrameworkElement, LibraryLoadingView> Loading,
    Action<LikedTrackRow> RefreshRow,
    Func<LikedTrackRow, SoundCloudTrack, Task> Waveform,
    ViewerButton PlayerButton,
    Func<Slider> Slider,
    List<HoverReveal> Hovers);
