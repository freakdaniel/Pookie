using System.Diagnostics;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyOverlayFrameBudgetAsync(LibraryItem playlist, SoundCloudTrack track, bool livePlayback = false)
    {
        if (!livePlayback) await OpenLibraryItemAsync(playlist);
        var startPosition = progress.Value;
        await WaitForLikedLayoutAsync(() => collectionShare.ActualWidth > 0 &&
            compactTrackRows.Any(row => row.CollectionRow && row.Track?.Id == track.Id && row.Root.ActualWidth > 200));
        await Task.Delay(300, lifetime.Token);
        var collectionRow = compactTrackRows.First(row => row.CollectionRow && row.Track?.Id == track.Id && row.Root.ActualWidth > 200);

        await MeasureShareAsync("playlist-header", () => RouteWaveformClick(SettingsCenter(collectionShare)), trackExpected: false);
        await MeasurePickerAsync("playlist-row", collectionRow);

        if (livePlayback)
        {
            await trackDetails.OpenAsync(track);
            await WaitForLikedLayoutAsync(() => trackDetails.State?.Track.Id == track.Id && shellPageScroll.IsReady);
            await MeasureShareAsync("track", () => sharing.OpenTrack(track));
            await MeasurePickerDialogAsync("track", () => Run(() => OpenPlaylistPickerAsync(track)));
        }
        else
        {
            SetQueue(track);
            PresentPlayerTrack(track, playbackController.Stop(), prepareAudio: false);
        }
        fullPlayer.SetOpen(true);
        await WaitForLikedLayoutAsync(() => fullPlayer.Host.IsVisible && !fullPlayer.Animation.IsRunning);
        var transport = (UIElement)((Grid)fullPlayer.Cover.Child!).Children[1];
        MoveActionPointer(SettingsCenter(fullPlayer.Cover));
        await WaitForLikedLayoutAsync(() => transport.Opacity > .99);
        await MeasureShareAsync("expanded-player", () => RouteWaveformClick(SettingsCenter(expandedShareButton)));

        fullPlayer.TogglePanel(PlayerPanel.Queue);
        await WaitForLikedLayoutAsync(() => !fullPlayer.PanelAnimation.IsRunning && fullPlayer.Queue.Rows.Values.Any(VisibleCurrentRow));
        await MeasurePickerAsync("expanded-queue", fullPlayer.Queue.Rows.Values.First(VisibleCurrentRow));
        if (!fullPlayer.Host.IsVisible || current?.Id != track.Id)
            throw new InvalidOperationException("A dialog dismissed the expanded player or replaced its track.");
        if (livePlayback && progress.Value <= startPosition)
            throw new InvalidOperationException("Playback did not advance across overlays.");
        Console.WriteLine("OVERLAY_CONTEXTS_OK: both shared overlays, playlist and expanded player entry points");

        bool VisibleCurrentRow(CompactTrackRow row) => row.Track?.Id == track.Id && row.Root.IsVisible &&
            row.Root.FindVisualRoot() == Window && fullPlayer.Queue.Scroll.Bounds.Contains(row.Cover.Bounds.Center);

        async Task MeasureShareAsync(string source, Action open, bool trackExpected = true)
        {
            await MeasureAsync($"{source}/share-open", open,
                () => sharing.Dialog.IsOpen && !sharing.Dialog.Running && !sharing.Content.Animating);
            if (trackExpected ? sharing.Target?.Track?.Id != track.Id : sharing.Target?.Playlist?.Id != playlist.Playlist?.Id)
                throw new InvalidOperationException("Share opened for the wrong item.");
            await MeasureAsync($"{source}/share-message", () => sharing.SelectTab(1),
                () => !sharing.Content.Resizing && !sharing.Pages.Animating);
            await MeasureAsync($"{source}/share-close", () => sharing.Close(), () => !sharing.Dialog.IsVisible);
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
                () => playlistDialog.IsOpen && !playlistDialog.Running && !playlistDialogContent.Animating &&
                    !playlistDialogContent.Resizing && !playlistPickerLoading.Skeleton.IsVisible);
            if (playlistPickerTarget?.Id != track.Id) throw new InvalidOperationException("Picker opened for the wrong track.");
            await MeasureAsync($"{source}/picker-create", () => ShowPlaylistCreation(true),
                () => !playlistDialogContent.Resizing && !playlistDialogPages.Animating);
            await MeasureAsync($"{source}/picker-close", ClosePlaylistPicker, () => !playlistDialog.IsVisible);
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
                await settled.Task.WaitAsync(TimeSpan.FromSeconds(5), lifetime.Token);
            }
            finally { WindowPresentation.FramePresented(Window) -= Presented; }
            if (livePlayback && (!audioReady || !isPlaying.Value || current?.Id != track.Id))
                throw new InvalidOperationException($"Playback interrupted during {name}.");
            if (intervals.Count < 3) throw new InvalidOperationException($"{name} skipped its animated frames.");
            var first = intervals[0];
            intervals.Sort();
            Console.WriteLine($"OVERLAY_FRAME_BUDGET {name} frames={intervals.Count} input={input:F2} first={first:F2} p95={intervals[(int)Math.Ceiling(intervals.Count * .95) - 1]:F2} max={intervals[^1]:F2} over10={intervals.Count(gap => gap > 10)}");
        }
    }
}
