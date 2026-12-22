using System.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyPlaylistMatteAsync(SoundCloudTrack track, CollectionFixtureTransport transport)
    {
        var root = (Panel)Window.Content!;
        var fixture = new PopupGlassFixture { IsHitTestVisible = false, Split = double.MaxValue,
            LeftColor = Color.FromRgb(240, 30, 30) };
        root.Insert(root.Children.ToList().IndexOf(_dialogsView.PlaylistDialog), fixture.Row(0));
        Color? before = null;
        var gaps = new List<double>();
        var last = Stopwatch.GetTimestamp();
        var snapshots = _dialogsView.PlaylistDialog.SnapshotAllocations;
        void OpeningFrame()
        {
            var now = Stopwatch.GetTimestamp(); gaps.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds); last = now;
            if (before == null && _dialogsView.PlaylistDialog.IsOpen && _dialogsView.PlaylistDialog.Running && _dialogsView.PlaylistDialog.Pose > .985 && _dialogsView.PlaylistDialog.HasGlassBackdrop)
                before = ReadDialogGlassPixel(_dialogsView.PlaylistDialog, new(_dialogs.PlaylistDialogContent.BodyBounds.X + 128, _dialogs.PlaylistDialogContent.BodyBounds.Y + 15));
        }
        try
        {
            await WaitForLoginFrameAsync();
            transport.PickerHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            last = Stopwatch.GetTimestamp();
            Window.FrameRendered += OpeningFrame;
            var pending = _dialogs.OpenPlaylistPickerAsync(track);
            await WaitForLikedLayoutAsync(() => !_dialogsView.PlaylistDialog.Running && !_dialogs.PlaylistDialogContent.Animating);
            Window.FrameRendered -= OpeningFrame;
            var p95 = Percentile95(gaps);
            Console.WriteLine($"PLAYLIST_OPEN_PERF frames={gaps.Count} p95={p95:F1}ms max={gaps.Max():F1}ms surfaces={_dialogsView.PlaylistDialog.SnapshotAllocations - snapshots}");
            if (p95 > 33.4 || gaps.Max() > 100 || _dialogsView.PlaylistDialog.SnapshotAllocations - snapshots > 1)
                throw new InvalidOperationException("Playlist opening exceeded its frame budget or resized the transition surface.");
            if (before is not { } earlier) throw new InvalidOperationException("Playlist opening had no near-complete glass frame.");
            var after = ReadDialogGlassPixel(_dialogsView.PlaylistDialog, new(_dialogs.PlaylistDialogContent.BodyBounds.X + 128, _dialogs.PlaylistDialogContent.BodyBounds.Y + 15));
            var difference = Math.Max(Math.Abs(earlier.R - after.R), Math.Max(Math.Abs(earlier.G - after.G), Math.Abs(earlier.B - after.B)));
            if (difference > 3 || after.R - after.B is < 4 or > 20)
                throw new InvalidOperationException($"Playlist matte glass changed at handoff or lost its tint: before={earlier}, after={after}.");
            Console.WriteLine($"PLAYLIST_GLASS_HANDOFF max_delta={difference}");
            await WaitForLoginFrameAsync(); await WaitForLoginFrameAsync();
            var body = (GlassCard)VisualTree.Find(_dialogs.PlaylistDialogContent, item => item is GlassCard and not PaletteGlassCard)!;
            var timingFailure = false;
            await MeasureResize("loading-to-list", async () => { transport.PickerHold!.TrySetResult(); await pending; });
            transport.PickerHold = null;
            foreach (var create in new[] { true, false, true, false })
                await MeasureResize(create ? "create" : "list", () => { _dialogs.ShowPlaylistCreation(create); return Task.CompletedTask; });
            _dialogs.ShowPlaylistCreation(true); await Task.Delay(60, _runtime.Lifetime.Token); _dialogs.ShowPlaylistCreation(false);
            await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistDialogContent.Resizing && !_dialogs.PlaylistDialogPages.Animating);
            if (_dialogs.PlaylistDialogPages.Creating || !_dialogsView.PlaylistDialog.HasGlassBackdrop)
                throw new InvalidOperationException("Interrupted playlist resize lost its page or glass.");
            CaptureUiPreview("playlist-matte-glass");
            if (timingFailure) throw new InvalidOperationException("Playlist state transition exceeded its frame budget.");
            _dialogs.ClosePlaylistPicker();
            await WaitForLikedLayoutAsync(() => !_dialogsView.PlaylistDialog.IsVisible);
            gaps.Clear(); last = Stopwatch.GetTimestamp(); snapshots = _dialogsView.PlaylistDialog.SnapshotAllocations;
            Window.FrameRendered += OpeningFrame;
            await _dialogs.OpenPlaylistPickerAsync(track);
            await WaitForLikedLayoutAsync(() => !_dialogsView.PlaylistDialog.Running && !_dialogs.PlaylistDialogContent.Animating &&
                !_dialogs.PlaylistDialogContent.Resizing && !_dialogs.PlaylistPickerLoading.Skeleton.IsVisible);
            Window.FrameRendered -= OpeningFrame;
            p95 = Percentile95(gaps);
            Console.WriteLine($"PLAYLIST_FAST_RESPONSE_PERF frames={gaps.Count} p95={p95:F1}ms max={gaps.Max():F1}ms surfaces={_dialogsView.PlaylistDialog.SnapshotAllocations - snapshots}");
            if (p95 > 33.4 || gaps.Max() > 100 || _dialogsView.PlaylistDialog.SnapshotAllocations - snapshots != 1)
                throw new InvalidOperationException("A playlist response during opening reallocated transition surfaces or stalled the animation.");
            Console.WriteLine("PLAYLIST_MATTE_GLASS_OK: continuous matte opening, reused GPU texture, animated loading/list/form heights and interrupted resize");

            async Task MeasureResize(string name, Func<Task> action)
            {
                var intervals = new List<double>(); var sizes = new HashSet<double>();
                var previous = Stopwatch.GetTimestamp();
                var texture = body.OpticalImage; var backdrop = _dialogsView.PlaylistDialog.BackdropVersion;
                var allocations = _dialogsView.PlaylistDialog.OpticalAllocations; var reflections = body.ReflectionRasterizations;
                var lostGlass = false;
                var actionComplete = false;
                var presented = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void Frame()
                {
                    var now = Stopwatch.GetTimestamp(); intervals.Add(Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds); previous = now;
                    sizes.Add(Math.Round(_dialogs.PlaylistDialogContent.BodyBounds.Height, 2));
                    if (!_dialogsView.PlaylistDialog.HasGlassBackdrop || texture != null &&
                        (!ReferenceEquals(texture, body.OpticalImage) || !body.IsOpticsCurrent)) lostGlass = true;
                    if (actionComplete && !_dialogs.PlaylistDialogContent.Resizing && !_dialogs.PlaylistDialogPages.Animating && !_dialogs.PlaylistPickerLoading.Skeleton.IsVisible)
                        presented.TrySetResult();
                }
                Window.FrameRendered += Frame;
                try
                {
                    await action();
                    actionComplete = true;
                    // End on the actual settled frame. Polling and forcing an extra
                    // repaint would count up to 50 ms of idle time as a dropped frame.
                    await presented.Task.WaitAsync(TimeSpan.FromSeconds(4), _runtime.Lifetime.Token);
                }
                finally { Window.FrameRendered -= Frame; }
                var tail = Percentile95(intervals);
                Console.WriteLine($"PLAYLIST_RESIZE_PERF state={name} frames={intervals.Count} sizes={sizes.Count} p95={tail:F1}ms max={intervals.Max():F1}ms backdrops={_dialogsView.PlaylistDialog.BackdropVersion - backdrop} allocations={_dialogsView.PlaylistDialog.OpticalAllocations - allocations} reflections={body.ReflectionRasterizations - reflections}");
                if (tail > 16.7 || intervals.Max() > 75) timingFailure = true;
                if (sizes.Count < 4 || lostGlass || _dialogsView.PlaylistDialog.BackdropVersion != backdrop ||
                    _dialogsView.PlaylistDialog.OpticalAllocations != allocations || body.ReflectionRasterizations != reflections)
                    throw new InvalidOperationException("Playlist resize rebuilt glass or exceeded its frame budget.");
            }
        }
        finally
        {
            Window.FrameRendered -= OpeningFrame; transport.PickerHold?.TrySetResult(); transport.PickerHold = null;
            _dialogs.ClosePlaylistPicker(); _dialogsView.PlaylistDialog.Close(true); root.Remove(fixture); fixture.Dispose();
        }
        static double Percentile95(List<double> values) => values.Order().ElementAt(Math.Min(values.Count - 1, (int)(values.Count * .95)));
    }
}
