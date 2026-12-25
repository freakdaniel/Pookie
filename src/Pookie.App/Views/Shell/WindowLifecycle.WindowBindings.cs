#if WINDOWS
using Pookie.App.Playback;
#endif

namespace Pookie.App;

internal sealed partial class WindowLifecycle
{
    private WindowEventController CreateWindowEvents() => new(Ui.Runtime.Window,
        new(Ui.Navigation.CurrentPage, Ui.Chat.Page, Ui.Track.Details, Ui.PlayerControls.Lyrics, Ui.PlayerControls.Expanded, Ui.PlayerControls.Timeline, Ui.ShellControls.Menus, Ui.DialogsView.ShareDialog, Ui.DialogsView.Editor, Ui.Navigation.SmoothScrolls),
        new(Recorder: Ui.SettingsView.Recorder, Assigned: Ui.SettingsView.Assigned, Refreshers: Ui.SettingsView.ShortcutRefreshers, Execute: Ui.Shell.ExecuteShortcut,
            SettingsSection: Ui.SettingsView.SelectedSection,
            Blocked: () => Ui.Runtime.IsDisposed || !Ui.Identity.CanUseWorkspace || Ui.StartupView.Splash.IsVisible || Ui.SettingsView.SettingsBusy || Ui.SettingsView.ConfirmingShortcut,
            Widevine: Ui.Splash.Widevine == null ? null : Ui.Splash.WidevineDialog, Login: Ui.Account.EmbeddedLoginDialog,
            Playlist: Ui.DialogsView.PlaylistDialog, StudioTrack: Ui.Pages.Studio.TrackEditor.Dialog,
            PickerClosing: () => Ui.Dialogs.PlaylistPickerClosing, PickerOpen: Ui.Dialogs.PlaylistPickerOpen,
            ClosePicker: Ui.Dialogs.ClosePlaylistPicker, Searching: Ui.ShellControls.Searching, CloseSearch: () => Ui.Shell.CloseTopSearch(clear: true)),
        new(Run: Ui.Runtime.Run, Disposed: () => Ui.Runtime.IsDisposed, Close: Dispose, Prepare: PrepareWindowServices,
            StartMedia: () => { if (Ui.Playback.EnableSystemMedia && Ui.PlaybackState.AudioPlayer != null) Ui.Runtime.Run(Ui.Playback.InitializeSystemMediaAsync); },
            Start: StartWindowServices, Initialize: startup.StartAsync, RefreshPage: Ui.Pages.RefreshVisibleDataAsync, RefreshCanvas: Ui.Canvas.RefreshCanvas,
            RefreshHome: Ui.Home.RefreshHomeMixMotion, RefreshDpi: Ui.Rows.RefreshCompactArtworkDpi, UpdateInsets: Ui.Shell.UpdatePageInsets,
            UpdateCardSize: Ui.Library.UpdateLibraryCardSize, WarmPlayer: Ui.Player.ScheduleHiddenPlayerWarmup,
            ObserveScrolling: Ui.Pages.ObservePageScrolling, ScheduleGlass: Ui.Artwork.ScheduleCardGlass,
            PresentDirectly: display => Ui.PlayerControls.Expanded.PresentPlayerDirectly(display,
                Ui.DialogsView.TrackDialogVisible || Ui.Pages.Studio.TrackEditor.Dialog.IsVisible, Ui.Canvas.CanvasAmount > 0)));

    private void PrepareWindowServices()
    {
        if (!Ui.Runtime.IsolatedRun && Ui.Runtime.RegionalPlayback != null) Ui.Canvas.SubscribeCanvasNetwork();
        if (OperatingSystem.IsWindows()) Ui.Shell.UpdatePageInsets();
#if WINDOWS
        if (Ui.PlaybackState.AudioPlayer is WindowsPlayReadyAudioPlayer windows) windows.BeginProbe(Ui.Runtime.Lifetime.Token);
#endif
    }

    private void StartWindowServices()
    {
        Ui.Hooks.OnWindowReady();
        Ui.StartupView.StartupMinimumDisplay = Ui.Splash.HoldStartupSplashAsync();
        Ui.Playback.PollTimer.Start();
        Ui.Shell.ClipboardTimer?.Start();
    }
}
