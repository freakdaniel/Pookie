using Pookie.App.Playback;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private WindowEventController CreateWindowEvents() => new(Window,
        new(page, chats, trackDetails, lyricPanel, fullPlayer, timeline, menus, sharing, playlistEditor, smoothScrolls),
        new(Recorder: shortcutRecorder, Assigned: Assigned, Refreshers: shortcutRefreshers, Execute: ExecuteShortcut,
            SettingsSection: settingsSection,
            Blocked: () => disposed || !CanUseWorkspace || startupSplash.IsVisible || settingsBusy || confirmingShortcut,
            Widevine: widevineSetup == null ? null : widevineDialog, Login: embeddedLoginDialog,
            Playlist: playlistDialog, PickerClosing: () => playlistPickerClosing, PickerOpen: playlistPickerOpen,
            ClosePicker: ClosePlaylistPicker, Searching: searching, CloseSearch: () => CloseTopSearch(clear: true)),
        new(Run: Run, Disposed: () => disposed, Close: Dispose, Prepare: PrepareWindowServices,
            StartMedia: () => { if (enableSystemMedia && player != null) Run(InitializeSystemMediaAsync); },
            Start: StartWindowServices, Initialize: startup.StartAsync, RefreshPage: RefreshVisibleDataAsync, RefreshCanvas: RefreshCanvas,
            RefreshHome: RefreshHomeMixMotion, RefreshDpi: RefreshCompactArtworkDpi, UpdateInsets: UpdatePageInsets,
            UpdateCardSize: UpdateLibraryCardSize, WarmPlayer: ScheduleHiddenPlayerWarmup,
            ObserveScrolling: ObservePageScrolling, ScheduleGlass: ScheduleCardGlass,
            PresentDirectly: display => fullPlayer.PresentPlayerDirectly(display, TrackDialogVisible, canvasAmount > 0)));

    private void PrepareWindowServices()
    {
        if (!isolatedRun && regionalPlayback != null) SubscribeCanvasNetwork();
        if (OperatingSystem.IsWindows()) UpdatePageInsets();
#if WINDOWS
        if (player is WindowsPlayReadyAudioPlayer windows) windows.BeginProbe(lifetime.Token);
#endif
    }

    private void StartWindowServices()
    {
        OnWindowReady();
        startupMinimumDisplay = HoldStartupSplashAsync();
        timer.Start();
        clipboardTimer?.Start();
    }
}
