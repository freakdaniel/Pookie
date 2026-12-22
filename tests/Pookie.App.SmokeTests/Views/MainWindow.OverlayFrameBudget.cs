using System.Diagnostics;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyOverlayFrameBudgetAsync(LibraryItem playlist, SoundCloudTrack track, bool livePlayback = false)
    {
        if (!livePlayback) await _library.OpenLibraryItemAsync(playlist);
        var startPosition = _playerControls.Progress.Value;
        await WaitForLikedLayoutAsync(() => _collection.CollectionShare.ActualWidth > 0 &&
            _rowState.CompactTrackRows.Any(row => row.CollectionRow && row.Track?.Id == track.Id && row.Root.ActualWidth > 200));
        await Task.Delay(300, _runtime.Lifetime.Token);
        var collectionRow = _rowState.CompactTrackRows.First(row => row.CollectionRow && row.Track?.Id == track.Id && row.Root.ActualWidth > 200);

        await MeasureShareAsync("playlist-header", () => RouteWaveformClick(SettingsCenter(_collection.CollectionShare)), trackExpected: false);
        await MeasurePickerAsync("playlist-row", collectionRow);

        if (livePlayback)
        {
            await _track.Details.OpenAsync(track);
            await WaitForLikedLayoutAsync(() => _track.Details.State?.Track.Id == track.Id && _shellControls.ShellPageScroll.IsReady);
            await MeasureShareAsync("track", () => _dialogsView.ShareDialog.OpenTrack(track));
            await MeasurePickerDialogAsync("track", () => _runtime.Run(() => _dialogs.OpenPlaylistPickerAsync(track)));
        }
        else
        {
            _queue.SetQueue(track);
            _playback.PresentPlayerTrack(track, _playbackState.Controller.Stop(), prepareAudio: false);
        }
        _playerControls.Expanded.SetOpen(true);
        await WaitForLikedLayoutAsync(() => _playerControls.Expanded.Host.IsVisible && !_playerControls.Expanded.Animation.IsRunning);
        var transport = (UIElement)((Grid)_playerControls.Expanded.Cover.Child!).Children[1];
        MoveActionPointer(SettingsCenter(_playerControls.Expanded.Cover));
        await WaitForLikedLayoutAsync(() => transport.Opacity > .99);
        await MeasureShareAsync("expanded-player", () => RouteWaveformClick(SettingsCenter(_dialogs.ExpandedShareButton)));

        _playerControls.Expanded.TogglePanel(PlayerPanel.Queue);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.PanelAnimation.IsRunning && _playerControls.Expanded.Queue.Rows.Values.Any(VisibleCurrentRow));
        await MeasurePickerAsync("expanded-queue", _playerControls.Expanded.Queue.Rows.Values.First(VisibleCurrentRow));
        if (!_playerControls.Expanded.Host.IsVisible || _playbackState.CurrentTrack?.Id != track.Id)
            throw new InvalidOperationException("A dialog dismissed the expanded player or replaced its track.");
        if (livePlayback && _playerControls.Progress.Value <= startPosition)
            throw new InvalidOperationException("Playback did not advance across overlays.");
        Console.WriteLine("OVERLAY_CONTEXTS_OK: both shared overlays, playlist and expanded player entry points");

        bool VisibleCurrentRow(CompactTrackRow row) => row.Track?.Id == track.Id && row.Root.IsVisible &&
            row.Root.FindVisualRoot() == Window && _playerControls.Expanded.Queue.Scroll.Bounds.Contains(row.Cover.Bounds.Center);

        async Task MeasureShareAsync(string source, Action open, bool trackExpected = true)
        {
            await MeasureAsync($"{source}/share-open", open,
                () => _dialogsView.ShareDialog.Dialog.IsOpen && !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Animating);
            if (trackExpected ? _dialogsView.ShareDialog.Target?.Track?.Id != track.Id : _dialogsView.ShareDialog.Target?.Playlist?.Id != playlist.Playlist?.Id)
                throw new InvalidOperationException("Share opened for the wrong item.");
            await MeasureAsync($"{source}/share-message", () => _dialogsView.ShareDialog.SelectTab(1),
                () => !_dialogsView.ShareDialog.Content.Resizing && !_dialogsView.ShareDialog.Pages.Animating);
            await MeasureAsync($"{source}/share-close", () => _dialogsView.ShareDialog.Close(), () => !_dialogsView.ShareDialog.Dialog.IsVisible);
        }

        async Task MeasurePickerAsync(string source, CompactTrackRow row)
        {
            RouteContextRightClick(row.Cover.Bounds.Center);
            var menu = PopupAppearance.MenuFor(row.Root);
            await WaitForLikedLayoutAsync(() => menu.IsOpen && menu.Reveal == 1);
            var add = menu.Buttons.Single(button => button.Command?.Id == "pookie.queue.playlist");
            await MeasurePickerDialogAsync(source, () => RouteWaveformClick(SettingsCenter(add)));
        }

        async Task MeasurePickerDialogAsync(string source, Action open)
        {
            await MeasureAsync($"{source}/picker-open", open,
                () => _dialogsView.PlaylistDialog.IsOpen && !_dialogsView.PlaylistDialog.Running && !_dialogs.PlaylistDialogContent.Animating &&
                    !_dialogs.PlaylistDialogContent.Resizing && !_dialogs.PlaylistPickerLoading.Skeleton.IsVisible);
            if (_dialogs.PlaylistPickerTarget?.Id != track.Id) throw new InvalidOperationException("Picker opened for the wrong track.");
            await MeasureAsync($"{source}/picker-create", () => _dialogs.ShowPlaylistCreation(true),
                () => !_dialogs.PlaylistDialogContent.Resizing && !_dialogs.PlaylistDialogPages.Animating);
            await MeasureAsync($"{source}/picker-close", _dialogs.ClosePlaylistPicker, () => !_dialogsView.PlaylistDialog.IsVisible);
        }

        async Task MeasureAsync(string name, Action start, Func<bool> complete)
        {
            var intervals = new List<double>();
            var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var previous = Stopwatch.GetTimestamp();
            void Presented()
            {
                if (settled.Task.IsCompleted) return;
                var now = Stopwatch.GetTimestamp();
                intervals.Add(Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
                previous = now;
                if (complete()) settled.TrySetResult();
            }
            WindowPresentation.FramePresented(Window) += Presented;
            double input;
            try
            {
                start(); input = Stopwatch.GetElapsedTime(previous).TotalMilliseconds;
                await settled.Task.WaitAsync(TimeSpan.FromSeconds(5), _runtime.Lifetime.Token);
            }
            finally { WindowPresentation.FramePresented(Window) -= Presented; }
            if (livePlayback && (!_playbackState.AudioReady || !_playbackState.IsPlaying.Value || _playbackState.CurrentTrack?.Id != track.Id))
                throw new InvalidOperationException($"Playback interrupted during {name}.");
            if (intervals.Count < 3) throw new InvalidOperationException($"{name} skipped its animated frames.");
            var first = intervals[0];
            intervals.Sort();
            Console.WriteLine($"OVERLAY_FRAME_BUDGET {name} frames={intervals.Count} input={input:F2} first={first:F2} p95={intervals[(int)Math.Ceiling(intervals.Count * .95) - 1]:F2} max={intervals[^1]:F2} over10={intervals.Count(gap => gap > 10)}");
        }
    }
}
