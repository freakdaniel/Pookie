using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Pookie.SoundCloud;
using System.Diagnostics;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task MeasurePlayerTransitionAsync(bool open)
    {
        var frames = new List<(long Time, double Reveal, long Index)>();
        var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cachedPage = false;
        void Presented()
        {
            if (settled.Task.IsCompleted) return;
            frames.Add((Stopwatch.GetTimestamp(), fullPlayer.Reveal, Window.LastFramePerformanceStats.FrameIndex));
            cachedPage |= contentSurface.CacheMode != null;
            if (!fullPlayer.Animation.IsRunning && fullPlayer.Host.IsVisible == open) settled.TrySetResult();
        }

        WindowPresentation.FramePresented(Window) += Presented;
        var started = Stopwatch.GetTimestamp();
        try
        {
            RouteWaveformClick(SettingsCenter(open ? playerArtworkButton : (Button)fullPlayer.Header.Children[1]));
            var input = Stopwatch.GetElapsedTime(started);
            await settled.Task.WaitAsync(TimeSpan.FromSeconds(5), lifetime.Token);
            if (cachedPage || !frames.Any(frame => frame.Reveal is > 0 and < 1))
                throw new InvalidOperationException("Player transition skipped the motion or captured a full-page bitmap.");
            var intervals = frames.Select((frame, i) =>
                Stopwatch.GetElapsedTime(i == 0 ? started : frames[i - 1].Time, frame.Time).TotalMilliseconds).ToArray();
            var worst = Array.IndexOf(intervals, intervals.Max());
            Console.WriteLine($"PLAYER_TRANSITION open={open} panel={fullPlayer.Mode} input_ms={input.TotalMilliseconds:F1} " +
                $"first_ms={intervals[0]:F1} max_ms={intervals[worst]:F1} worst_reveal={frames[worst].Reveal:F3} " +
                $"last_ms={intervals[^1]:F1} frames={frames.Count} worst_frame={frames[worst].Index}");
        }
        finally { WindowPresentation.FramePresented(Window) -= Presented; }
    }

    private async Task ProbeFirstQueueAsync(CancellationToken token)
    {
        var settings = Application.Current.RenderLoopSettings;
        if (int.TryParse(Environment.GetEnvironmentVariable("POOKIE_PLAYER_PROBE_FPS"), out var cap) && cap > 0)
            settings.TargetFps = cap;
        var id = current!.Id;
        await MeasurePlayerTransitionAsync("still-open", () => fullPlayer.SetOpen(true),
            () => !fullPlayer.Animation.IsRunning && fullPlayer.Reveal == 1);
        await WaitForLikedLayoutAsync(() => fullPlayer.Reveal == 1 && !fullPlayer.Animation.IsRunning && !playerBackdrop.Running);
        await WaitForLikedLayoutAsync(() => fullPlayer.Queue.Scroll.ViewportHeight > 0);
        Console.WriteLine($"QUEUE_SETUP {Display} tracks={fullPlayer.Queue.Data.Length} cap={settings.TargetFps} playing={isPlaying.Value}");
        // Read the native window outside the measured interval. The right edge
        // of the queue should return to the same gradient after every close.
        int QueuePeak()
        {
            var display = XOpenDisplay(0);
            if (display == 0) throw new InvalidOperationException("The queue probe requires an X11 display.");
            var bounds = fullPlayer.Queue.Scroll.Bounds;
            try { return ReadWindowTextPeak(display, new Rect(bounds.Right - 94, bounds.Center.Y - 120, 94, 240)); }
            finally { XCloseDisplay(display); }
        }
        var background = QueuePeak();
        await Task.Delay(250, token);
        for (var pass = 1; pass <= 3; pass++)
        {
            var start = progress.Value;
            var gaps = new List<double>(80);
            var heldThumbnails = false;
            var work = new List<double>(80);
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var last = Stopwatch.GetTimestamp();
            void Presented()
            {
                if (done.Task.IsCompleted) return;
                var now = Stopwatch.GetTimestamp();
                gaps.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                heldThumbnails |= fullPlayer.WaitingForSlide;
                last = now;
                if (Window.LastFramePerformanceStats is { IsEmpty: false } stats) work.Add(stats.FrameMs);
                if (!fullPlayer.PanelAnimation.IsRunning && fullPlayer.PanelReveal == 1) done.TrySetResult();
            }
            WindowPresentation.FramePresented(Window) += Presented;
            try
            {
                fullPlayer.TogglePanel(PlayerPanel.Queue);
                await done.Task.WaitAsync(TimeSpan.FromSeconds(4), token);
            }
            finally { WindowPresentation.FramePresented(Window) -= Presented; }
            static double P95(List<double> values) => values.Count == 0 ? 0 : values.Order().ElementAt((int)Math.Ceiling(.95 * values.Count) - 1);
            Console.WriteLine($"QUEUE_OPEN pass={pass} frames={gaps.Count} work_p95_ms={P95(work):F2} interval_p95_ms={P95(gaps):F2} " +
                $"first_ms={gaps[0]:F2} max_ms={gaps.Max():F2} over10={gaps.Count(ms => ms > 10)} " +
                $"progress={progress.Value - start:F2} canvas={fullPlayer.Backdrop.Canvas.Amount} held_thumbnails={heldThumbnails}");
            if (canvasSession != null || fullPlayer.Backdrop.Canvas.Amount != 0 || !isPlaying.Value || !audioReady ||
                current?.Id != id || progress.Value <= start || fullPlayer.Queue.Scroll.ViewportHeight <= 0 ||
                !fullPlayer.Queue.Blocks.Values.Any(block => block?.EntryId != null))
                throw new InvalidOperationException("The live queue did not open over uninterrupted audio without Canvas.");
            var visible = QueuePeak();
            fullPlayer.TogglePanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => !fullPlayer.PanelAnimation.IsRunning && fullPlayer.PanelReveal == 0);
            await Task.Delay(350, token);
            var closed = QueuePeak();
            Console.WriteLine($"QUEUE_PIXELS before={background} open={visible} closed={closed}");
            if (visible <= background + 35 || Math.Abs(closed - background) > 3)
                throw new InvalidOperationException("Missing queue text or stale pixels after closing.");
        }
        Console.WriteLine("LIVE_QUEUE_OK");
    }

    private async Task MeasurePlayerTransitionAsync(string stage, Action start, Func<bool> finished)
    {
        await Task.Delay(180, lifetime.Token);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var intervals = new List<double>(100);
        var work = new List<double>(100);
        var frames = new List<(double Reveal, double Work, double Layout, double Render, double Present, bool Held)>(100);
        long last = Stopwatch.GetTimestamp();
        void Presented()
        {
            if (done.Task.IsCompleted) return;
            var now = Stopwatch.GetTimestamp();
            intervals.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
            last = now;
            if (Window.LastFramePerformanceStats is { IsEmpty: false } stats)
            {
                work.Add(stats.FrameMs);
                frames.Add((fullPlayer.Reveal, stats.FrameMs, stats.LayoutMs, stats.RenderBodyMs, stats.PresentMs, workspace.PageImage.Source != null));
            }
            if (finished()) done.TrySetResult();
        }

        WindowPresentation.FramePresented(Window) += Presented;
        try
        {
            start();
            await done.Task.WaitAsync(TimeSpan.FromSeconds(5), lifetime.Token);
        }
        finally { WindowPresentation.FramePresented(Window) -= Presented; }
        static double P95(List<double> samples) => samples.Order().ElementAt((int)Math.Ceiling(samples.Count * .95) - 1);
        var profile = work.Count == 0 ? "" : $" work_p95={P95(work):F2} last={Window.LastFramePerformanceStats.FrameIndex}";
        Console.WriteLine($"MOTION_STAGE {stage} frames={intervals.Count} avg={intervals.Average():F2} " +
            $"p95={P95(intervals):F2} max={intervals.Max():F2} first={intervals[0]:F2} over10={intervals.Count(x => x > 10)}{profile}");
        if (frames.Count == intervals.Count && stage is "prefetch-open" or "still-open")
            for (var i = 0; i < frames.Count; i++)
                if (intervals[i] > 10 || i == 0 || frames[i].Held != frames[i - 1].Held)
                    Console.WriteLine($"OPEN_FRAME index={i+1} reveal={frames[i].Reveal:F2} interval={intervals[i]:F2} work={frames[i].Work:F2} layout={frames[i].Layout:F2} render={frames[i].Render:F2} present={frames[i].Present:F2} held={frames[i].Held}");
    }

    private async Task MeasurePlayerMotionAsync()
    {
        var settings = Application.Current.RenderLoopSettings;
        var previous = settings.TargetFps;
        if (int.TryParse(Environment.GetEnvironmentVariable("POOKIE_PLAYER_PROBE_FPS"), out var cap) && cap > 0)
            settings.TargetFps = cap;
        try
        {
            Console.WriteLine($"MOTION_SETUP viewport={Window.ClientSize} dpi={Window.DpiScale} playing={isPlaying.Value} cap={settings.TargetFps}");
            for (var pass = 0; pass < 2; pass++)
            {
                await MeasurePlayerTransitionAsync("open", () => fullPlayer.SetOpen(true), () => !fullPlayer.Animation.IsRunning && fullPlayer.Reveal == 1);
                await MeasurePlayerTransitionAsync("queue", () => fullPlayer.TogglePanel(PlayerPanel.Queue), () => !fullPlayer.PanelAnimation.IsRunning && fullPlayer.PanelReveal == 1);
                await MeasurePlayerTransitionAsync("lyrics", () => fullPlayer.TogglePanel(PlayerPanel.Lyrics), () => fullPlayer.Panel.ContentOpacity == 1);
                await MeasurePlayerTransitionAsync("back", () => fullPlayer.TogglePanel(PlayerPanel.Queue), () => fullPlayer.Panel.ContentOpacity == 1);
                await MeasurePlayerTransitionAsync("hide", () => fullPlayer.TogglePanel(PlayerPanel.Queue), () => !fullPlayer.PanelAnimation.IsRunning && fullPlayer.PanelReveal == 0);
                await MeasurePlayerTransitionAsync("close", () => fullPlayer.SetOpen(false), () => !fullPlayer.Host.IsVisible);
            }
        }
        finally { settings.TargetFps = previous; }
    }

    private async Task VerifyPlayerMessageTabAsync(string player)
    {
        var tab = sharing.Tabs[1];
        await WaitForLikedLayoutAsync(() => !sharing.Content.Animating && !sharing.Content.Resizing && tab.ActualWidth > 0);
        var point = SettingsCenter(tab);
        MoveActionPointer(point);
        RouteWaveformClick(point);
        if (sharing.Tab.Value != 1)
            throw new InvalidOperationException($"Message click failed in {player} player: enabled={tab.IsEnabled}, hover={tab.IsMouseOver}, selected={sharing.Tab.Value}.");
        await WaitForLikedLayoutAsync(() => sharing.ComposePanel.IsVisible && !sharing.Pages.Animating && !sharing.Content.Resizing);
    }

    private async Task VerifyExpandedPlayerAsync()
    {
        var original = player;
        var fixture = new BufferFixturePlayer();
        var frames = new List<(double Reveal, double Side, double X, double Gap, double PanelReveal, double PanelX)>();
        var sawCoverInFlight = false;
        var sawStaggeredText = false;
        var frameIntervals = new List<double>();
        long previousMotionFrame = 0, previousRevealFrame = 0;
        var revealIntervals = new List<double>();
        var escapedMotionBounds = 0;
        string? escapedMotionDetail = null;
        void Sample()
        {
            if (fullPlayer.Animation.IsRunning)
            {
                var now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (previousRevealFrame != 0) revealIntervals.Add(System.Diagnostics.Stopwatch.GetElapsedTime(previousRevealFrame, now).TotalMilliseconds);
                previousRevealFrame = now;
            }
            else previousRevealFrame = 0;
            if (fullPlayer.PanelAnimation.IsRunning)
            {
                var now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (previousMotionFrame != 0)
                    frameIntervals.Add(System.Diagnostics.Stopwatch.GetElapsedTime(previousMotionFrame, now).TotalMilliseconds);
                previousMotionFrame = now;
            }
            else previousMotionFrame = 0;
            var cardLayer = (PlayerMotionLayer)fullPlayer.Layout.Children[0];
            var panelLayer = (PlayerMotionLayer)fullPlayer.Layout.Children[1];
            if (fullPlayer.Animation.IsRunning && fullPlayer.Reveal is > 0 and < 1 && fullPlayer.Cover.ActualWidth > 0)
            {
                var cover = fullPlayer.Cover.TranslateRect(new Rect(Point.Zero, fullPlayer.Cover.Bounds.Size), Window);
                sawCoverInFlight |= cover.Width > playerArtworkButton.ActualWidth + 1 && cover.Width < fullPlayer.Cover.ActualWidth - 1 &&
                    cover.Y > fullPlayer.Cover.Bounds.Y + 1 && cover.Y < playerArtworkButton.Bounds.Y - 1;
                sawStaggeredText |= fullPlayer.Metadata.Opacity > fullPlayer.Timeline.Opacity && fullPlayer.Metadata.Opacity is > 0 and < 1;
            }
            if (fullPlayer.PanelAnimation.IsRunning)
            {
                foreach (var layer in new[] { cardLayer, panelLayer })
                {
                    if (layer.InkStrength == 0) continue;
                    var childBounds = layer.Children[0].Bounds;
                    var paintedBounds = new Rect(childBounds.X + layer.OffsetX, childBounds.Y + layer.OffsetY,
                        childBounds.Width, childBounds.Height);
                    if (!layer.Bounds.Contains(paintedBounds))
                    {
                        escapedMotionBounds++;
                        escapedMotionDetail ??= $"layer={layer.Bounds}; painted={paintedBounds}; " +
                            $"visible={fullPlayer.Host.IsVisible}; reveal={fullPlayer.Reveal}; side={fullPlayer.Layout.SideAmount}";
                    }
                }
            }
            var x = fullPlayer.Cover.Bounds.X + cardLayer.OffsetX;
            var panelX = panelLayer.Children[0].Bounds.X + panelLayer.OffsetX;
            frames.Add((fullPlayer.Reveal, fullPlayer.Layout.SideAmount, x,
                panelX - x - fullPlayer.Cover.Bounds.Width, panelLayer.InkStrength, panelX));
        }
        timer.Stop(); player = fixture;
        Window.FrameRendered += Sample;
        LikedActionPoint savedCursor = default;
        var restoreCursor = OperatingSystem.IsWindows() && GetLikedActionCursor(out savedCursor);
        try
        {
            ReplaceTracks(new TrackPage(Enumerable.Range(1, 1000).Select(i => new SoundCloudTrack
            {
                Id = i, Title = i == 1 ? "На твоей волне" : $"Следующий трек {i}", Duration = 180000,
                User = new() { Username = "Pookie preview" }
            }).ToArray(), null));
            SetQueue(tracks[0]);
            await PlayAsync(tracks[0]);
            var pixels = new byte[512 * 512 * 4];
            for (var y = 0; y < 512; y++)
            for (var x = 0; x < 512; x++)
            {
                var offset = (y * 512 + x) * 4;
                var ring = Math.Sqrt(Math.Pow(x - 256, 2) + Math.Pow(y - 256, 2));
                pixels[offset] = (byte)(35 + x * .15);
                pixels[offset + 1] = (byte)(95 + y * .15 + (ring is > 100 and < 145 ? 55 : 0));
                pixels[offset + 2] = (byte)(20 + x * .10);
                pixels[offset + 3] = 255;
            }
            SetPlayerArtwork(ImageSource.FromBgraPixels(512, 512, pixels), playGeneration);
            fixture.State = new(40, 180, true, false, false) { BufferedEnd = 120 };
            Poll();
            await WaitForLikedLayoutAsync(() => !timeline.Animating && playerChrome.Height == PlayerBarHeight);
            if (Environment.GetEnvironmentVariable("POOKIE_CANVAS_PROBE") is "fixture" or "fixture-wide" or "network" or "network-ru" or "network-dynasty")
            {
                await VerifyCanvasAsync();
                return;
            }
            if (Environment.GetEnvironmentVariable("POOKIE_PLAYER_MOTION_PROBE") == "1")
            {
                await MeasurePlayerMotionAsync();
                return;
            }
            await MeasurePlayerTransitionAsync(true);
            await MeasurePlayerTransitionAsync(false);
            RouteWaveformClick(SettingsCenter(playerShareButton));
            await WaitForLikedLayoutAsync(() => sharing.Dialog.IsOpen && !sharing.Dialog.Running);
            if (sharing.Target?.Track?.Id != current?.Id || fullPlayer.Host.IsVisible)
                throw new InvalidOperationException("Normal player Share opened the wrong track or expanded playback.");
            await VerifyPlayerMessageTabAsync("normal");
            sharing.Close(true);
            playerArtworkButton.Focus();
            await WaitForLikedLayoutAsync(() => playerArtworkOverlay.Opacity > .99);
            CaptureUiPreview("expanded-cover-hover");
            var previous = Window.WindowState;
            var previousSize = Window.ClientSize;
            var openWatch = System.Diagnostics.Stopwatch.StartNew();
            fullPlayer.SetOpen(true);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Animation.IsRunning && fullPlayer.Cover.ActualWidth > 200);
            if (Environment.GetEnvironmentVariable("POOKIE_RENDER_PROBE") == "1")
            {
                Console.WriteLine($"EXPANDED_OPEN_PROBE: {openWatch.Elapsed.TotalMilliseconds:F1}ms; window={Window.WindowState}, size={Window.ClientSize}");
                await ProbeExpandedRenderingAsync();
                return;
            }
            if (Window.WindowState != previous || Window.ClientSize != previousSize || !fullPlayer.Host.IsVisible || workspace.IsVisible || workspace.IsHitTestVisible ||
                fullPlayer.Artwork.Source != artwork.Source || fullPlayer.Progress.Value != progress.Value ||
                frames.Count(frame => frame.Reveal is > 0 and < 1) < 3)
                throw new InvalidOperationException("Expanded player did not open with animation and retain playback state.");
            if (fullPlayer.Layout.ReduceMotion ? sawCoverInFlight : !sawCoverInFlight || !sawStaggeredText)
                throw new InvalidOperationException($"Missing artwork travel or staged metadata: travel={sawCoverInFlight}, metadata={sawStaggeredText}.");
            Console.WriteLine($"EXPANDED_REVEAL_OK: reduced={fullPlayer.Layout.ReduceMotion}, moving cover={sawCoverInFlight}, staggered metadata={sawStaggeredText}");
            VerifyExpandedSurface();
            var centeredX = fullPlayer.Cover.Bounds.X;
            var centerError = Math.Abs(fullPlayer.Cover.Bounds.X + fullPlayer.Cover.ActualWidth / 2 - Window.ClientSize.Width / 2);
            if (centerError > 1) throw new InvalidOperationException($"Cover is not centered: {centerError}");
            CaptureUiPreview("expanded-centered");
            await VerifyExpandedCoverHoverAsync();
            MoveActionPointer(SettingsCenter(fullPlayer.Cover));
            var transport = (UIElement)((Grid)fullPlayer.Cover.Child!).Children[1];
            await WaitForLikedLayoutAsync(() => transport.Opacity > .99);
            RouteWaveformClick(SettingsCenter(expandedShareButton));
            await WaitForLikedLayoutAsync(() => sharing.Dialog.IsOpen && !sharing.Dialog.Running);
            if (sharing.Target?.Track?.Id != current?.Id || !fullPlayer.Host.IsVisible)
                throw new InvalidOperationException("Expanded player Share lost the playing track or dismissed expanded playback.");
            await VerifyPlayerMessageTabAsync("expanded");
            sharing.Close(true);
            Console.WriteLine("PLAYER_SHARE_UI_OK: normal and expanded player buttons open sharing and switch to Message");
            await VerifyExpandedGlassAsync();
            await VerifyPausedExpandedReentryAsync();
            if (expandedGlassUiSmoke)
            {
                await VerifyExpandedCoverHeaderAsync();
                fullPlayer.SetOpen(false);
                await WaitForLikedLayoutAsync(() => !fullPlayer.Host.IsVisible && Window.WindowState == previous);
                Console.WriteLine("EXPANDED_GLASS_UI_OK: in-window player, blurred artwork pixels, connected feedback shapes, live shuffle click, pointer focus, artwork replacement, hover reveal and repeated paused reentry");
                return;
            }
            frames.Clear();
            fullPlayer.TogglePanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => !fullPlayer.PanelAnimation.IsRunning && fullPlayer.Queue.List.ActualHeight > 100);
            if (escapedMotionBounds != 0)
                throw new InvalidOperationException($"Animated drawing escaped its repaint region in {escapedMotionBounds} rendered samples: {escapedMotionDetail}");
            if (fullPlayer.PanelAnimation.EasingFunction(.2) > .2 || fullPlayer.PanelAnimation.EasingFunction(.5) <= .6 ||
                fullPlayer.PanelAnimation.EasingFunction(.8) < .9)
                throw new InvalidOperationException("The cover should start gently and slow down before the panel settles.");
            if (!frames.Any(frame => frame.Side is > .2 and < .8 && frame.PanelReveal > 0 && frame.PanelReveal < frame.Side))
                throw new InvalidOperationException("The queue should follow the moving cover.");
            if (fullPlayer.Queue.Upcoming.Length != 999 || fullPlayer.Cover.Bounds.X >= centeredX - 100 ||
                frames.Count(frame => frame.Side is > 0 and < 1) < 3 ||
                frames.Zip(frames.Skip(1)).Any(pair => pair.Second.Side < pair.First.Side || pair.Second.X > pair.First.X + 1))
                throw new InvalidOperationException("Queue did not animate the cover left or display upcoming tracks.");
            CaptureExpandedPanelPreview("expanded-queue");
            await VerifyExpandedQueueDesignAsync();
            await VerifyExpandedCoverHoverAsync();
            await WaitForLikedLayoutAsync(() => !fullPlayer.Layout.IsMeasureDirty && !fullPlayer.Layout.IsArrangeDirty);
            fullPlayer.Layout.SetMotion(fullPlayer.Reveal, .99);
            if (fullPlayer.Layout.IsMeasureDirty || fullPlayer.Layout.IsArrangeDirty)
                throw new InvalidOperationException("Panel motion laid out the queue again.");
            fullPlayer.Layout.SetMotion(fullPlayer.Reveal, 1);
            var openCoverX = fullPlayer.Cover.Bounds.X;
            var openPanelX = ((PlayerMotionLayer)fullPlayer.Layout.Children[1]).Children[0].Bounds.X;
            frames.Clear();
            fullPlayer.TogglePanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => !fullPlayer.PanelAnimation.IsRunning && Math.Abs(fullPlayer.Cover.Bounds.X - centeredX) < 1);
            if (frames.Count(frame => frame.Side is > 0 and < 1) < 3 ||
                frames.Any(frame => frame.PanelReveal > .01 && frame.Gap < 0) ||
                frames.Zip(frames.Skip(1)).Any(pair => pair.Second.Side > pair.First.Side || pair.Second.X < pair.First.X - 1) ||
                !frames.Any(frame => frame.PanelReveal is > .01 and < .99 && frame.X > openCoverX + 1 && frame.PanelX > openPanelX + 1))
                throw new InvalidOperationException($"Closing panel moved backwards or overlapped the cover: intermediate={frames.Count(frame => frame.Side is > 0 and < 1)}, minimum gap={frames.Where(frame => frame.PanelReveal > .01).Select(frame => frame.Gap).DefaultIfEmpty(0).Min()}, overshoot={frames.Min(frame => frame.Side)}.");
            await VerifyExpandedVolumeAsync();
            await VerifyExpandedTimelineHoverAsync();
            for (var cycle = 0; cycle < 3; cycle++)
            {
                fullPlayer.TogglePanel(PlayerPanel.Queue);
                await WaitForLikedLayoutAsync(() => fullPlayer.Layout.SideAmount > .15 && fullPlayer.PanelAnimation.IsRunning);
                fullPlayer.TogglePanel(PlayerPanel.Queue);
                await WaitForLoginFrameAsync();
                fullPlayer.TogglePanel(PlayerPanel.Queue);
                await WaitForLikedLayoutAsync(() => !fullPlayer.PanelAnimation.IsRunning && fullPlayer.PanelReveal == 1);
                fullPlayer.TogglePanel(PlayerPanel.Queue);
                await WaitForLikedLayoutAsync(() => !fullPlayer.PanelAnimation.IsRunning && fullPlayer.PanelReveal == 0);
            }
            fullPlayer.TogglePanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => !fullPlayer.PanelAnimation.IsRunning);
            fullPlayer.TogglePanel(PlayerPanel.Lyrics);
            await WaitForLikedLayoutAsync(() => fullPlayer.Panel.Content == fullPlayer.LyricsContent);
            await WaitForLoginFrameAsync();
            CaptureExpandedPanelPreview("expanded-lyrics-transition");
            fullPlayer.TogglePanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => fullPlayer.Panel.Content == fullPlayer.QueueContent);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Layout.IsMeasureDirty && !fullPlayer.Layout.IsArrangeDirty &&
                !fullPlayer.PanelAnimation.IsRunning && fullPlayer.Panel.ContentOpacity == 1 &&
                fullPlayer.Queue.Rows.Values.Any(row => row.Track?.Id == 3 && row.Cover.ActualWidth > 40 && row.Root.ActualHeight > 60));
            var nextRow = fullPlayer.Queue.Rows.Values.Single(row => row.Track?.Id == 3);
            var pixelTolerance = 1 / Window.DpiScale;
            if (Math.Abs(nextRow.Cover.ActualWidth - 44) > pixelTolerance || Math.Abs(nextRow.Root.ActualHeight - 64) > pixelTolerance ||
                nextRow.Title.FontSize != 14 || nextRow.Author.FontSize != 12 || nextRow.Duration.FontSize != 12 ||
                Math.Abs(nextRow.Duration.Bounds.Right - (nextRow.Root.Bounds.Right - 8)) > pixelTolerance)
                throw new InvalidOperationException($"Fullscreen queue does not share the compact search row layout: cover={nextRow.Cover.ActualWidth}, row={nextRow.Root.ActualHeight}, duration={nextRow.Duration.ActualWidth}, dpi={Window.DpiScale}.");
            RouteWaveformClick(new Point(nextRow.Cover.Bounds.X + 22, nextRow.Cover.Bounds.Y + 22));
            await WaitForLikedLayoutAsync(() => current?.Id == 3 && audioReady);
            if (title.Value != tracks[2].Title || fullPlayer.Queue.Upcoming.Length != 997)
                throw new InvalidOperationException("Queue selection did not update the current track and upcoming items.");
            var previousSeeks = fixture.SeekCount;
            BeginSeekDrag();
            fullPlayer.Progress.Value = 75;
            EndSeekDrag();
            await WaitForLikedLayoutAsync(() => !seeking);
            if (fixture.State.Position != 75 || fixture.SeekCount != previousSeeks + 1 || progress.Value != 75)
                throw new InvalidOperationException("Expanded seeking fed back or failed to use the existing transport.");
            fixture.State = fixture.State with { Position = 78, BufferedEnd = 145 };
            Poll();
            await WaitForLikedLayoutAsync(() => !timeline.Animating && !fullPlayer.Buffer.Animating);
            if (fullPlayer.Progress.Value != 78 || Math.Abs(fullPlayer.Buffer.EndFraction - 145d / 180) > .00001)
                throw new InvalidOperationException("Expanded progress and buffer stopped following playback.");
            fullPlayer.SetOpen(false);
            await WaitForLikedLayoutAsync(() => fullPlayer.Reveal is > .01 and < .99);
            var revealBeforeReversal = fullPlayer.Reveal;
            fullPlayer.SetOpen(true);
            if (Math.Abs(fullPlayer.Reveal - revealBeforeReversal) > .001)
                throw new InvalidOperationException("Reopening the moving player jumped to a different position.");
            await WaitForLikedLayoutAsync(() => !fullPlayer.Animation.IsRunning);
            if (!fullPlayer.IsOpen || !fullPlayer.Host.IsVisible) throw new InvalidOperationException("Interrupted close hid the reopened player.");
            await VerifyExpandedCoverHoverAsync();
            var closePoint = SettingsCenter((Button)fullPlayer.Header.Children[1]);
            RouteExpandedPointer(closePoint);
            RouteWaveformClick(closePoint);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Host.IsVisible && Window.WindowState == previous);
            await WaitForLikedLayoutAsync(() => playerArtworkOverlay.Opacity == 0);
            await Task.Delay(MaterialTooltipLayer.HoverDelayMs + 100);
            if (!playerArtworkButton.IsFocused || KeyboardFocusFeedback.IsVisible(playerArtworkButton) ||
                tooltipLayer.IsOpen && tooltipLayer.Owner == playerArtworkButton)
                throw new InvalidOperationException("Closing fullscreen must restore focus without showing an artwork hint.");
            RouteExpandedPointer(SettingsCenter(playerArtworkButton));
            await WaitForLikedLayoutAsync(() => tooltipLayer.IsOpen && tooltipLayer.Owner == playerArtworkButton);
            if (tooltipLayer.Text != "Развернуть плеер")
                throw new InvalidOperationException($"Mini-player artwork displayed the wrong hint: {tooltipLayer.Text}");
            RouteExpandedPointer(new Point(1, 1));
            await MeasurePlayerTransitionAsync(true);
            await MeasurePlayerTransitionAsync(false);
            Window.WindowState = WindowState.Maximized;
            await WaitForLoginFrameAsync();
            fullPlayer.SetOpen(true);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Animation.IsRunning);
            fullPlayer.SetOpen(false);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Host.IsVisible && Window.WindowState == WindowState.Maximized);
            fullPlayer.SetOpen(true);
            playerVisible.Value = false;
            if (fullPlayer.Host.IsVisible || fullPlayer.Animation.IsRunning || fullPlayer.PanelAnimation.IsRunning)
                throw new InvalidOperationException("Reset left a fullscreen overlay or animation alive.");
            revealIntervals.Sort();
            if (revealIntervals.Count > 0)
                Console.WriteLine($"PLAYER_REVEAL_TIMING: p95_ms={revealIntervals[(revealIntervals.Count - 1) * 95 / 100]:F1}; frames={revealIntervals.Count}; max_ms={revealIntervals[^1]:F1}");
            frameIntervals.Sort();
            if (escapedMotionBounds != 0)
                throw new InvalidOperationException($"Animated drawing escaped its repaint region in {escapedMotionBounds} rendered samples: {escapedMotionDetail}");
            if (frameIntervals.Count > 0)
                Console.WriteLine($"EXPANDED_MOTION_TIMING: queue=1000 tracks; frame_interval_p95_ms={frameIntervals[(int)((frameIntervals.Count - 1) * .95)]:F1}; max_ms={frameIntervals[^1]:F1}; samples={frameIntervals.Count}");
            Console.WriteLine("EXPANDED_UI_OK: hover reset, in-window player with unchanged native bounds/state, hidden underlying page, volume/time reveal and debounce, repaint bounds across repeated/interrupted motion, simultaneous closing without queue remeasurement/overlap, queue selection, shared seek/buffer and window restore");
        }
        catch (Exception error) { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("EXPANDED_UI_FAILED: " + error); }
        finally
        {
            Window.FrameRendered -= Sample; player = original; Window.Close();
            if (restoreCursor && !SetLikedActionCursor(savedCursor.X, savedCursor.Y))
                throw new InvalidOperationException("Could not restore cursor position after fullscreen verification.");
        }
    }

    private void VerifyExpandedSurface()
    {
        var reduced = fullPlayer.Layout.ReduceMotion;
        var radius = fullPlayer.Cover.CornerRadius;
        try
        {
            fullPlayer.Layout.ReduceMotion = false;
            foreach (var reveal in new[] { .02, .5, .98 })
            {
                fullPlayer.ApplyReveal(reveal);
                var painted = fullPlayer.Cover.TranslateRect(new Rect(Point.Zero, fullPlayer.Cover.Bounds.Size), Window);
                if (reveal == .5 && painted.X <= (playerArtworkButton.Bounds.X + fullPlayer.Cover.Bounds.X) / 2)
                    throw new InvalidOperationException("The opening cover lost its curved path from the mini-player.");
                var visibleRadius = fullPlayer.Cover.CornerRadius * painted.Width / fullPlayer.Cover.ActualWidth;
                var expectedRadius = playerArtworkButton.CornerRadius * (1 - reveal) + radius * reveal;
                if (Math.Abs(visibleRadius - expectedRadius) > .1)
                    throw new InvalidOperationException($"Moving artwork radius {visibleRadius} differs from {expectedRadius} at {reveal}.");
                var card = (PlayerMotionLayer)fullPlayer.Layout.Children[0];
                var artworkPixels = CaptureSectionButton(card);
                var cardStride = artworkPixels.Length / (int)Math.Ceiling(card.ActualHeight * Window.DpiScale);
                var x = (int)Math.Round((painted.X - card.Bounds.X) * Window.DpiScale);
                var y = (int)Math.Round((painted.Y - card.Bounds.Y) * Window.DpiScale);
                var inset = (int)Math.Ceiling(expectedRadius * Window.DpiScale);
                if (artworkPixels[y * cardStride + x * 4 + 3] > 128 || artworkPixels[(y + inset) * cardStride + (x + inset) * 4 + 3] < 250)
                    throw new InvalidOperationException($"The artwork lost its rounded pixel mask at {reveal}.");
                var pixels = CaptureSectionButton(fullPlayer.Host);
                var height = (int)Math.Ceiling(fullPlayer.Host.ActualHeight * Window.DpiScale);
                var stride = pixels.Length / height;
                var top = (int)Math.Round((playerBackdrop.Bounds.Y - fullPlayer.Host.Bounds.Y) * (1 - reveal) * Window.DpiScale);
                if (pixels[(top - 3) * stride + 7] != 0 || pixels[(top + 3) * stride + 7] != 255)
                    throw new InvalidOperationException($"Expanded background did not grow from the player bar at {reveal}.");
            }
            fullPlayer.Layout.ReduceMotion = true;
            fullPlayer.ApplyReveal(.5);
            if (CaptureSectionButton(fullPlayer.Host)[3] is < 125 or > 130 || fullPlayer.Cover.CornerRadius != radius)
                throw new InvalidOperationException("Reduced motion must crossfade the full surface at its resting geometry.");
        }
        finally { fullPlayer.Layout.ReduceMotion = reduced; fullPlayer.ApplyReveal(1); }
    }

    private void CaptureExpandedPanelPreview(string name)
    {
        if (fullPlayer.Panel.Content is not UIElement content) throw new InvalidOperationException("Panel content is missing.");
        // CPU previews cannot read a previously built native GPU bitmap. Render the
        // same live tree for the artifact, then restore the production cache policy.
        var cache = content.CacheMode;
        var cachedRows = fullPlayer.Queue.Blocks.Keys.Select(motion => (UIElement)motion.Content!).ToArray();
        var rowCaches = cachedRows.Select(element => element.CacheMode).ToArray();
        content.CacheMode = null;
        foreach (var element in cachedRows) element.CacheMode = null;
        try { CaptureUiPreview(name); }
        finally
        {
            content.CacheMode = cache;
            for (var i = 0; i < cachedRows.Length; i++) cachedRows[i].CacheMode = rowCaches[i];
        }
    }

    private async Task VerifyExpandedCoverHoverAsync()
    {
        Window.Activate();
        await WaitForLikedLayoutAsync(() => Window.IsActive);
        var transport = (UIElement)((Grid)fullPlayer.Cover.Child!).Children[1];
        for (var cycle = 0; cycle < 3; cycle++)
        {
            RouteExpandedPointer(new Point(1, 1));
            await WaitForLikedLayoutAsync(() => transport.Opacity < .001 && !transport.IsHitTestVisible);
            if (transport.IsHitTestVisible)
                throw new InvalidOperationException("Hidden cover controls still accept clicks.");
            var point = new Point(fullPlayer.Cover.Bounds.X + fullPlayer.Cover.ActualWidth * .5,
                fullPlayer.Cover.Bounds.Y + fullPlayer.Cover.ActualHeight * .5);
            RouteExpandedPointer(point);
            try { await WaitForLikedLayoutAsync(() => fullPlayer.Cover.IsMouseOver && transport.Opacity > .999); }
            catch (InvalidOperationException error)
            {
                var layer = (PlayerMotionLayer)fullPlayer.Layout.Children[0];
                throw new InvalidOperationException($"Cover hover failed: hover={fullPlayer.Cover.IsMouseOver}, opacity={transport.Opacity}, hit={transport.IsHitTestVisible}, layerhit={layer.IsHitTestVisible}, cover={fullPlayer.Cover.Bounds}, layer={layer.Bounds}, offset={layer.OffsetX},{layer.OffsetY}, pointer={point}", error);
            }
        }
        CaptureUiPreview("expanded-controls-hover");
        RouteExpandedPointer(new Point(1, 1));
        await WaitForLikedLayoutAsync(() => transport.Opacity < .001);
    }

    private async Task VerifyPausedExpandedReentryAsync()
    {
        var transport = (UIElement)((Grid)fullPlayer.Cover.Child!).Children[1];
        if (isPlaying.Value) await ToggleAsync();
        for (var cycle = 0; cycle < 3; cycle++)
        {
            RouteExpandedPointer(new Point(1, 1));
            await WaitForLikedLayoutAsync(() => transport.Opacity < .001);
            fullPlayer.SetOpen(false);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Host.IsVisible);
            fullPlayer.SetOpen(true);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Animation.IsRunning);
            await WaitForLikedLayoutAsync(() => transport.Opacity == 0 && !transport.IsHitTestVisible);

            // Reproduce an intermediate fullscreen resize whose viewport misses the retained
            // motion layer. Its invisible overlay must still be able to request future frames.
            var viewport = typeof(UIElement).GetProperty("RenderCullViewport",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            var previousViewport = viewport.GetValue(null);
            using (var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope())
            using (var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(1, 1, Window.DpiScale)))
            using (var context = Window.GraphicsFactory.CreateContext(surface))
            {
                context.BeginFrame(surface);
                try
                {
                    viewport.SetValue(null, new Rect(0, 0, 1, 1));
                    ((UIElement)fullPlayer.Layout.Children[0]).Render(context);
                }
                finally { viewport.SetValue(null, previousViewport); context.EndFrame(); }
            }
            Window.Invalidate();
            await WaitForLoginFrameAsync();
            var frames = new List<double>();
            void Sample() => frames.Add(transport.Opacity);
            Window.FrameRendered += Sample;
            try
            {
                RouteExpandedPointer(new Point(fullPlayer.Cover.Bounds.X + fullPlayer.Cover.ActualWidth * .12,
                    fullPlayer.Cover.Bounds.Y + fullPlayer.Cover.ActualHeight * .35));
                await WaitForLikedLayoutAsync(() => transport.Opacity > .999 && frames.Any(value => value > .999));
                if (isPlaying.Value || transport.Opacity < .999 || frames.Count(value => value is > 0 and < 1) < 3 ||
                    !frames.Any(value => value > .999))
                    throw new InvalidOperationException($"Paused fullscreen reentry did not paint the cover overlay without a progress hover: cycle={cycle}, opacity={transport.Opacity}, frames={string.Join(',', frames)}");
            }
            finally { Window.FrameRendered -= Sample; }
        }
        CaptureUiPreview("expanded-paused-reentry-hover");
        RouteExpandedPointer(new Point(1, 1));
        await WaitForLikedLayoutAsync(() => transport.Opacity < .001);
        await ToggleAsync();
        Console.WriteLine("EXPANDED_PAUSED_REENTRY_OK: three in-window reopen cycles, resize culling, native intermediate and final overlay frames without clicks or progress hover");
    }

    private void RouteExpandedPointer(Point point)
    {
        // Keep native and injected positions consistent across fullscreen resize
        // and hover reevaluation. An old OS cursor can otherwise cancel the input.
        if (OperatingSystem.IsWindows()) MoveLikedActionCursor(point);
        RouteWaveformPointer(point);
    }

    private async Task VerifyExpandedCoverHeaderAsync()
    {
        var previousSize = Window.WindowSize;
        var previousState = Window.WindowState;
        MoveActionPointer(new Point(1, 1));
        await Task.Delay(350, lifetime.Token);
        var overlapped = false;
        void Sample() => overlapped |= fullPlayer.Volume.Bounds.Right > expandedShareButton.Bounds.X;
        Window.FrameRendered += Sample;
        try
        {
            Window.WindowState = WindowState.Normal;
            fullPlayer.SetVolumeOpen(true);
            var wide = await SampleWidthAsync(1440, 900);
            var narrow = await SampleWidthAsync(1000, 680);
            var restored = await SampleWidthAsync(1440, 900);
            if (wide - narrow < 20 || Math.Abs(restored - wide) > 1 || overlapped)
                throw new InvalidOperationException($"Cover volume did not resize beside Share: widths {wide}, {narrow}, {restored}, overlap={overlapped}.");
        }
        finally
        {
            Window.FrameRendered -= Sample;
            fullPlayer.SetVolumeOpen(false);
            Window.WindowSize = previousSize;
            Window.WindowState = previousState;
        }
        await WaitForLoginFrameAsync();
        Console.WriteLine("EXPANDED_HEADER_UI_OK: centered Share and adaptive volume without overlap during resize");

        async Task<double> SampleWidthAsync(double width, double height)
        {
            Window.WindowSize = WindowSize.Resizable(width, height, minWidth: 1000, minHeight: 680);
            await WaitForLoginFrameAsync();
            var pixel = 1 / Window.DpiScale;
            await WaitForLikedLayoutAsync(() => Math.Abs(fullPlayer.Host.ActualWidth - width) <= pixel &&
                !fullPlayer.Cover.IsArrangeDirty && Math.Abs(fullPlayer.Volume.ActualWidth - fullPlayer.Volume.MaxWidth) <= pixel && fullPlayer.VolumeSlider.Opacity > .99);
            var share = expandedShareButton.Bounds;
            if (Math.Abs(SettingsCenter(expandedShareButton).X - SettingsCenter(fullPlayer.Cover).X) > pixel ||
                Math.Abs(share.Y - fullPlayer.Volume.Bounds.Y) > pixel || fullPlayer.VolumeSlider.ActualWidth <= 0 ||
                fullPlayer.VolumeSlider.Bounds.Right > fullPlayer.Volume.Bounds.Right)
                throw new InvalidOperationException("Cover header did not center Share or fit the volume slider.");
            return fullPlayer.Volume.ActualWidth;
        }
    }

    private async Task VerifyExpandedVolumeAsync()
    {
        if (!OperatingSystem.IsWindows()) return;
        // In-window expansion no longer exposes a process started with SW_HIDE.
        // Native mouse routing requires the diagnostic window to be on screen.
        ProbeShowWindow(Window.Handle, 5);
        if (!ProbeSetWindowPos(Window.Handle, -1, 0, 0, 0, 0, 0x53))
            throw new InvalidOperationException("Could not expose the native expanded-player check.");
        await WaitForLoginFrameAsync();
        if (!GetLikedActionCursor(out var originalCursor)) throw new InvalidOperationException("Could not save cursor position.");
        var widths = new List<double>();
        void Sample() => widths.Add(fullPlayer.Volume.ActualWidth);
        Window.FrameRendered += Sample;
        Window.Activate();
        try
        {
            var openWidth = fullPlayer.Volume.MaxWidth;
            var coverPoint = new Point(fullPlayer.Cover.Bounds.X + fullPlayer.Cover.Bounds.Width / 2,
                fullPlayer.Cover.Bounds.Y + fullPlayer.Cover.Bounds.Height / 2);
            MoveLikedActionCursor(coverPoint); SendLikedActionMouse(0x200, 0, coverPoint);
            await WaitForExpandedPointerAsync(coverPoint, () => fullPlayer.Cover.IsMouseOver && (fullPlayer.Volume.Parent as UIElement)?.Opacity > .99);
            var icon = new Point(fullPlayer.Volume.Bounds.X + 19, fullPlayer.Volume.Bounds.Y + 19);
            MoveLikedActionCursor(icon); SendLikedActionMouse(0x200, 0, icon);
            await WaitForExpandedPointerAsync(icon, () => fullPlayer.Volume.IsMouseOver && fullPlayer.Volume.Width == openWidth && fullPlayer.Volume.ActualWidth > openWidth - 1 && fullPlayer.VolumeSlider.Opacity > .99);
            if (widths.Count(width => width > ExpandedPlayerController.CoverHeaderButtonSize && width < openWidth - 1) < 3 ||
                fullPlayer.Volume.Bounds.X < fullPlayer.Cover.Bounds.X || fullPlayer.Volume.Bounds.Y < fullPlayer.Cover.Bounds.Y)
                throw new InvalidOperationException("Volume did not unfold on the cover's top left with rendered intermediate frames.");
            var previous = volume.Value;
            var sliderPoint = new Point(fullPlayer.VolumeSlider.Bounds.X + fullPlayer.VolumeSlider.Bounds.Width * .36,
                fullPlayer.VolumeSlider.Bounds.Y + fullPlayer.VolumeSlider.Bounds.Height / 2);
            MoveLikedActionCursor(sliderPoint); SendLikedActionMouse(0x200, 0, sliderPoint);
            SendLikedActionMouse(0x201, 1, sliderPoint);
            await WaitForLikedLayoutAsync(() => fullPlayer.VolumeSlider.IsMouseCaptured);
            SendLikedActionMouse(0x202, 0, sliderPoint);
            await WaitForLikedLayoutAsync(() => !fullPlayer.VolumeSlider.IsMouseCaptured);
            if (Math.Abs(volume.Value - previous) < .1 || volume.Value != fullPlayer.VolumeSlider.Value || volumeSlider.Value != volume.Value)
                throw new InvalidOperationException("Cover volume stopped sharing the player volume binding.");
            volume.Value = previous;
            CaptureUiPreview("expanded-volume");
            var outside = new Point(1, 1);
            MoveLikedActionCursor(outside); SendLikedActionMouse(0x200, 0, outside);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Volume.IsMouseOver);
            if (fullPlayer.Volume.Width != openWidth || !fullPlayer.VolumeSlider.IsEnabled)
                throw new InvalidOperationException("Volume collapsed before the hover debounce elapsed.");
            MoveLikedActionCursor(icon); SendLikedActionMouse(0x200, 0, icon);
            await WaitForExpandedPointerAsync(icon, () => fullPlayer.Volume.IsMouseOver && fullPlayer.Volume.Width == openWidth && fullPlayer.Volume.ActualWidth > openWidth - 1);
            widths.Clear();
            MoveLikedActionCursor(outside); SendLikedActionMouse(0x200, 0, outside);
            await WaitForLikedLayoutAsync(() => Math.Abs(fullPlayer.Volume.ActualWidth - 38) <= 1 / Window.DpiScale && fullPlayer.VolumeSlider.Opacity == 0);
            if (widths.Count(width => width > ExpandedPlayerController.CoverHeaderButtonSize && width < openWidth - 1) < 3 || fullPlayer.VolumeSlider.IsEnabled)
                throw new InvalidOperationException("Volume did not fold smoothly or left a hidden slider enabled.");
        }
        finally
        {
            Window.FrameRendered -= Sample;
            if (!SetLikedActionCursor(originalCursor.X, originalCursor.Y)) throw new InvalidOperationException("Could not restore cursor position.");
        }
    }

    private async Task WaitForExpandedPointerAsync(Point point, Func<bool> ready)
    {
        // Drive a pointer trajectory through the transition. Opacity and placement
        // changes can replace the hit target underneath a stationary native pointer.
        for (var attempt = 0; attempt < 80; attempt++)
        {
            if (ready()) return;
            var next = new Point(point.X + (attempt % 2), point.Y);
            MoveLikedActionCursor(next);
            SendLikedActionMouse(0x200, 0, next);
            await WaitForLoginFrameAsync();
        }
        throw new InvalidOperationException($"Pointer reveal failed: cover_hover={fullPlayer.Cover.IsMouseOver}, volume_hover={fullPlayer.Volume.IsMouseOver}, width={fullPlayer.Volume.ActualWidth}, opacity={fullPlayer.VolumeSlider.Opacity}");
    }

    private async Task VerifyExpandedTimelineHoverAsync()
    {
        if (fullPlayer.PositionLabel.Opacity != 0 || fullPlayer.DurationLabel.Opacity != 0)
            throw new InvalidOperationException("Expanded time labels were visible before progress hover.");
        if (!OperatingSystem.IsWindows()) return;
        if (!GetLikedActionCursor(out var originalCursor)) throw new InvalidOperationException("Could not save cursor position.");
        var labelBounds = fullPlayer.PositionLabel.Bounds;
        var frames = new List<double>();
        void Sample() => frames.Add(fullPlayer.PositionLabel.Opacity);
        Window.FrameRendered += Sample;
        try
        {
            var point = new Point(fullPlayer.Progress.Bounds.X + fullPlayer.Progress.Bounds.Width * .4,
                fullPlayer.Progress.Bounds.Y + fullPlayer.Progress.Bounds.Height / 2);
            var outside = new Point(1, 1);
            MoveLikedActionCursor(point); SendLikedActionMouse(0x200, 0, point);
            await WaitForExpandedPointerAsync(point, () => fullPlayer.PositionLabel.Opacity > .99 && fullPlayer.DurationLabel.Opacity > .99);
            MoveLikedActionCursor(outside); SendLikedActionMouse(0x200, 0, outside);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Progress.IsMouseOver);
            if (fullPlayer.PositionLabel.Opacity < .99) throw new InvalidOperationException("Time labels skipped their hide debounce.");
            MoveLikedActionCursor(point); SendLikedActionMouse(0x200, 0, point);
            await WaitForExpandedPointerAsync(point, () => fullPlayer.Progress.IsMouseOver);
            SendLikedActionMouse(0x201, 1, point);
            await WaitForLikedLayoutAsync(() => fullPlayer.Progress.IsMouseCaptured);
            MoveLikedActionCursor(outside); SendLikedActionMouse(0x200, 1, outside);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Progress.IsMouseOver);
            var dragStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            await WaitForLikedLayoutAsync(() => System.Diagnostics.Stopwatch.GetElapsedTime(dragStarted).TotalMilliseconds > 350);
            if (fullPlayer.PositionLabel.Opacity < .99 || fullPlayer.DurationLabel.Opacity < .99)
                throw new InvalidOperationException("Time labels disappeared during a captured progress drag.");
            SendLikedActionMouse(0x202, 0, outside);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Progress.IsMouseCaptured && !seeking);
            await WaitForLikedLayoutAsync(() => fullPlayer.PositionLabel.Opacity == 0 && fullPlayer.DurationLabel.Opacity == 0);
            if (frames.Count(value => value is > 0 and < 1) < 6 || fullPlayer.PositionLabel.Bounds != labelBounds)
                throw new InvalidOperationException("Time labels failed to fade without moving the layout.");
        }
        finally
        {
            Window.FrameRendered -= Sample;
            Window.ReleaseMouseCapture();
            if (!SetLikedActionCursor(originalCursor.X, originalCursor.Y)) throw new InvalidOperationException("Could not restore cursor position.");
        }
    }
}
