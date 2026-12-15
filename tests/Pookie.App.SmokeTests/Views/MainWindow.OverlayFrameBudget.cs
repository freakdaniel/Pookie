using System.Diagnostics;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyOverlayFrameBudgetAsync(LibraryItem playlist, SoundCloudTrack track)
    {
        await OpenLibraryItemAsync(playlist);
        await WaitForLikedLayoutAsync(() => collectionShare.ActualWidth > 0 &&
            compactTrackRows.Any(row => row.CollectionRow && row.Track?.Id == track.Id && row.Root.ActualWidth > 200));
        await Task.Delay(300, lifetime.Token);
        var collectionRow = compactTrackRows.First(row => row.CollectionRow && row.Track?.Id == track.Id && row.Root.ActualWidth > 200);

        await MeasureShareAsync("playlist-header", () => RouteWaveformClick(SettingsCenter(collectionShare)), trackExpected: false);
        await MeasurePickerAsync("playlist-row", collectionRow);

        SetQueue(track);
        PresentPlayerTrack(track, ++playGeneration, prepareAudio: false);
        SetExpandedPlayer(true);
        await WaitForLikedLayoutAsync(() => expandedHost.IsVisible && !expandedAnimation.IsRunning);
        var transport = (UIElement)((Grid)expandedCover.Child!).Children[1];
        MoveActionPointer(SettingsCenter(expandedCover));
        await WaitForLikedLayoutAsync(() => transport.Opacity > .99);
        await MeasureShareAsync("expanded-player", () => RouteWaveformClick(SettingsCenter(expandedShareButton)));

        ToggleExpandedPanel(PlayerPanel.Queue);
        await WaitForLikedLayoutAsync(() => !panelAnimation.IsRunning && expandedQueueRows.Values.Any(VisibleCurrentRow));
        await MeasurePickerAsync("expanded-queue", expandedQueueRows.Values.First(VisibleCurrentRow));
        if (!expandedHost.IsVisible || current?.Id != track.Id)
            throw new InvalidOperationException("A dialog dismissed the expanded player or replaced its track.");
        Console.WriteLine("OVERLAY_CONTEXTS_OK: both shared overlays, playlist and expanded player entry points");

        bool VisibleCurrentRow(CompactTrackRow row) => row.Track?.Id == track.Id && row.Root.IsVisible &&
            row.Root.FindVisualRoot() == Window && expandedQueueScroll.Bounds.Contains(row.Cover.Bounds.Center);

        async Task MeasureShareAsync(string source, Action open, bool trackExpected = true)
        {
            await MeasureAsync($"{source}/share-open", open,
                () => shareDialog.IsOpen && !shareDialog.Running && !shareContent.Animating);
            if (trackExpected ? shareTarget?.Track?.Id != track.Id : shareTarget?.Playlist?.Id != playlist.Playlist?.Id)
                throw new InvalidOperationException("Share opened for the wrong item.");
            await MeasureAsync($"{source}/share-message", () => SelectShareTab(1),
                () => !shareContent.Resizing && !sharePages.Animating);
            await MeasureAsync($"{source}/share-close", () => CloseShare(), () => !shareDialog.IsVisible);
        }

        async Task MeasurePickerAsync(string source, CompactTrackRow row)
        {
            RouteContextRightClick(row.Cover.Bounds.Center);
            var menu = PopupAppearance.MenuFor(row.Root);
            await WaitForLikedLayoutAsync(() => menu.IsOpen && menu.Reveal == 1);
            var add = menu.Buttons.Single(button => button.Command?.Id == "pookie.queue.playlist");
            await MeasureAsync($"{source}/picker-open", () => RouteWaveformClick(SettingsCenter(add)),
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
            if (intervals.Count < 3) throw new InvalidOperationException($"{name} skipped its animated frames.");
            var first = intervals[0];
            intervals.Sort();
            Console.WriteLine($"OVERLAY_FRAME_BUDGET {name} frames={intervals.Count} input={input:F2} first={first:F2} p95={intervals[(int)Math.Ceiling(intervals.Count * .95) - 1]:F2} max={intervals[^1]:F2} over10={intervals.Count(gap => gap > 10)}");
        }
    }
}
