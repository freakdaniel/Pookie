namespace Pookie.App;

internal sealed partial class ShellLayout
{
    internal bool ExecuteShortcut(ShortcutAction action)
    {
        if (action != ShortcutAction.RepaintOverlay && Ui.ShellControls.Menus.Entries.Any(menu => menu.Layer.IsOpen) &&
            !(Ui.Queue.QueueOpen.Value && action == ShortcutAction.Queue)) return false;
        Action? command = action switch
        {
            ShortcutAction.Back when Ui.Pages.CanGoBack.Value => () => Ui.Runtime.Run(() => Ui.Navigation.PageCoordinator.MoveAsync(-1)),
            ShortcutAction.Forward when Ui.Pages.CanGoForward.Value => () => Ui.Runtime.Run(() => Ui.Navigation.PageCoordinator.MoveAsync(1)),
            ShortcutAction.Settings => () => Ui.Runtime.Run(() => Ui.SettingsView.ShowSettingsAsync(Ui.SettingsView.SelectedSection.Value)),
            ShortcutAction.Search => OpenTopSearch,
            ShortcutAction.Find when Ui.Navigation.CurrentPage.Value == Page.Chats => Ui.GetChatPage().Search.Find,
            ShortcutAction.Find when Ui.Navigation.CurrentPage.Value == Page.LibraryTracks => () => Ui.Likes.LikedFilter.Focus(),
            ShortcutAction.Find when Ui.Navigation.CurrentPage.Value == Page.LibraryCollection && Ui.LibraryView.State.PlaylistVisible.Value => () => Ui.Collection.CollectionFilter.Focus(),
            ShortcutAction.Play when Ui.PlayerControls.PlayerVisible.Value => () => Ui.Runtime.Run(Ui.Playback.ToggleAsync),
            ShortcutAction.Previous when Ui.Queue.State.Snapshot.CanPrevious => () => Ui.Runtime.Run(() => Ui.Queue.SkipAsync(-1)),
            ShortcutAction.Next when Ui.Queue.State.Snapshot.CanNext => () => Ui.Runtime.Run(() => Ui.Queue.SkipAsync(1)),
            ShortcutAction.VolumeUp => () => Ui.PlayerControls.Volume.Value = Math.Min(Ui.Options.Preferences.MaximumVolume, Ui.PlayerControls.Volume.Value + 5),
            ShortcutAction.VolumeDown => () => Ui.PlayerControls.Volume.Value = Math.Max(0, Ui.PlayerControls.Volume.Value - 5),
            ShortcutAction.Mute => Ui.Player.ToggleMute,
            ShortcutAction.Queue when Ui.PlayerControls.PlayerVisible.Value && Ui.PlayerControls.Expanded.IsOpen => () => Ui.PlayerControls.Expanded.TogglePanel(PlayerPanel.Queue),
            ShortcutAction.Queue when Ui.PlayerControls.PlayerVisible.Value => ToggleCompactQueue,
            ShortcutAction.SeekBack or ShortcutAction.SeekForward when Ui.PlaybackState.AudioReady && !Ui.PlaybackState.AudioPreparing && !Ui.Playback.SeekDragging =>
                () => { Ui.Playback.QueueSeek(Ui.PlayerControls.Progress.Value + (action == ShortcutAction.SeekForward ? 10 : -10)); Ui.Playback.FlushSeek(); },
            ShortcutAction.Expand when Ui.PlayerControls.PlayerVisible.Value => () => Ui.PlayerControls.Expanded.SetOpen(!Ui.PlayerControls.Expanded.IsOpen),
            ShortcutAction.Lyrics when Ui.PlayerControls.PlayerVisible.Value => ToggleLyrics,
            ShortcutAction.Like when Ui.Social.LikeAvailable.Value => () => Ui.Runtime.Run(Ui.Social.ToggleLikeAsync),
            ShortcutAction.Shuffle => () => Ui.Queue.Shuffle.Value = !Ui.Queue.Shuffle.Value,
            ShortcutAction.Repeat => Ui.Queue.CycleRepeat,
            ShortcutAction.RepaintOverlay => () => WindowPresentation.ToggleDirtyRegionOverlay(Ui.Runtime.Window),
            _ => null
        };
        if (command == null) return false;
        Ui.ShellControls.TooltipLayer.ShortcutInvoked();
        command();
        return true;
    }

    private void ToggleLyrics()
    {
        var openingWithLyrics = !Ui.PlayerControls.Expanded.IsOpen && Ui.PlayerControls.Expanded.Mode == PlayerPanel.Lyrics;
        Ui.PlayerControls.Expanded.SetOpen(true);
        if (!openingWithLyrics) Ui.PlayerControls.Expanded.TogglePanel(PlayerPanel.Lyrics);
    }

    internal void ToggleCompactQueue()
    {
        Ui.Queue.QueueOpen.Value = !Ui.Queue.QueueOpen.Value;
        Ui.ShellControls.ProfileOpen.Value = false;
    }
}
