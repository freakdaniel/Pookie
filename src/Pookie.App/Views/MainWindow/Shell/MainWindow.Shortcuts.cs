using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private bool ExecuteShortcut(ShortcutAction action)
    {
        if (action != ShortcutAction.RepaintOverlay && menus.Entries.Any(menu => menu.Layer.IsOpen) &&
            !(queueOpen.Value && action == ShortcutAction.Queue)) return false;
        Action? command = action switch
        {
            ShortcutAction.Back when canGoBack.Value => () => Run(() => pageCoordinator.MoveAsync(-1)),
            ShortcutAction.Forward when canGoForward.Value => () => Run(() => pageCoordinator.MoveAsync(1)),
            ShortcutAction.Settings => () => Run(() => ShowSettingsAsync(settingsSection.Value)),
            ShortcutAction.Search => OpenTopSearch,
            ShortcutAction.Find when page.Value == Page.Chats => chats.Search.Find,
            ShortcutAction.Find when page.Value == Page.LibraryTracks => () => likedFilter.Focus(),
            ShortcutAction.Find when page.Value == Page.LibraryCollection && libraryState.PlaylistVisible.Value => () => collectionFilter.Focus(),
            ShortcutAction.Play when playerVisible.Value => () => Run(ToggleAsync),
            ShortcutAction.Previous when playbackQueue.Snapshot.CanPrevious => () => Run(() => SkipAsync(-1)),
            ShortcutAction.Next when playbackQueue.Snapshot.CanNext => () => Run(() => SkipAsync(1)),
            ShortcutAction.VolumeUp => () => volume.Value = Math.Min(preferences.MaximumVolume, volume.Value + 5),
            ShortcutAction.VolumeDown => () => volume.Value = Math.Max(0, volume.Value - 5),
            ShortcutAction.Mute => ToggleMute,
            ShortcutAction.Queue when playerVisible.Value && fullPlayer.IsOpen => () => fullPlayer.TogglePanel(PlayerPanel.Queue),
            ShortcutAction.Queue when playerVisible.Value => ToggleCompactQueue,
            ShortcutAction.SeekBack or ShortcutAction.SeekForward when audioReady && !audioPreparing && !seekDragging =>
                () => { QueueSeek(progress.Value + (action == ShortcutAction.SeekForward ? 10 : -10)); FlushSeek(); },
            ShortcutAction.Expand when playerVisible.Value => () => fullPlayer.SetOpen(!fullPlayer.IsOpen),
            ShortcutAction.Lyrics when playerVisible.Value => ToggleLyrics,
            ShortcutAction.Like when likeAvailable.Value => () => Run(ToggleLikeAsync),
            ShortcutAction.Shuffle => () => shuffle.Value = !shuffle.Value,
            ShortcutAction.Repeat => CycleRepeat,
            ShortcutAction.RepaintOverlay => () => WindowPresentation.ToggleDirtyRegionOverlay(Window),
            _ => null
        };
        if (command == null) return false;
        tooltipLayer.ShortcutInvoked();
        command();
        return true;
    }

    private void ToggleLyrics()
    {
        var openingWithLyrics = !fullPlayer.IsOpen && fullPlayer.Mode == PlayerPanel.Lyrics;
        fullPlayer.SetOpen(true);
        if (!openingWithLyrics) fullPlayer.TogglePanel(PlayerPanel.Lyrics);
    }

    private void ToggleCompactQueue()
    {
        queueOpen.Value = !queueOpen.Value;
        profileOpen.Value = false;
    }
}
