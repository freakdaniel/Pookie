using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Playback;
using Pookie.App.Messages;
using Pookie.Audio;
using Pookie.App.Storage;
using Pookie.Lyrics;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifySettingsUiAsync()
    {
        var originalPlayer = _playbackState.AudioPlayer;
        var audio = new SettingsVerificationPlayer();
        try
        {
            _playback.PollTimer.Stop(); _chat.Page.Session.PollTimer.Stop();
            _settings.UpdatePreferences(p => p with { ChatBackgroundRefresh = false });
            _playbackState.AudioPlayer = audio;
            _runtime.Api.Session = new("settingsfixture", "fixture-token", "Settings fixture");
            _runtime.Api.BrowserTransport = new ContinuationFixtureTransport();
            _identity.User = new() { Id = 42, Username = "Settings fixture" };
            _identity.ProfileName.Value = _identity.User.Username; _identity.SignedIn.Value = true; _social.LikedIdsReady = true;
            await _account.ShowWorkspaceAsync();
            await VerifySettingsDraftCleanupBeforeOpeningChatsAsync();
            if (_shell.SettingsButton.ToolTip != null || TooltipHints.TextFor(_shell.SettingsButton) != "Открыть настройки · " + ShortcutBinding.Display(ShortcutBinding.All.Single(b => b.Action == ShortcutAction.Settings).Default) || _settingsView.SettingsToggles.Values.Any(control => control.ToolTip != null || TooltipHints.TextFor(control) != null) ||
                _settingsView.SettingsChoices.Values.Any(control => control.ToolTip != null || TooltipHints.TextFor(control) != null))
                throw new InvalidOperationException("Incorrect shortcut hint on the gear or unexpected tooltip on a switch/select.");
            Window.Activate();
            Window.WindowSize = WindowSize.Resizable(1000, 680, minWidth: 1000, minHeight: 680);
            await WaitForSettingsLayoutAsync(() => Window.IsActive && Math.Abs(Window.ClientSize.Width - 1000) < 1 &&
                Math.Abs(Window.ClientSize.Height - 680) < 1 && _identity.Workspace.IsHitTestVisible && _shell.SettingsButton.ActualWidth > 0);

            // Merely hovering the gear must keep the page and menus unchanged.
            var initialPage = _navigation.CurrentPage.Value;
            RouteWaveformPointer(SettingsCenter(_shell.SettingsButton));
            await Task.Delay(350, _runtime.Lifetime.Token);
            if (_navigation.CurrentPage.Value != initialPage || _shellControls.Menus.Entries.Any(menu => menu.Layer.IsOpen))
                throw new InvalidOperationException("Hovering the settings gear opened a page or popup.");
            RouteWaveformClick(SettingsCenter(_shell.SettingsButton));
            await WaitForSettingsLayoutAsync(() => _navigation.CurrentPage.Value == Page.Settings && _settingsView.SelectedSection.Value == SettingsSection.General);
            if (_shellControls.Menus.Entries.Any(menu => menu.Layer.IsOpen))
                throw new InvalidOperationException("Settings opened with a shell popup covering its page.");

            var sections = Enum.GetValues<SettingsSection>();
            if (sections.Length != 7 || _settingsView.SettingsTabs.Count != sections.Length)
                throw new InvalidOperationException("The settings page does not expose all seven sections.");
            foreach (var section in sections)
            {
                await SelectSettingsTabAsync(section);
                CheckSettingsTabBounds();
                CheckSettingsCategoryStyles();
                if (_settingsView.SettingsTabs[section].IsEnabled || _settingsView.SettingsTabs[section].StyleName != "section-button")
                    throw new InvalidOperationException("The selected settings tab lost the library section style or active state.");
                CaptureUiPreview("settings-" + section.ToString().ToLowerInvariant() + "-1000x680");
                var maximum = SmoothScroll.Maximum(_shellControls.ShellScroll);
                if (maximum > 50)
                {
                    _shellControls.ShellScroll.SetScrollOffsets(0, maximum);
                    await WaitForSettingsLayoutAsync(() => Math.Abs(_shellControls.ShellScroll.VerticalOffset - maximum) < 1);
                    await SettleSettingsPresentationAsync();
                    CaptureUiPreview("settings-" + section.ToString().ToLowerInvariant() + "-bottom-1000x680");
                }
            }
            await VerifyShortcutsAsync();
            AssertExcludedAnimationPreferenceAbsent();
            await VerifySettingsSelectAsync();
            await VerifyMaterialSwitchAsync();
            await VerifySettingsCacheChartAsync();

            await SelectSettingsTabAsync(SettingsSection.Chats);
            await WaitForSettingsLayoutAsync(() => SmoothScroll.Maximum(_shellControls.ShellScroll) > 100);
            var savedScroll = Math.Min(180, SmoothScroll.Maximum(_shellControls.ShellScroll));
            _shellControls.ShellScroll.SetScrollOffsets(0, savedScroll);
            await WaitForSettingsLayoutAsync(() => Math.Abs(_shellControls.ShellScroll.VerticalOffset - savedScroll) < 1);
            await SelectSettingsTabAsync(SettingsSection.About);
            RouteWaveformClick(SettingsCenter(_pages.BackButton));
            await WaitForSettingsLayoutAsync(() => _settingsView.SelectedSection.Value == SettingsSection.Chats &&
                _pages.PageScroll.PendingOffset == null && Math.Abs(_shellControls.ShellScroll.VerticalOffset - savedScroll) < 1);
            RouteWaveformClick(SettingsCenter(_pages.ForwardButton));
            await WaitForSettingsLayoutAsync(() => _settingsView.SelectedSection.Value == SettingsSection.About && _shellControls.ShellScroll.VerticalOffset < 1);

            await SelectSettingsTabAsync(SettingsSection.Interface);
            await SetSettingsChoiceAsync("likes", 1);
            if (_libraryView.State.LikesMode.Value != TrackViewMode.Waveform) throw new InvalidOperationException("The likes choice did not update the shared library preference.");
            RouteWaveformClick(SettingsCenter(_pages.BackButton));
            await WaitForSettingsLayoutAsync(() => _settingsView.SelectedSection.Value == SettingsSection.About);
            if (_libraryView.State.LikesMode.Value != TrackViewMode.Waveform) throw new InvalidOperationException("Back navigation restored a stale likes view preference.");
            RouteWaveformClick(SettingsCenter(_pages.ForwardButton));
            await WaitForSettingsLayoutAsync(() => _settingsView.SelectedSection.Value == SettingsSection.Interface);
            if (_libraryView.State.LikesMode.Value != TrackViewMode.Waveform || _settingsView.SettingsChoices["likes"].SelectedIndex != 1)
                throw new InvalidOperationException("Forward navigation restored a stale likes view preference.");
            await SetSettingsChoiceAsync("likes", 2);
            if (_libraryView.State.LikesMode.Value != TrackViewMode.List) throw new InvalidOperationException("The third settings choice did not select compact library rows.");
            _settings.SaveConfiguration(); await _settings.Configuration.FlushAsync();
            if (_settings.Configuration.Load().LikesView != TrackViewMode.List) throw new InvalidOperationException("The compact library preference did not persist.");
            await SetSettingsChoiceAsync("likes", 1);

            var source = new[] { SettingsFixtureTrack(101), SettingsFixtureTrack(102) };
            _queue.StartQueueContext(new("settings:playlist", "Проверка настроек", "Текущая очередь", Kind: PlaybackContextKind.Playlist), source, source[0]);
            var manual = _queue.State.Enqueue(SettingsFixtureTrack(800));
            await _playback.PlayAsync(source[0]); await _queue.QueueLoader.EnsureAheadAsync(); _queue.RefreshQueue();
            await VerifyQueueShortcutTooltipsAsync();
            var currentEntry = _queue.State.Current!.EntryId; var sourceVersion = _queue.State.SourceVersion;
            if (_queue.State.Snapshot.Recommendations.Count == 0)
                throw new InvalidOperationException("The settings fixture did not prepare recommendations to test their cancellation.");

            await SelectSettingsTabAsync(SettingsSection.Playback);
            await SetSettingsToggleAsync("restore_last_track", false);
            _settings.SaveConfiguration(); await _settings.Configuration.FlushAsync();
            var disabledRestore = _settings.Configuration.Load();
            if (disabledRestore.RestoreLastTrack || disabledRestore.LastTrack != null)
                throw new InvalidOperationException("Turning off restoration kept a stored player.");
            await SetSettingsToggleAsync("restore_last_track", true);
            if (_options.Preferences.LastTrack?.Id != source[0].Id)
                throw new InvalidOperationException("Turning on restoration did not remember the currently playing track.");
            await SetSettingsChoiceAsync("maximum_volume", 2);
            _playerControls.Volume.Value = 180;
            if (_playerControls.VolumeSlider.Maximum != 200 || _playerControls.Expanded.VolumeSlider.Maximum != 200 || Math.Abs(audio.LastVolume - 180) > .01)
                throw new InvalidOperationException("The 200% cap did not reach both sliders and the audio backend.");
            _player.ToggleMute();
            await SetSettingsChoiceAsync("maximum_volume", 1);
            _player.ToggleMute();
            if (_playerControls.Volume.Value != 150 || Math.Abs(audio.LastVolume - 150) > .01)
                throw new InvalidOperationException("Unmuting exceeded the reduced volume cap.");
            await SetSettingsChoiceAsync("maximum_volume", 0);
            if (_playerControls.Volume.Value != 100 || _playerControls.VolumeSlider.Maximum != 100 || _playerControls.Expanded.VolumeSlider.Maximum != 100)
                throw new InvalidOperationException("Lowering the cap did not clamp playback immediately.");
            _playerControls.Volume.Value = 70;
            await SetSettingsToggleAsync("auto_continue", false);
            if (_options.Preferences.AutoContinue || _queue.State.AutoContinue || _queue.State.Snapshot.Recommendations.Count != 0)
                throw new InvalidOperationException("Disabling automatic continuation did not update the actual queue policy.");
            CheckSettingsQueue();
            await SetSettingsToggleAsync("auto_continue", true);
            await _queue.QueueLoader.EnsureAheadAsync();
            if (!_queue.State.AutoContinue || _queue.State.Snapshot.Recommendations.Count == 0)
                throw new InvalidOperationException("Enabling automatic continuation did not resume recommendation prefetch.");
            CheckSettingsQueue();
            await SetSettingsToggleAsync("lyrics", false);
            if (_options.Preferences.LyricsEnabled || _playerControls.Lyrics.Request != null || _playerControls.Lyrics.Result.Status != LyricsStatus.NotFound)
                throw new InvalidOperationException("Disabling lyrics did not cancel the actual lyrics request/state.");
            await SetSettingsToggleAsync("lyrics", true);
            await SetSettingsToggleAsync("lyrics_follow", false);
            if (_options.Preferences.LyricsAutoScroll || _playerControls.Lyrics.Follow)
                throw new InvalidOperationException("Disabling lyrics following left automatic scroll enabled.");
            await SetSettingsToggleAsync("lyrics_follow", true);
            if (!_options.Preferences.LyricsAutoScroll || !_playerControls.Lyrics.Follow)
                throw new InvalidOperationException("Enabling lyrics following did not resume its actual policy.");

            await SelectSettingsTabAsync(SettingsSection.Data);
            _playback.BeginPlaybackHistory(_queue.State.Current!);
            if (!_playback.PlaybackHistory.IsPending) throw new InvalidOperationException("The fixture did not begin a fresh history occurrence.");
            await SetSettingsToggleAsync("soundcloud_history", false);
            if (_options.Preferences.SendPlaybackHistory || _playback.PlaybackHistory.IsPending)
                throw new InvalidOperationException("Disabling SoundCloud history did not seal the current occurrence.");
            await SetSettingsToggleAsync("soundcloud_history", true);
            if (!_options.Preferences.SendPlaybackHistory || _playback.PlaybackHistory.IsPending)
                throw new InvalidOperationException("Re-enabling history reopened an occurrence that had already been suppressed.");
            CheckSettingsQueue();

            // Persist nondefault values through controls, then reload from disk.
            await SetSettingsToggleAsync("soundcloud_history", false);
            await SelectSettingsTabAsync(SettingsSection.Playback);
            await SetSettingsToggleAsync("auto_continue", false);
            await SetSettingsToggleAsync("lyrics", false);
            await SelectSettingsTabAsync(SettingsSection.Shortcuts);
            await SetSettingsChoiceAsync("chat_send", 1);
            await SelectSettingsTabAsync(SettingsSection.Chats);
            await SetSettingsChoiceAsync("chat_download", 1);
            await SetSettingsToggleAsync("chat_background", false);
            await SetSettingsToggleAsync("klipy", false);
            await SelectSettingsTabAsync(SettingsSection.General);
            await SetSettingsChoiceAsync("startup", 1);
            if (!_settingsView.SettingsToggles["remember_window_size"].IsChecked)
                throw new InvalidOperationException("Window size restoration should be enabled by default.");
            await SetSettingsToggleAsync("remember_window_size", false);
            _settings.SaveConfiguration();
            await _settings.Configuration.FlushAsync();
            var saved = _settings.Configuration.Load();
            if (saved.AutoContinue || saved.LyricsEnabled || saved.SendPlaybackHistory || saved.RememberWindowSize ||
                !saved.LikesAsList || saved.StartupPage != "library" || !saved.ChatSendOnEnter || saved.ChatAutoLoad || saved.ChatBackgroundRefresh || saved.KlipyEnabled)
                throw new InvalidOperationException("The settings controls did not survive configuration save/reload.");
            CheckSettingsQueue();

            Window.WindowSize = WindowSize.Resizable(1280, 840, minWidth: 1000, minHeight: 680);
            await WaitForSettingsLayoutAsync(() => Math.Abs(Window.ClientSize.Width - 1280) < 1 && Math.Abs(Window.ClientSize.Height - 840) < 1);
            await SettleSettingsPresentationAsync();
            CheckSettingsTabBounds(); CaptureUiPreview("settings-general-1280x840");
            Console.WriteLine("UI_SETTINGS_OK: native gear/tab/toggle/select clicks, animated borderless menu, keyboard selection/dismissal, category dividers, external-link icons, seven sections at 1000x680, history section/scroll restoration, persistent likes view, real playback/lyrics/history policies, preserved current/manual entries, configuration round trip and no reduced-animation preference");

            void CheckSettingsQueue()
            {
                var state = _queue.State.Snapshot;
                if (state.Current?.EntryId != currentEntry || state.SourceVersion != sourceVersion ||
                    !state.Source.Select(entry => entry.Track.Id).SequenceEqual(source.Select(track => track.Id)) ||
                    state.ManualUpcoming.Count != 1 || state.ManualUpcoming[0].EntryId != manual.EntryId || _playbackState.CurrentTrack?.Id != source[0].Id || !_playbackState.AudioReady)
                    throw new InvalidOperationException("Changing a preference replaced the current occurrence, source or manual queue.");
            }
        }
        catch (Exception error)
        {
            VerificationFailure = error; Environment.ExitCode = 1;
            Console.Error.WriteLine("UI_SETTINGS_FAILED: " + error);
        }
        finally { _playbackState.AudioPlayer = originalPlayer; Window.Close(); }
    }

    private async Task VerifySettingsDraftCleanupBeforeOpeningChatsAsync()
    {
        _settings.SaveConfiguration();
        await _settings.Configuration.FlushAsync();
        if (_navigation.CurrentPage.Value == Page.Chats || _chat.Page.Data.AccountId != 0 || _settings.Configuration.Load().ChatBackgroundRefresh)
            throw new InvalidOperationException("Draft-cleanup fixture must start before opening Chats, with persisted background polling disabled.");
        var store = new ChatLocalStore(_runtime.DataPaths, _identity.User!.Id);
        var created = DateTimeOffset.Parse("2026-10-21T12:00:00Z");
        var pending = new ChatPending(91, "Unconfirmed fixture message", "Fixture", created, true, ["before-fixture"]);
        var unread = new ChatUnreadState("unread-fixture", created, 3);
        var state = new ChatLocalState(new() { [90] = "Persisted draft before opening Chats" }, [pending], new() { [92] = unread });

        store.Save(state);
        await _chat.Page.Composer.ClearDraftsAsync();
        AssertPreserved("Clear drafts");
        _chat.Page.Session.Reset(); // Recreate the uninitialized-account condition for the switch.
        await _chat.Page.Data.FlushAsync();
        store.Save(state);
        _settings.UpdatePreferences(p => p with { ChatSaveDrafts = false });
        await WaitForSettingsLayoutAsync(() => _chat.Page.Data.Ready && _chat.Page.Data.Pending.ContainsKey(91) && _chat.Page.Data.Drafts.Count == 0);
        await _chat.Page.Data.FlushAsync();
        AssertPreserved("Disable draft persistence");
        _settings.SaveConfiguration();
        await _settings.Configuration.FlushAsync();
        if (_settings.Configuration.Load().ChatSaveDrafts)
            throw new InvalidOperationException("Disabled draft persistence was not saved.");

        _settings.UpdatePreferences(p => p with { ChatSaveDrafts = true });
        _chat.Page.Session.Reset(); await _chat.Page.Data.FlushAsync(); store.Save(new([], []));
        Console.WriteLine("UI_SETTINGS_DRAFT_CLEANUP_OK: clear/disable before first Chats visit removes persisted drafts while preserving durable outbox/read positions with background polling disabled");

        void AssertPreserved(string action)
        {
            var saved = store.Load();
            if (_navigation.CurrentPage.Value == Page.Chats || saved.Drafts.Count != 0 || _chat.Page.Data.Drafts.Count != 0 ||
                saved.Pending.Length != 1 || saved.Pending[0].Body != pending.Body || !saved.Pending[0].Uncertain ||
                saved.Pending[0].BeforeIds?.SingleOrDefault() != "before-fixture" ||
                saved.Unread?.GetValueOrDefault(92) != unread || !_chat.Page.Data.Pending.ContainsKey(91) ||
                !_chat.Page.Data.Outgoing.ContainsKey(91) || _chat.Page.Data.Unread.States.GetValueOrDefault(92) != unread)
                throw new InvalidOperationException(action + " before opening Chats erased outbox/read positions or left saved drafts behind.");
        }
    }

    private async Task VerifyShortcutsAsync()
    {
        await SelectSettingsTabAsync(SettingsSection.Shortcuts);
        var back = ShortcutBinding.All.First(b => b.Action == ShortcutAction.Back);
        var button = _settingsView.ShortcutButtons[back];
        await RevealSettingsControlAsync(button);
        RouteWaveformClick(SettingsCenter(button));
        await WaitForSettingsLayoutAsync(() => _settingsView.Recorder.Dialog.IsOpen && _settingsView.Recorder.Dialog.Pose == 1);
        if (_settingsView.Recorder.Binding != back || _settingsView.Recorder.SaveButton.IsEnabled || !_settingsView.Recorder.Capture.IsFocused)
            throw new InvalidOperationException("Shortcut recorder opened without a focused capture surface.");
        Stroke(Key.Right, ModifierKeys.Alt);
        if (_settingsView.Recorder.Pending != "Alt+Right" || !_settingsView.Recorder.Notice.IsVisible || _settingsView.Recorder.SaveLabel.Text != "Переназначить" ||
            !_settingsView.Recorder.Dialog.IsOpen || _settingsView.Assigned(back) != "Mouse4")
            throw new InvalidOperationException("A conflicting shortcut was applied before confirmation.");
        Stroke(Key.Escape);
        await WaitForSettingsLayoutAsync(() => !_settingsView.Recorder.Dialog.IsVisible);
        if (_settingsView.Recorder.Binding != null || _settingsView.Assigned(back) != "Mouse4" || !button.IsFocused)
            throw new InvalidOperationException("Cancelling did not restore the original binding and focus.");

        // Open the actual button through Space, capture multiple modifiers and replace the preview.
        RouteSettingsKey(Key.Space);
        await WaitForSettingsLayoutAsync(() => _settingsView.Recorder.Dialog.IsOpen && _settingsView.Recorder.Dialog.Pose == 1);
        Stroke(Key.K, ModifierKeys.Control | ModifierKeys.Shift);
        Window.PerformLayout();
        CheckInputIcons(_settingsView.Recorder.Preview.Child, "Ctrl", "Shift", "K");
        CaptureUiPreview("settings-shortcut-recording");
        Stroke(Key.F8);
        if (!_settingsView.Recorder.Dialog.IsOpen || !_settingsView.Recorder.SaveButton.IsEnabled || _settingsView.Recorder.Pending != "F8" || _settingsView.Assigned(back) != "Mouse4")
            throw new InvalidOperationException("Shortcut preview failed to keep the original binding.");
        RouteWaveformClick(SettingsCenter(_settingsView.Recorder.SaveButton));
        await WaitForSettingsLayoutAsync(() => !_settingsView.Recorder.Dialog.IsVisible);
        _settings.SaveConfiguration(); await _settings.Configuration.FlushAsync();
        if (_settings.Configuration.Load().ShortcutOverrides.GetValueOrDefault(back.Id) != "F8" ||
            TooltipHints.TextFor(_pages.BackButton)?.Contains("F8") != true)
            throw new InvalidOperationException("Shortcut edit did not persist and refresh the navigation hint.");
        await SelectSettingsTabAsync(SettingsSection.About);
        Stroke(Key.F8);
        await WaitForSettingsLayoutAsync(() => _settingsView.SelectedSection.Value == SettingsSection.Shortcuts);
        await RevealSettingsControlAsync(button);
        RouteWaveformClick(SettingsCenter(button));
        Stroke(Key.Backspace);
        Stroke(Key.Enter);
        await WaitForSettingsLayoutAsync(() => !_settingsView.Recorder.Dialog.IsVisible);
        if (_settingsView.Assigned(back) != "") throw new InvalidOperationException("Clearing a shortcut fell back to its default.");

        if (OperatingSystem.IsLinux())
        {
            RouteWaveformClick(SettingsCenter(button));
            SendX11Button(SettingsCenter(_settingsView.Recorder.Capture), 8);
            await WaitForSettingsLayoutAsync(() => _settingsView.Recorder.Pending == "Mouse4" && _settingsView.Recorder.Dialog.Pose == 1);
            Window.PerformLayout();
            CheckInputIcons(_settingsView.Recorder.Preview.Child, "Mouse4");
            CaptureUiPreview("settings-shortcut-mouse");
            if (_settingsView.Assigned(back) != "" || !_settingsView.Recorder.Dialog.IsOpen) throw new InvalidOperationException("Mouse capture triggered navigation.");
            Stroke(Key.Enter);
            await WaitForSettingsLayoutAsync(() => !_settingsView.Recorder.Dialog.IsVisible && _settingsView.Assigned(back) == "Mouse4");
            await SelectSettingsTabAsync(SettingsSection.About);
            var point = SettingsCenter(_settingsView.SettingsTabs[SettingsSection.Interface]);
            SendX11Button(point, 8);
            await WaitForSettingsLayoutAsync(() => _settingsView.SelectedSection.Value == SettingsSection.Shortcuts);
            SendX11Button(point, 9);
            await WaitForSettingsLayoutAsync(() => _settingsView.SelectedSection.Value == SettingsSection.About);
        }
        else
        {
            await _settingsView.AssignShortcutAsync(back, back.Default);
            // F8 already navigated back to Shortcuts. Establish the same
            // forward history entry as the X11 mouse-button test above.
            await SelectSettingsTabAsync(SettingsSection.About);
        }

        Stroke(Key.Left, ModifierKeys.Alt);
        await WaitForSettingsLayoutAsync(() => _settingsView.SelectedSection.Value == SettingsSection.Shortcuts);
        Stroke(Key.K, OperatingSystem.IsMacOS() ? ModifierKeys.Meta : ModifierKeys.Control);
        await WaitForSettingsLayoutAsync(() => _shellControls.Searching.Value && _shell.TopSearchInput.IsFocused);
        var before = _playerControls.Volume.Value;
        Stroke(Key.M);
        Stroke(Key.Up, ModifierKeys.Control);
        if (_playerControls.Volume.Value != before) throw new InvalidOperationException("Editing search text changed volume.");
        Stroke(Key.Escape);
        Window.FocusManager.ClearFocus();
        Stroke(Key.M);
        if (_playerControls.Volume.Value != 0) throw new InvalidOperationException("Mute shortcut did not run.");
        Stroke(Key.M);
        if (_playerControls.Volume.Value != before) throw new InvalidOperationException("Unmute did not restore volume.");

        var diagnostics = ShortcutBinding.All.Single(b => b.Action == ShortcutAction.RepaintOverlay);
        var overlay = typeof(Window).GetProperty("DirtyRegionOverlayEnabled",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        bool Highlighting() => (bool)overlay.GetValue(Window)!;
        var gesture = ShortcutBinding.RepaintGesture;
        Stroke(gesture.Key, gesture.Modifiers);
        if (!Highlighting()) throw new InvalidOperationException("The default diagnostics shortcut did not enable repaint highlighting.");
        await _settingsView.AssignShortcutAsync(diagnostics, "F8");
        Stroke(gesture.Key, gesture.Modifiers);
        if (!Highlighting()) throw new InvalidOperationException("The original framework shortcut survived remapping.");
        Stroke(Key.F8);
        if (Highlighting()) throw new InvalidOperationException("The reassigned shortcut did not disable repaint highlighting.");
        await _settingsView.AssignShortcutAsync(diagnostics, "");
        Stroke(Key.F8);
        if (Highlighting()) throw new InvalidOperationException("The cleared F8 shortcut still activated.");
        Stroke(gesture.Key, gesture.Modifiers);
        if (Highlighting()) throw new InvalidOperationException("A cleared diagnostics shortcut still activated.");
        await _settingsView.AssignShortcutAsync(diagnostics, diagnostics.Default);
        _shell.OpenTopSearch();
        await WaitForSettingsLayoutAsync(() => _shell.TopSearchInput.IsFocused);
        Stroke(gesture.Key, gesture.Modifiers);
        if (!Highlighting()) throw new InvalidOperationException("The diagnostics chord was unavailable while searching.");
        Stroke(gesture.Key, gesture.Modifiers);
        _shell.CloseTopSearch(clear: true);

        static void CheckInputIcons(UIElement? view, params string[] names)
        {
            var caps = (view as StackPanel)?.Children.OfType<Border>().ToArray() ?? [];
            if (caps.Length != names.Length) throw new InvalidOperationException("Incorrect number of input keycaps.");
            for (int index = 0; index < caps.Length; index++)
                if (caps[index].Child is not StackPanel face || !face.Children.OfType<Image>().Any() ||
                    face.Children.OfType<TextBlock>().SingleOrDefault()?.Text != names[index])
                    throw new InvalidOperationException("Missing input icon or name for " + names[index]);
        }
    }

    private void Stroke(Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        var args = new KeyEventArgs(key, 0, modifiers);
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(Window).GetMethod("RaisePreviewKeyDown", flags)!.Invoke(Window, [args]);
        if (!args.Handled)
            typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowInputRouter")!.GetMethod("KeyDown")!.Invoke(null, [Window, args]);
    }

    private async Task VerifyQueueShortcutTooltipsAsync()
    {
        await WaitForSettingsLayoutAsync(() => _playerControls.PlayerVisible.Value && _shellControls.QueueButton.ActualWidth > 0 && !_lifecycle.WindowEvents.Input.OverlayActive);
        Window.FocusManager.ClearFocus();
        MoveActionPointer(new Point(2, 2));
        MoveActionPointer(SettingsCenter(_shell.SettingsButton));
        Stroke(Key.Q);
        if (!_queue.QueueOpen.Value || !_shellControls.QueueButton.IsFocused)
            throw new InvalidOperationException("Q did not open the queue with its normal focus.");
        var flashed = _shellControls.TooltipLayer.IsVisible;
        void Sample() => flashed |= _shellControls.TooltipLayer.IsVisible;
        Window.FrameRendered += Sample;
        try { await Task.Delay(MaterialTooltipLayer.HoverDelayMs + 180, _runtime.Lifetime.Token); }
        finally { Window.FrameRendered -= Sample; }
        if (flashed || _shellControls.TooltipLayer.Running || _shellControls.TooltipLayer.Preparing)
            throw new InvalidOperationException("A focused or pending tooltip survived the queue shortcut.");

        MoveActionPointer(SettingsCenter(_shellControls.QueueButton));
        await WaitForSettingsLayoutAsync(() => _shellControls.TooltipLayer.Owner == _shellControls.QueueButton && _shellControls.TooltipLayer.Reveal == 1);
        Stroke(Key.Q);
        if (_queue.QueueOpen.Value || _shellControls.TooltipLayer.IsVisible || _shellControls.TooltipLayer.Running)
            throw new InvalidOperationException("Closing the queue by shortcut left its visible tooltip behind.");
        Window.FocusManager.ClearFocus();
        _shell.SettingsButton.Focus();
        if (_shellControls.TooltipLayer.IsOpen) throw new InvalidOperationException("A subsequent programmatic focus reopened a tooltip.");
        Stroke(Key.Tab);
        _shellControls.QueueButton.Focus();
        await WaitForSettingsLayoutAsync(() => _shellControls.TooltipLayer.Owner == _shellControls.QueueButton && _shellControls.TooltipLayer.Reveal == 1);
        Window.FocusManager.ClearFocus();
        MoveActionPointer(new Point(2, 2));
    }

    private async Task SelectSettingsTabAsync(SettingsSection section)
    {
        if (_settingsView.SelectedSection.Value != section || _navigation.CurrentPage.Value != Page.Settings)
        {
            if (_settingsView.SettingsTabs[section].Bounds.Y >= 64) RouteWaveformClick(SettingsCenter(_settingsView.SettingsTabs[section]));
            else await _settingsView.ShowSettingsAsync(section);
        }
        else _shellControls.ShellScroll.SetScrollOffsets(0, 0);
        await WaitForSettingsLayoutAsync(() => _navigation.CurrentPage.Value == Page.Settings && _settingsView.SelectedSection.Value == section &&
            !_navigation.NavigationHistory[_pages.NavigationIndex].Pending && _settingsView.SettingsScroll.ActualHeight > 50);
        await SettleSettingsPresentationAsync();
    }

    private async Task SetSettingsToggleAsync(string key, bool value)
    {
        var control = _settingsView.SettingsToggles[key];
        await RevealSettingsControlAsync(control);
        if (control.IsChecked != value) RouteWaveformClick(SettingsCenter(control));
        await WaitForSettingsLayoutAsync(() => control.IsChecked == value);
    }

    private async Task SetSettingsChoiceAsync(string key, int value)
    {
        Window.Activate();await WaitForSettingsLayoutAsync(()=>Window.IsActive);
        var control = _settingsView.SettingsChoices[key];
        await RevealSettingsControlAsync(control);
        var point = SettingsCenter(control);
        MoveActionPointer(point); PressActionPointer(point, true); PressActionPointer(point, false);
        try { await WaitForSettingsLayoutAsync(() => control.IsDropDownOpen && control.MenuReveal == 1); }
        catch (Exception error)
        {
            throw new InvalidOperationException($"Settings choice {key}: open={control.IsDropDownOpen}, reveal={control.MenuReveal}, bounds={control.Bounds}, hit={Window.HitTest(SettingsCenter(control))?.GetType().Name}, focus={Window.FocusManager.FocusedElement?.GetType().Name}.", error);
        }
        RouteSettingsOptionClick(control.Menu!.Options[value]);
        await WaitForSettingsLayoutAsync(() => control.SelectedIndex == value && !control.IsDropDownOpen);
        MoveActionPointer(new Point(10, 10));
    }

    private async Task VerifySettingsSelectAsync()
    {
        await SelectSettingsTabAsync(SettingsSection.Interface);
        var select = _settingsView.SettingsChoices["likes"];
        await RevealSettingsControlAsync(select);
        if (select.BorderThickness != 0 || select.Height != 48)
            throw new InvalidOperationException("Settings select lost its filled, borderless 48px trigger.");
        var original = select.SelectedIndex;
        var point = SettingsCenter(select);
        MoveActionPointer(point); PressActionPointer(point, true); PressActionPointer(point, false);
        try { await WaitForLikedLayoutAsync(() => select.IsDropDownOpen && select.MenuReveal is > 0 and < 1); }
        catch (Exception error)
        {
            throw new InvalidOperationException($"Select reveal: open={select.IsDropDownOpen}, reveal={select.MenuReveal}, bounds={select.Bounds}, hit={Window.HitTest(SettingsCenter(select))?.GetType().Name}, menu={select.Menu?.Bounds}, active={Window.IsActive}.", error);
        }
        if (!select.IsDropDownOpen || select.MenuReveal <= 0 || select.MenuReveal >= 1)
            throw new InvalidOperationException("Select opening skipped its intermediate animation frames.");
        CaptureUiPreview("settings-select-opening", select.Menu);
        await WaitForSettingsLayoutAsync(() => select.MenuReveal == 1 && select.Menu!.ActualHeight > 0);
        var menu = select.Menu!;
        if (menu.Card.BorderThickness != 0 || menu.Options.Any(option => option.Height != 48) ||
            menu.Bounds.Right > Window.ClientSize.Width + 1 || menu.Bounds.Bottom > Window.ClientSize.Height + 1)
            throw new InvalidOperationException("Settings menu is outlined, cramped or outside the window.");
        if (menu.Options[0].Bounds.X - menu.Bounds.X < 7 || menu.Options[1].Bounds.Y - menu.Options[0].Bounds.Bottom < 3 ||
            menu.Bounds.Right - menu.Options[0].Bounds.Right < 7)
            throw new InvalidOperationException("Settings dropdown rows lost their insets or spacing.");
        CaptureUiPreview("settings-select-open", menu);
        RouteWaveformPointer(new Point(10, 10));
        RouteSettingsKey(Key.Escape);
        await WaitForSettingsLayoutAsync(() => !select.IsDropDownOpen);
        if (select.SelectedIndex != original)
            throw new InvalidOperationException("Dismissing the menu changed its selection.");
        await WaitForSettingsLayoutAsync(() => select.Background == GlassSheen.LightControlTint(TrackButtons.GlassSurface));
        if (!select.IsFocused || KeyboardFocusFeedback.IsVisible(select))
            throw new InvalidOperationException("Pointer-opened select retained a focus tint after Escape.");
        select.Focus(); RouteSettingsKey(Key.Down);
        await WaitForSettingsLayoutAsync(() => select.IsDropDownOpen && select.MenuReveal == 1);
        RouteSettingsKey(Key.End); RouteSettingsKey(Key.Enter);
        await WaitForSettingsLayoutAsync(() => !select.IsDropDownOpen && select.SelectedIndex == menu.Options.Count - 1);
        if (!KeyboardFocusFeedback.IsVisible(select))
            throw new InvalidOperationException("Keyboard selection lost its visible focus cue.");
        await SetSettingsChoiceAsync("likes", original);
        await WaitForSettingsLayoutAsync(() => select.Background == GlassSheen.LightControlTint(TrackButtons.GlassSurface));
        if (KeyboardFocusFeedback.IsVisible(select))
            throw new InvalidOperationException("Mouse selection retained the select's keyboard focus tint.");
        CaptureUiPreview("settings-select-after-pointer-selection");
        RouteWaveformClick(SettingsCenter(select));
        await WaitForSettingsLayoutAsync(() => select.IsDropDownOpen && select.MenuReveal == 1);
        RouteWaveformClick(new Point(10, 80));
        await WaitForSettingsLayoutAsync(() => !select.IsDropDownOpen);
        RouteWaveformPointer(new Point(10, 10));
        await WaitForSettingsLayoutAsync(() => select.Background == GlassSheen.LightControlTint(TrackButtons.GlassSurface));
        foreach (var keyboard in new[] { false, true })
        {
            if (keyboard) { select.Focus(); RouteSettingsKey(Key.Down); }
            else RouteWaveformClick(SettingsCenter(select));
            await WaitForSettingsLayoutAsync(() => select.IsDropDownOpen && select.MenuReveal == 1);
            RouteWaveformClick(SettingsCenter(select));
            RouteWaveformPointer(new Point(10, 10));
            await WaitForSettingsLayoutAsync(() => !select.IsDropDownOpen && select.Background == GlassSheen.LightControlTint(TrackButtons.GlassSurface));
            if (!select.IsFocused || KeyboardFocusFeedback.IsVisible(select))
                throw new InvalidOperationException("Clicking the select trigger to dismiss its popup retained the focus tint.");
        }
    }

    private void RouteSettingsKey(Key key)
    {
        var router = typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowInputRouter")!;
        foreach (var method in new[] { "KeyDown", "KeyUp" })
            router.GetMethod(method, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!
                .Invoke(null, [Window, new KeyEventArgs(key, 0)]);
    }

    private async Task VerifyMaterialSwitchAsync()
    {
        await SelectSettingsTabAsync(SettingsSection.Interface);
        var control = _settingsView.SettingsToggles["smooth_scroll"];
        await RevealSettingsControlAsync(control);
        var visual = VisualTree.Find(control, element => element is MaterialSwitchVisual) as MaterialSwitchVisual ??
            throw new InvalidOperationException("The native switch does not use its Material visual template.");
        var original = control.IsChecked;
        await WaitForSettingsLayoutAsync(() => !visual.Animating);
        if (control.Height != 40 || visual.TrackBounds.Width != 40 || visual.TrackBounds.Height != 24 ||
            visual.HandleSize != (original ? 18 : 12))
            throw new InvalidOperationException("Material switch lost its touch target, track or handle geometry.");

        var samples = new List<double>();
        void Sample() => samples.Add(visual.SelectionPosition);
        Window.FrameRendered += Sample;
        try
        {
            RouteWaveformClick(SettingsCenter(control));
            await Task.Delay(65, _runtime.Lifetime.Token);
            if (control.IsChecked == original || visual.SelectionPosition <= 0 || visual.SelectionPosition >= 1)
                throw new InvalidOperationException("The switch did not animate its selection travel.");
            CaptureUiPreview("settings-switch-motion");
            await WaitForSettingsLayoutAsync(() => !visual.Animating);
            if (samples.Count(value => value > 0 && value < 1) < 3 || visual.HandleSize != (control.IsChecked ? 18 : 12))
                throw new InvalidOperationException("Switch motion skipped intermediate frames or its handle size.");
            RouteWaveformPointer(new Point(10, 10));
            await WaitForSettingsLayoutAsync(() => !visual.Animating && visual.StateOpacity == 0);
            if (!control.IsFocused || KeyboardFocusFeedback.IsVisible(control))
                throw new InvalidOperationException("A pointer-clicked switch retained its focus halo after the pointer left.");
            CaptureUiPreview("settings-switch-compact-idle");
            RouteWaveformPointer(SettingsCenter(control));
            await WaitForSettingsLayoutAsync(() => !visual.Animating && visual.StateOpacity == .08);
            RouteWaveformPointer(new Point(10, 10));
            await WaitForSettingsLayoutAsync(() => !visual.Animating && visual.StateOpacity == 0);

            var router = typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowInputRouter")!;
            var click = router.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Single(method => method.Name == "MouseButton" && method.GetParameters().Length == 10);
            click.Invoke(null, [Window, SettingsCenter(control), new Point(0, 0), MouseButton.Left, true, true, false, false, 1, ModifierKeys.None]);
            await WaitForSettingsLayoutAsync(() => visual.HandleSize == 21);
            CaptureUiPreview("settings-switch-pressed");
            RouteWaveformPointer(new Point(10, 10));
            click.Invoke(null, [Window, new Point(10, 10), new Point(0, 0), MouseButton.Left, false, false, false, false, 1, ModifierKeys.None]);
            await WaitForSettingsLayoutAsync(() => !visual.Animating);
            if (control.IsChecked == original) throw new InvalidOperationException("Releasing outside the switch committed a cancelled press.");

            control.Focus(); RouteSettingsKey(Key.Space);
            await WaitForSettingsLayoutAsync(() => !visual.Animating && control.IsChecked == original);
            if (visual.StateOpacity != .12 || !KeyboardFocusFeedback.IsVisible(control))
                throw new InvalidOperationException("Keyboard toggling lost its visible switch focus cue.");
            control.IsEnabled = false;
            RouteSettingsKey(Key.Space); RouteWaveformClick(SettingsCenter(control));
            if (control.IsChecked != original || visual.Animating)
                throw new InvalidOperationException("The disabled switch accepted input or kept animating.");
            control.IsEnabled = true;
            await WaitForSettingsLayoutAsync(() => !visual.Animating);
            Console.WriteLine("UI_SETTINGS_MATERIAL_SWITCH_OK: native template, compact 40x24 track, 40px target, 12/18/21px handle, intermediate frames, cancelled press, pointer/keyboard focus distinction and disabled input");
        }
        finally { Window.FrameRendered -= Sample; control.IsEnabled = true; control.IsChecked = original; }
    }

    private async Task VerifySettingsCacheChartAsync()
    {
        await SelectSettingsTabAsync(SettingsSection.Data);
        var directories = new[] { _runtime.DataPaths.Images, _runtime.DataPaths.Waveforms, Path.Combine(_runtime.DataPaths.Cache, "Lyrics") };
        var sizes = new[] { 6 * 1024 * 1024, 3 * 1024 * 1024, 1024 * 1024 };
        for (var index = 0; index < directories.Length; index++)
        {
            Directory.CreateDirectory(directories[index]);
            using var file = File.Create(Path.Combine(directories[index], "settings-chart-fixture.bin"));
            file.SetLength(sizes[index]);
        }
        var expected = await new CacheMaintenance(_runtime.DataPaths).InspectAsync(_runtime.Lifetime.Token);
        _settingsView.RefreshSettingsData();
        var view = _settingsView.SettingsCacheUsage; var chart = view.Chart;
        await WaitForSettingsLayoutAsync(() => view.Usage == expected && !chart.Animating);
        var actual = new[] { expected.ImagesBytes, expected.WaveformsBytes, expected.LyricsBytes };
        if (view.TotalText != CacheUsageView.FormatBytes(expected.TotalBytes) ||
            chart.Fractions.Where((value, index) => Math.Abs(value - actual[index] / (double)expected.TotalBytes) > .00001).Any() ||
            view.Amounts.Where((value, index) => value.Text != CacheUsageView.FormatBytes(actual[index])).Any())
            throw new InvalidOperationException("The cache chart does not represent real per-category disk usage.");
        var legendCenter = (view.Title.Bounds.Y + view.Legends[0].Bounds.Bottom) / 2;
        if (Math.Abs(legendCenter - (chart.Bounds.Y + chart.ActualHeight / 2)) > 2)
            throw new InvalidOperationException("Cache title and legend are not centered beside the chart.");
        if (Math.Abs(view.Title.Bounds.X - view.Legends[0].Bounds.X) > .5 ||
            Math.Abs(view.Legends[0].Label.Bounds.X - view.Title.Bounds.X - 14) > .5 ||
            view.Legends.Where((legend, index) => Math.Abs(legend.Label.Bounds.X - view.Amounts[index].Bounds.X) > .5).Any())
            throw new InvalidOperationException("Cache legend dots do not align with the heading, or values lost their label alignment.");
        if (VisualTree.Find(_settingsView.SettingsScroll.Content, element => element is TextBlock { Text: "Кэш" }) != null)
            throw new InvalidOperationException("The cache card retained its duplicate section heading.");
        CaptureUiPreview("settings-data-chart");
        var angle = -Math.PI / 2 + chart.Fractions[0] * Math.PI;
        var samples = new List<double>();
        void Sample() => samples.Add(chart.Highlights[0]);
        Window.FrameRendered += Sample;
        try
        {
            MoveActionPointer(new Point(chart.Bounds.X + 84 + Math.Cos(angle) * 70, chart.Bounds.Y + 84 + Math.Sin(angle) * 70));
            await Task.Delay(45, _runtime.Lifetime.Token);
            if (chart.Highlights[0] <= 0 || chart.Highlights[0] >= 1 || view.Legends[0].Highlight != chart.Highlights[0])
                throw new InvalidOperationException("The cache chart/legend hover snapped instead of animating together.");
            CaptureUiPreview("settings-data-chart-hover-motion");
            await WaitForSettingsLayoutAsync(() => chart.HoveredCategory == 0 && !chart.Animating &&
                view.TotalText == CacheUsageView.FormatBytes(expected.ImagesBytes));
            if (samples.Count(value => value > 0 && value < 1) < 3)
                throw new InvalidOperationException("The cache hover skipped its intermediate frames.");
            CaptureUiPreview("settings-data-chart-hover");

            var previous = chart.Highlights[0];
            MoveActionPointer(SettingsCenter(view.Legends[1]));
            if (chart.Highlights[0] != previous)
                throw new InvalidOperationException("Switching cache categories reset an in-progress hover transition.");
            await Task.Delay(45, _runtime.Lifetime.Token);
            if (chart.Highlights[0] <= 0 || chart.Highlights[0] >= 1 || chart.Highlights[1] <= 0 || chart.Highlights[1] >= 1)
                throw new InvalidOperationException("Cache categories did not crossfade during a pointer transition.");
            await WaitForSettingsLayoutAsync(() => chart.HoveredCategory == 1 && !chart.Animating &&
                view.TotalText == CacheUsageView.FormatBytes(expected.WaveformsBytes));
            CaptureUiPreview("settings-data-legend-hover");
            MoveActionPointer(new Point(10, 10));
            await Task.Delay(45, _runtime.Lifetime.Token);
            if (chart.Highlights[1] <= 0 || chart.Highlights[1] >= 1)
                throw new InvalidOperationException("Cache highlight removal snapped instead of fading.");
            await WaitForSettingsLayoutAsync(() => !chart.Animating && chart.Highlights.All(value => value == 0) &&
                view.TotalText == CacheUsageView.FormatBytes(expected.TotalBytes));
        }
        finally { Window.FrameRendered -= Sample; }
        await new CacheMaintenance(_runtime.DataPaths).ClearAsync(_runtime.Lifetime.Token);
        _settingsView.RefreshSettingsData();
        await WaitForSettingsLayoutAsync(() => view.Usage?.TotalBytes == 0 && !chart.Animating);
        if (chart.Fractions.Any(value => value != 0) || view.TotalText != "0 Б")
            throw new InvalidOperationException("The empty cache retained nonzero chart data after clearing.");
        CaptureUiPreview("settings-data-chart-empty");
        Console.WriteLine("UI_SETTINGS_CACHE_CHART_OK: real file sizes, aligned title/legend/values, single heading, animated chart and legend hover/crossfade/dismissal, empty state after clearing");
    }

    private void RouteSettingsOptionClick(Button option)
    {
        // Native dropdowns live on a separate OS surface while retaining owner-relative bounds.
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var surface = Window;
        for (var ancestor = option.Parent; ancestor != null; ancestor = ancestor.Parent)
            if (ancestor.GetType().GetProperty("HostSurface", flags)?.GetValue(ancestor) is Window native)
            { surface = native; break; }
        var map = typeof(Window).GetMethod("SurfacePointToVisualTree", flags)!;
        var origin = (Point)map.Invoke(surface, [new Point(0, 0)])!;
        var unit = (Point)map.Invoke(surface, [new Point(1, 1)])!;
        var center = SettingsCenter(option);
        var point = new Point((center.X - origin.X) / (unit.X - origin.X), (center.Y - origin.Y) / (unit.Y - origin.Y));
        var router = typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowInputRouter")!;
        var click = router.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Single(method => method.Name == "MouseButton" && method.GetParameters().Length == 10);
        click.Invoke(null, [surface, point, new Point(0, 0), MouseButton.Left, true, true, false, false, 1, ModifierKeys.None]);
        click.Invoke(null, [surface, point, new Point(0, 0), MouseButton.Left, false, false, false, false, 1, ModifierKeys.None]);
    }

    private void CheckSettingsCategoryStyles()
    {
        var body = (Grid)_settingsView.SettingsScroll.Content!;
        foreach (var pageContent in body.Children.OfType<StackPanel>().Where(content => content.IsVisible))
            foreach (var group in pageContent.Children.OfType<StackPanel>())
            {
                var rows = ((StackPanel)group.Children[1]).Children.OfType<Border>().ToArray();
                if (rows.Length == 0) continue;
                if (rows[^1].BorderThickness != 0 || rows[^1].NonUniformBorderThickness != Thickness.Zero ||
                    rows.Take(rows.Length - 1).Any(row => row.NonUniformBorderThickness.Bottom != 1))
                    throw new InvalidOperationException("Settings category lost its internal dividers or retained a trailing divider.");
            }
        if (_settingsView.SelectedSection.Value != SettingsSection.About) return;
        var links = _settingsView.SettingsActions.Select(action => action.Button).Where(button => button.Content is StackPanel).ToArray();
        if (links.Length != 3 || links.Any(button => button.StyleName != TrackButtons.Glass || button.Height != 40 || button.CornerRadius != 20 ||
            Math.Abs(((StackPanel)button.Content!).Children.OfType<Image>().Single().ActualWidth - 18) > 1 / Window.DpiScale))
            throw new InvalidOperationException("About links lost their external-link glyph or glass button styling.");
    }

    private async Task RevealSettingsControlAsync(FrameworkElement control)
    {
        await WaitForSettingsLayoutAsync(() => control.ActualHeight > 0);
        await WaitForSettingsLayoutAsync(() =>
        {
            var top = Math.Max(ShellHeader.HeaderHeight, _settingsView.SettingsScroll.Bounds.Y);
            var bottom = Math.Min(_shellControls.ShellScroll.Bounds.Bottom, _settingsView.SettingsScroll.Bounds.Bottom);
            if (control.Bounds.Y >= top - 1 && control.Bounds.Bottom <= bottom + 1) return true;
            // The outer heading collapses before the inner settings list scrolls.
            // Read the new bounds after each arrange rather than assuming one offset moves both.
            var offset = _shellControls.ShellScroll.VerticalOffset + control.Bounds.Y - ShellHeader.HeaderHeight - 24;
            _shellControls.ShellScroll.SetScrollOffsets(0, Math.Clamp(offset, 0, SmoothScroll.Maximum(_shellControls.ShellScroll)));
            return false;
        });
    }

    private void CheckSettingsTabBounds()
    {
        var tabs = _settingsView.SettingsTabs.Values.OrderBy(tab => tab.Bounds.X).ToArray();
        for (var index = 0; index < tabs.Length; index++)
        {
            var tab = tabs[index];
            var active = ReferenceEquals(tab, _settingsView.SettingsTabs[_settingsView.SelectedSection.Value]);
            var content = (StackPanel)tab.Content!;
            var underline = content.Children.OfType<Border>().Single();
            var label = (TextBlock)VisualTree.Find(content, element => element is TextBlock)!;
            if (Math.Abs(underline.Opacity - (active ? 1 : 0)) > .001 || active && label.Foreground != Color.White)
                throw new InvalidOperationException("Settings underline/label did not settle on the selected tab.");
            if (!tab.IsVisible || tab.ActualWidth <= 0 || tab.ActualHeight <= 0 || tab.Bounds.X < 0 ||
                tab.Bounds.Right > Window.ClientSize.Width + 1 || tab.Bounds.Bottom > _settingsView.SettingsScroll.Bounds.Y + 1 ||
                index > 0 && (tab.Bounds.X < tabs[index - 1].Bounds.Right || Math.Abs(tab.Bounds.Y - tabs[0].Bounds.Y) > 1))
                throw new InvalidOperationException("A settings tab is clipped, overlapping or inaccessible at the current window size.");
        }
    }

    private void AssertExcludedAnimationPreferenceAbsent()
    {
        if (typeof(AppConfiguration).GetProperties().Any(property => property.Name is "ReduceMotion" or "ReducedMotion" or "ReduceAnimations") ||
            _settingsView.SettingsToggles.Keys.Any(key => key is "reduce_motion" or "reduced_motion" or "reduce_animations"))
            throw new InvalidOperationException("The excluded reduced-animation preference was added.");
        var forbidden = new[] { "Уменьшение анимаций", "Уменьшать анимации", "Уменьшить анимации", "Reduced motion" };
        if (VisualTree.Find(Window.Content, element => element is TextBlock text &&
            forbidden.Any(value => text.Text.Contains(value, StringComparison.OrdinalIgnoreCase))) != null)
            throw new InvalidOperationException("The settings page exposes the excluded reduced-animation option.");
    }

    private async Task SettleSettingsPresentationAsync()
    {
        await Task.Delay(250, _runtime.Lifetime.Token);
        await WaitForSettingsLayoutAsync(() => !_shellControls.ContentFrame.IsArrangeDirty &&
            Math.Abs(_shellControls.ContentFrame.ActualWidth - Math.Min(1440, Window.ClientSize.Width)) < 1 &&
            _settingsView.SettingsTabs.All(pair => Math.Abs(((StackPanel)pair.Value.Content!).Children.OfType<Border>().Single().Opacity -
                (pair.Key == _settingsView.SelectedSection.Value ? 1 : 0)) < .001));
    }

    private async Task WaitForSettingsLayoutAsync(Func<bool> ready)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            Window.PerformLayout();
            if (ready() && (_navigation.CurrentPage.Value != Page.Settings || !_settingsView.SettingsScroll.IsArrangeDirty) && !_identity.Workspace.IsArrangeDirty)
            { await WaitForLoginFrameAsync(); return; }
            await Task.Delay(50, _runtime.Lifetime.Token);
        }
        throw new InvalidOperationException($"Settings layout did not settle: page={_navigation.CurrentPage.Value}, section={_settingsView.SelectedSection.Value}, scroll={_shellControls.ShellScroll.VerticalOffset}, viewport={_settingsView.SettingsScroll.Bounds}, window={Window.ClientSize}, active={Window.IsActive}.");
    }

    private static Point SettingsCenter(FrameworkElement element) => new(element.Bounds.X + element.ActualWidth / 2, element.Bounds.Y + element.ActualHeight / 2);
    private static SoundCloudTrack SettingsFixtureTrack(long id) => new() { Id = id, Title = "Настройки · трек " + id,
        Duration = 12000, User = new() { Id = id, Username = "Fixture artist" } };

    private sealed class SettingsVerificationPlayer : IAudioPlayer
    {
        public Task PlayAsync(AudioSource source, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SeekAsync(double seconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public AudioState Poll() => new(0, 12, true, false, false);
        public void Pause(bool paused) { }
        internal double LastVolume { get; private set; }
        public void Volume(double percent) => LastVolume = percent;
        public void Stop() { }
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
