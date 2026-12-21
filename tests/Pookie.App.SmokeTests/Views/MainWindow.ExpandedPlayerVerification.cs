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
            frames.Add((Stopwatch.GetTimestamp(), expandedReveal, Window.LastFramePerformanceStats.FrameIndex));
            cachedPage |= contentSurface.CacheMode != null;
            if (!expandedAnimation.IsRunning && expandedHost.IsVisible == open) settled.TrySetResult();
        }

        WindowPresentation.FramePresented(Window) += Presented;
        var started = Stopwatch.GetTimestamp();
        try
        {
            RouteWaveformClick(SettingsCenter(open ? playerArtworkButton : (Button)expandedHeader.Children[1]));
            var input = Stopwatch.GetElapsedTime(started);
            await settled.Task.WaitAsync(TimeSpan.FromSeconds(5), lifetime.Token);
            if (cachedPage || !frames.Any(frame => frame.Reveal is > 0 and < 1))
                throw new InvalidOperationException("Player transition skipped the motion or captured a full-page bitmap.");
            var intervals = frames.Select((frame, i) =>
                Stopwatch.GetElapsedTime(i == 0 ? started : frames[i - 1].Time, frame.Time).TotalMilliseconds).ToArray();
            var worst = Array.IndexOf(intervals, intervals.Max());
            Console.WriteLine($"PLAYER_TRANSITION open={open} panel={expandedPanelMode} input_ms={input.TotalMilliseconds:F1} " +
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
        await MeasurePlayerTransitionAsync("still-open", () => SetExpandedPlayer(true),
            () => !expandedAnimation.IsRunning && expandedReveal == 1);
        await WaitForLikedLayoutAsync(() => expandedReveal == 1 && !expandedAnimation.IsRunning && !playerBackdrop.Running);
        await WaitForLikedLayoutAsync(() => expandedQueueScroll.ViewportHeight > 0);
        Console.WriteLine($"QUEUE_SETUP {Display} tracks={expandedQueueData.Length} cap={settings.TargetFps} playing={isPlaying.Value}");
        // Read the native window outside the measured interval. The right edge
        // of the queue should return to the same gradient after every close.
        int QueuePeak()
        {
            var display = XOpenDisplay(0);
            if (display == 0) throw new InvalidOperationException("The queue probe requires an X11 display.");
            var bounds = expandedQueueScroll.Bounds;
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
                heldThumbnails |= queueSlideFinished != null;
                last = now;
                if (Window.LastFramePerformanceStats is { IsEmpty: false } stats) work.Add(stats.FrameMs);
                if (!panelAnimation.IsRunning && panelReveal == 1) done.TrySetResult();
            }
            WindowPresentation.FramePresented(Window) += Presented;
            try
            {
                ToggleExpandedPanel(PlayerPanel.Queue);
                await done.Task.WaitAsync(TimeSpan.FromSeconds(4), token);
            }
            finally { WindowPresentation.FramePresented(Window) -= Presented; }
            static double P95(List<double> values) => values.Count == 0 ? 0 : values.Order().ElementAt((int)Math.Ceiling(.95 * values.Count) - 1);
            Console.WriteLine($"QUEUE_OPEN pass={pass} frames={gaps.Count} work_p95_ms={P95(work):F2} interval_p95_ms={P95(gaps):F2} " +
                $"first_ms={gaps[0]:F2} max_ms={gaps.Max():F2} over10={gaps.Count(ms => ms > 10)} " +
                $"progress={progress.Value - start:F2} canvas={expandedBackdrop.Canvas.Amount} held_thumbnails={heldThumbnails}");
            if (canvasSession != null || expandedBackdrop.Canvas.Amount != 0 || !isPlaying.Value || !audioReady ||
                current?.Id != id || progress.Value <= start || expandedQueueScroll.ViewportHeight <= 0 ||
                !expandedQueueBlocks.Values.Any(block => block?.EntryId != null))
                throw new InvalidOperationException("The live queue did not open over uninterrupted audio without Canvas.");
            var visible = QueuePeak();
            ToggleExpandedPanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => !panelAnimation.IsRunning && panelReveal == 0);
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
                frames.Add((expandedReveal, stats.FrameMs, stats.LayoutMs, stats.RenderBodyMs, stats.PresentMs, workspace.PageImage.Source != null));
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
                await MeasurePlayerTransitionAsync("open", () => SetExpandedPlayer(true), () => !expandedAnimation.IsRunning && expandedReveal == 1);
                await MeasurePlayerTransitionAsync("queue", () => ToggleExpandedPanel(PlayerPanel.Queue), () => !panelAnimation.IsRunning && panelReveal == 1);
                await MeasurePlayerTransitionAsync("lyrics", () => ToggleExpandedPanel(PlayerPanel.Lyrics), () => expandedPanel.ContentOpacity == 1);
                await MeasurePlayerTransitionAsync("back", () => ToggleExpandedPanel(PlayerPanel.Queue), () => expandedPanel.ContentOpacity == 1);
                await MeasurePlayerTransitionAsync("hide", () => ToggleExpandedPanel(PlayerPanel.Queue), () => !panelAnimation.IsRunning && panelReveal == 0);
                await MeasurePlayerTransitionAsync("close", () => SetExpandedPlayer(false), () => !expandedHost.IsVisible);
            }
        }
        finally { settings.TargetFps = previous; }
    }

    private async Task VerifyPlayerMessageTabAsync(string player)
    {
        var tab = shareSectionTabs[1];
        await WaitForLikedLayoutAsync(() => !shareContent.Animating && !shareContent.Resizing && tab.ActualWidth > 0);
        var point = SettingsCenter(tab);
        MoveActionPointer(point);
        RouteWaveformClick(point);
        if (shareTab.Value != 1)
            throw new InvalidOperationException($"Message click failed in {player} player: enabled={tab.IsEnabled}, hover={tab.IsMouseOver}, selected={shareTab.Value}.");
        await WaitForLikedLayoutAsync(() => shareComposePanel.IsVisible && !sharePages.Animating && !shareContent.Resizing);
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
            if (expandedAnimation.IsRunning)
            {
                var now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (previousRevealFrame != 0) revealIntervals.Add(System.Diagnostics.Stopwatch.GetElapsedTime(previousRevealFrame, now).TotalMilliseconds);
                previousRevealFrame = now;
            }
            else previousRevealFrame = 0;
            if (panelAnimation.IsRunning)
            {
                var now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (previousMotionFrame != 0)
                    frameIntervals.Add(System.Diagnostics.Stopwatch.GetElapsedTime(previousMotionFrame, now).TotalMilliseconds);
                previousMotionFrame = now;
            }
            else previousMotionFrame = 0;
            var cardLayer = (PlayerMotionLayer)expandedLayout.Children[0];
            var panelLayer = (PlayerMotionLayer)expandedLayout.Children[1];
            if (expandedAnimation.IsRunning && expandedReveal is > 0 and < 1 && expandedCover.ActualWidth > 0)
            {
                var cover = expandedCover.TranslateRect(new Rect(Point.Zero, expandedCover.Bounds.Size), Window);
                sawCoverInFlight |= cover.Width > playerArtworkButton.ActualWidth + 1 && cover.Width < expandedCover.ActualWidth - 1 &&
                    cover.Y > expandedCover.Bounds.Y + 1 && cover.Y < playerArtworkButton.Bounds.Y - 1;
                sawStaggeredText |= expandedMetadata.Opacity > expandedTimeline.Opacity && expandedMetadata.Opacity is > 0 and < 1;
            }
            if (panelAnimation.IsRunning)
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
                            $"visible={expandedHost.IsVisible}; reveal={expandedReveal}; side={expandedLayout.SideAmount}";
                    }
                }
            }
            var x = expandedCover.Bounds.X + cardLayer.OffsetX;
            var panelX = panelLayer.Children[0].Bounds.X + panelLayer.OffsetX;
            frames.Add((expandedReveal, expandedLayout.SideAmount, x,
                panelX - x - expandedCover.Bounds.Width, panelLayer.InkStrength, panelX));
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
            await WaitForLikedLayoutAsync(() => !progressAnimation.IsRunning && playerChrome.Height == PlayerBarHeight);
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
            await WaitForLikedLayoutAsync(() => shareDialog.IsOpen && !shareDialog.Running);
            if (shareTarget?.Track?.Id != current?.Id || expandedHost.IsVisible)
                throw new InvalidOperationException("Normal player Share opened the wrong track or expanded playback.");
            await VerifyPlayerMessageTabAsync("normal");
            CloseShare(true);
            playerArtworkButton.Focus();
            await WaitForLikedLayoutAsync(() => playerArtworkOverlay.Opacity > .99);
            CaptureUiPreview("expanded-cover-hover");
            var previous = Window.WindowState;
            var previousSize = Window.ClientSize;
            var openWatch = System.Diagnostics.Stopwatch.StartNew();
            SetExpandedPlayer(true);
            await WaitForLikedLayoutAsync(() => !expandedAnimation.IsRunning && expandedCover.ActualWidth > 200);
            if (Environment.GetEnvironmentVariable("POOKIE_RENDER_PROBE") == "1")
            {
                Console.WriteLine($"EXPANDED_OPEN_PROBE: {openWatch.Elapsed.TotalMilliseconds:F1}ms; window={Window.WindowState}, size={Window.ClientSize}");
                await ProbeExpandedRenderingAsync();
                return;
            }
            if (Window.WindowState != previous || Window.ClientSize != previousSize || !expandedHost.IsVisible || workspace.IsVisible || workspace.IsHitTestVisible ||
                expandedArtwork.Source != artwork.Source || expandedProgress.Value != progress.Value ||
                frames.Count(frame => frame.Reveal is > 0 and < 1) < 3)
                throw new InvalidOperationException("Expanded player did not open with animation and retain playback state.");
            if (expandedLayout.ReduceMotion ? sawCoverInFlight : !sawCoverInFlight || !sawStaggeredText)
                throw new InvalidOperationException($"Missing artwork travel or staged metadata: travel={sawCoverInFlight}, metadata={sawStaggeredText}.");
            Console.WriteLine($"EXPANDED_REVEAL_OK: reduced={expandedLayout.ReduceMotion}, moving cover={sawCoverInFlight}, staggered metadata={sawStaggeredText}");
            VerifyExpandedSurface();
            var centeredX = expandedCover.Bounds.X;
            var centerError = Math.Abs(expandedCover.Bounds.X + expandedCover.ActualWidth / 2 - Window.ClientSize.Width / 2);
            if (centerError > 1) throw new InvalidOperationException($"Cover is not centered: {centerError}");
            CaptureUiPreview("expanded-centered");
            await VerifyExpandedCoverHoverAsync();
            MoveActionPointer(SettingsCenter(expandedCover));
            var transport = (UIElement)((Grid)expandedCover.Child!).Children[1];
            await WaitForLikedLayoutAsync(() => transport.Opacity > .99);
            RouteWaveformClick(SettingsCenter(expandedShareButton));
            await WaitForLikedLayoutAsync(() => shareDialog.IsOpen && !shareDialog.Running);
            if (shareTarget?.Track?.Id != current?.Id || !expandedHost.IsVisible)
                throw new InvalidOperationException("Expanded player Share lost the playing track or dismissed expanded playback.");
            await VerifyPlayerMessageTabAsync("expanded");
            CloseShare(true);
            Console.WriteLine("PLAYER_SHARE_UI_OK: normal and expanded player buttons open sharing and switch to Message");
            await VerifyExpandedGlassAsync();
            await VerifyPausedExpandedReentryAsync();
            if (expandedGlassUiSmoke)
            {
                await VerifyExpandedCoverHeaderAsync();
                SetExpandedPlayer(false);
                await WaitForLikedLayoutAsync(() => !expandedHost.IsVisible && Window.WindowState == previous);
                Console.WriteLine("EXPANDED_GLASS_UI_OK: in-window player, blurred artwork pixels, connected feedback shapes, live shuffle click, pointer focus, artwork replacement, hover reveal and repeated paused reentry");
                return;
            }
            frames.Clear();
            ToggleExpandedPanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => !panelAnimation.IsRunning && expandedQueue.ActualHeight > 100);
            if (escapedMotionBounds != 0)
                throw new InvalidOperationException($"Animated drawing escaped its repaint region in {escapedMotionBounds} rendered samples: {escapedMotionDetail}");
            if (panelAnimation.EasingFunction(.2) > .2 || panelAnimation.EasingFunction(.5) <= .6 ||
                panelAnimation.EasingFunction(.8) < .9)
                throw new InvalidOperationException("The cover should start gently and slow down before the panel settles.");
            if (!frames.Any(frame => frame.Side is > .2 and < .8 && frame.PanelReveal > 0 && frame.PanelReveal < frame.Side))
                throw new InvalidOperationException("The queue should follow the moving cover.");
            if (expandedUpcoming.Length != 999 || expandedCover.Bounds.X >= centeredX - 100 ||
                frames.Count(frame => frame.Side is > 0 and < 1) < 3 ||
                frames.Zip(frames.Skip(1)).Any(pair => pair.Second.Side < pair.First.Side || pair.Second.X > pair.First.X + 1))
                throw new InvalidOperationException("Queue did not animate the cover left or display upcoming tracks.");
            CaptureExpandedPanelPreview("expanded-queue");
            await VerifyExpandedQueueDesignAsync();
            await VerifyExpandedCoverHoverAsync();
            await WaitForLikedLayoutAsync(() => !expandedLayout.IsMeasureDirty && !expandedLayout.IsArrangeDirty);
            expandedLayout.SetMotion(expandedReveal, .99);
            if (expandedLayout.IsMeasureDirty || expandedLayout.IsArrangeDirty)
                throw new InvalidOperationException("Panel motion laid out the queue again.");
            expandedLayout.SetMotion(expandedReveal, 1);
            var openCoverX = expandedCover.Bounds.X;
            var openPanelX = ((PlayerMotionLayer)expandedLayout.Children[1]).Children[0].Bounds.X;
            frames.Clear();
            ToggleExpandedPanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => !panelAnimation.IsRunning && Math.Abs(expandedCover.Bounds.X - centeredX) < 1);
            if (frames.Count(frame => frame.Side is > 0 and < 1) < 3 ||
                frames.Any(frame => frame.PanelReveal > .01 && frame.Gap < 0) ||
                frames.Zip(frames.Skip(1)).Any(pair => pair.Second.Side > pair.First.Side || pair.Second.X < pair.First.X - 1) ||
                !frames.Any(frame => frame.PanelReveal is > .01 and < .99 && frame.X > openCoverX + 1 && frame.PanelX > openPanelX + 1))
                throw new InvalidOperationException($"Closing panel moved backwards or overlapped the cover: intermediate={frames.Count(frame => frame.Side is > 0 and < 1)}, minimum gap={frames.Where(frame => frame.PanelReveal > .01).Select(frame => frame.Gap).DefaultIfEmpty(0).Min()}, overshoot={frames.Min(frame => frame.Side)}.");
            await VerifyExpandedVolumeAsync();
            await VerifyExpandedTimelineHoverAsync();
            for (var cycle = 0; cycle < 3; cycle++)
            {
                ToggleExpandedPanel(PlayerPanel.Queue);
                await WaitForLikedLayoutAsync(() => expandedLayout.SideAmount > .15 && panelAnimation.IsRunning);
                ToggleExpandedPanel(PlayerPanel.Queue);
                await WaitForLoginFrameAsync();
                ToggleExpandedPanel(PlayerPanel.Queue);
                await WaitForLikedLayoutAsync(() => !panelAnimation.IsRunning && panelReveal == 1);
                ToggleExpandedPanel(PlayerPanel.Queue);
                await WaitForLikedLayoutAsync(() => !panelAnimation.IsRunning && panelReveal == 0);
            }
            ToggleExpandedPanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => !panelAnimation.IsRunning);
            ToggleExpandedPanel(PlayerPanel.Lyrics);
            await WaitForLikedLayoutAsync(() => expandedPanel.Content == expandedLyricsContent);
            await WaitForLoginFrameAsync();
            CaptureExpandedPanelPreview("expanded-lyrics-transition");
            ToggleExpandedPanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => expandedPanel.Content == expandedQueueContent);
            await WaitForLikedLayoutAsync(() => !expandedLayout.IsMeasureDirty && !expandedLayout.IsArrangeDirty &&
                !panelAnimation.IsRunning && expandedPanel.ContentOpacity == 1 &&
                expandedQueueRows.Values.Any(row => row.Track?.Id == 3 && row.Cover.ActualWidth > 40 && row.Root.ActualHeight > 60));
            var nextRow = expandedQueueRows.Values.Single(row => row.Track?.Id == 3);
            var pixelTolerance = 1 / Window.DpiScale;
            if (Math.Abs(nextRow.Cover.ActualWidth - 44) > pixelTolerance || Math.Abs(nextRow.Root.ActualHeight - 64) > pixelTolerance ||
                nextRow.Title.FontSize != 14 || nextRow.Author.FontSize != 12 || nextRow.Duration.FontSize != 12 ||
                Math.Abs(nextRow.Duration.Bounds.Right - (nextRow.Root.Bounds.Right - 8)) > pixelTolerance)
                throw new InvalidOperationException($"Fullscreen queue does not share the compact search row layout: cover={nextRow.Cover.ActualWidth}, row={nextRow.Root.ActualHeight}, duration={nextRow.Duration.ActualWidth}, dpi={Window.DpiScale}.");
            RouteWaveformClick(new Point(nextRow.Cover.Bounds.X + 22, nextRow.Cover.Bounds.Y + 22));
            await WaitForLikedLayoutAsync(() => current?.Id == 3 && audioReady);
            if (title.Value != tracks[2].Title || expandedUpcoming.Length != 997)
                throw new InvalidOperationException("Queue selection did not update the current track and upcoming items.");
            var previousSeeks = fixture.SeekCount;
            BeginSeekDrag();
            expandedProgress.Value = 75;
            EndSeekDrag();
            await WaitForLikedLayoutAsync(() => !seeking);
            if (fixture.State.Position != 75 || fixture.SeekCount != previousSeeks + 1 || progress.Value != 75)
                throw new InvalidOperationException("Expanded seeking fed back or failed to use the existing transport.");
            fixture.State = fixture.State with { Position = 78, BufferedEnd = 145 };
            Poll();
            await WaitForLikedLayoutAsync(() => !progressAnimation.IsRunning && !expandedBuffer.Animating);
            if (expandedProgress.Value != 78 || Math.Abs(expandedBuffer.EndFraction - 145d / 180) > .00001)
                throw new InvalidOperationException("Expanded progress and buffer stopped following playback.");
            SetExpandedPlayer(false);
            await WaitForLikedLayoutAsync(() => expandedReveal is > .01 and < .99);
            var revealBeforeReversal = expandedReveal;
            SetExpandedPlayer(true);
            if (Math.Abs(expandedReveal - revealBeforeReversal) > .001)
                throw new InvalidOperationException("Reopening the moving player jumped to a different position.");
            await WaitForLikedLayoutAsync(() => !expandedAnimation.IsRunning);
            if (!expandedOpen || !expandedHost.IsVisible) throw new InvalidOperationException("Interrupted close hid the reopened player.");
            await VerifyExpandedCoverHoverAsync();
            var closePoint = SettingsCenter((Button)expandedHeader.Children[1]);
            RouteExpandedPointer(closePoint);
            RouteWaveformClick(closePoint);
            await WaitForLikedLayoutAsync(() => !expandedHost.IsVisible && Window.WindowState == previous);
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
            SetExpandedPlayer(true);
            await WaitForLikedLayoutAsync(() => !expandedAnimation.IsRunning);
            SetExpandedPlayer(false);
            await WaitForLikedLayoutAsync(() => !expandedHost.IsVisible && Window.WindowState == WindowState.Maximized);
            SetExpandedPlayer(true);
            playerVisible.Value = false;
            if (expandedHost.IsVisible || expandedAnimation.IsRunning || panelAnimation.IsRunning)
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
        var reduced = expandedLayout.ReduceMotion;
        var radius = expandedCover.CornerRadius;
        try
        {
            expandedLayout.ReduceMotion = false;
            foreach (var reveal in new[] { .02, .5, .98 })
            {
                ApplyExpandedReveal(reveal);
                var painted = expandedCover.TranslateRect(new Rect(Point.Zero, expandedCover.Bounds.Size), Window);
                if (reveal == .5 && painted.X <= (playerArtworkButton.Bounds.X + expandedCover.Bounds.X) / 2)
                    throw new InvalidOperationException("The opening cover lost its curved path from the mini-player.");
                var visibleRadius = expandedCover.CornerRadius * painted.Width / expandedCover.ActualWidth;
                var expectedRadius = playerArtworkButton.CornerRadius * (1 - reveal) + radius * reveal;
                if (Math.Abs(visibleRadius - expectedRadius) > .1)
                    throw new InvalidOperationException($"Moving artwork radius {visibleRadius} differs from {expectedRadius} at {reveal}.");
                var card = (PlayerMotionLayer)expandedLayout.Children[0];
                var artworkPixels = CaptureSectionButton(card);
                var cardStride = artworkPixels.Length / (int)Math.Ceiling(card.ActualHeight * Window.DpiScale);
                var x = (int)Math.Round((painted.X - card.Bounds.X) * Window.DpiScale);
                var y = (int)Math.Round((painted.Y - card.Bounds.Y) * Window.DpiScale);
                var inset = (int)Math.Ceiling(expectedRadius * Window.DpiScale);
                if (artworkPixels[y * cardStride + x * 4 + 3] > 128 || artworkPixels[(y + inset) * cardStride + (x + inset) * 4 + 3] < 250)
                    throw new InvalidOperationException($"The artwork lost its rounded pixel mask at {reveal}.");
                var pixels = CaptureSectionButton(expandedHost);
                var height = (int)Math.Ceiling(expandedHost.ActualHeight * Window.DpiScale);
                var stride = pixels.Length / height;
                var top = (int)Math.Round((playerBackdrop.Bounds.Y - expandedHost.Bounds.Y) * (1 - reveal) * Window.DpiScale);
                if (pixels[(top - 3) * stride + 7] != 0 || pixels[(top + 3) * stride + 7] != 255)
                    throw new InvalidOperationException($"Expanded background did not grow from the player bar at {reveal}.");
            }
            expandedLayout.ReduceMotion = true;
            ApplyExpandedReveal(.5);
            if (CaptureSectionButton(expandedHost)[3] is < 125 or > 130 || expandedCover.CornerRadius != radius)
                throw new InvalidOperationException("Reduced motion must crossfade the full surface at its resting geometry.");
        }
        finally { expandedLayout.ReduceMotion = reduced; ApplyExpandedReveal(1); }
    }

    private void CaptureExpandedPanelPreview(string name)
    {
        if (expandedPanel.Content is not UIElement content) throw new InvalidOperationException("Panel content is missing.");
        // CPU previews cannot read a previously built native GPU bitmap. Render the
        // same live tree for the artifact, then restore the production cache policy.
        var cache = content.CacheMode;
        var cachedRows = expandedQueueBlocks.Keys.Select(motion => (UIElement)motion.Content!).ToArray();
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
        var transport = (UIElement)((Grid)expandedCover.Child!).Children[1];
        for (var cycle = 0; cycle < 3; cycle++)
        {
            RouteExpandedPointer(new Point(1, 1));
            await WaitForLikedLayoutAsync(() => transport.Opacity < .001 && !transport.IsHitTestVisible);
            if (transport.IsHitTestVisible)
                throw new InvalidOperationException("Hidden cover controls still accept clicks.");
            var point = new Point(expandedCover.Bounds.X + expandedCover.ActualWidth * .5,
                expandedCover.Bounds.Y + expandedCover.ActualHeight * .5);
            RouteExpandedPointer(point);
            try { await WaitForLikedLayoutAsync(() => expandedCover.IsMouseOver && transport.Opacity > .999); }
            catch (InvalidOperationException error)
            {
                var layer = (PlayerMotionLayer)expandedLayout.Children[0];
                throw new InvalidOperationException($"Cover hover failed: hover={expandedCover.IsMouseOver}, opacity={transport.Opacity}, hit={transport.IsHitTestVisible}, layerhit={layer.IsHitTestVisible}, cover={expandedCover.Bounds}, layer={layer.Bounds}, offset={layer.OffsetX},{layer.OffsetY}, pointer={point}", error);
            }
        }
        CaptureUiPreview("expanded-controls-hover");
        RouteExpandedPointer(new Point(1, 1));
        await WaitForLikedLayoutAsync(() => transport.Opacity < .001);
    }

    private async Task VerifyPausedExpandedReentryAsync()
    {
        var transport = (UIElement)((Grid)expandedCover.Child!).Children[1];
        if (isPlaying.Value) await ToggleAsync();
        for (var cycle = 0; cycle < 3; cycle++)
        {
            RouteExpandedPointer(new Point(1, 1));
            await WaitForLikedLayoutAsync(() => transport.Opacity < .001);
            SetExpandedPlayer(false);
            await WaitForLikedLayoutAsync(() => !expandedHost.IsVisible);
            SetExpandedPlayer(true);
            await WaitForLikedLayoutAsync(() => !expandedAnimation.IsRunning);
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
                    ((UIElement)expandedLayout.Children[0]).Render(context);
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
                RouteExpandedPointer(new Point(expandedCover.Bounds.X + expandedCover.ActualWidth * .12,
                    expandedCover.Bounds.Y + expandedCover.ActualHeight * .35));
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
        void Sample() => overlapped |= expandedVolume.Bounds.Right > expandedShareButton.Bounds.X;
        Window.FrameRendered += Sample;
        try
        {
            Window.WindowState = WindowState.Normal;
            SetExpandedVolumeOpen(true);
            var wide = await SampleWidthAsync(1440, 900);
            var narrow = await SampleWidthAsync(1000, 680);
            var restored = await SampleWidthAsync(1440, 900);
            if (wide - narrow < 20 || Math.Abs(restored - wide) > 1 || overlapped)
                throw new InvalidOperationException($"Cover volume did not resize beside Share: widths {wide}, {narrow}, {restored}, overlap={overlapped}.");
        }
        finally
        {
            Window.FrameRendered -= Sample;
            SetExpandedVolumeOpen(false);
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
            await WaitForLikedLayoutAsync(() => Math.Abs(expandedHost.ActualWidth - width) <= pixel &&
                !expandedCover.IsArrangeDirty && Math.Abs(expandedVolume.ActualWidth - expandedVolume.MaxWidth) <= pixel && expandedVolumeSlider.Opacity > .99);
            var share = expandedShareButton.Bounds;
            if (Math.Abs(SettingsCenter(expandedShareButton).X - SettingsCenter(expandedCover).X) > pixel ||
                Math.Abs(share.Y - expandedVolume.Bounds.Y) > pixel || expandedVolumeSlider.ActualWidth <= 0 ||
                expandedVolumeSlider.Bounds.Right > expandedVolume.Bounds.Right)
                throw new InvalidOperationException("Cover header did not center Share or fit the volume slider.");
            return expandedVolume.ActualWidth;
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
        void Sample() => widths.Add(expandedVolume.ActualWidth);
        Window.FrameRendered += Sample;
        Window.Activate();
        try
        {
            var openWidth = expandedVolume.MaxWidth;
            var coverPoint = new Point(expandedCover.Bounds.X + expandedCover.Bounds.Width / 2,
                expandedCover.Bounds.Y + expandedCover.Bounds.Height / 2);
            MoveLikedActionCursor(coverPoint); SendLikedActionMouse(0x200, 0, coverPoint);
            await WaitForExpandedPointerAsync(coverPoint, () => expandedCover.IsMouseOver && (expandedVolume.Parent as UIElement)?.Opacity > .99);
            var icon = new Point(expandedVolume.Bounds.X + 19, expandedVolume.Bounds.Y + 19);
            MoveLikedActionCursor(icon); SendLikedActionMouse(0x200, 0, icon);
            await WaitForExpandedPointerAsync(icon, () => expandedVolume.IsMouseOver && expandedVolume.Width == openWidth && expandedVolume.ActualWidth > openWidth - 1 && expandedVolumeSlider.Opacity > .99);
            if (widths.Count(width => width > CoverHeaderButtonSize && width < openWidth - 1) < 3 ||
                expandedVolume.Bounds.X < expandedCover.Bounds.X || expandedVolume.Bounds.Y < expandedCover.Bounds.Y)
                throw new InvalidOperationException("Volume did not unfold on the cover's top left with rendered intermediate frames.");
            var previous = volume.Value;
            var sliderPoint = new Point(expandedVolumeSlider.Bounds.X + expandedVolumeSlider.Bounds.Width * .36,
                expandedVolumeSlider.Bounds.Y + expandedVolumeSlider.Bounds.Height / 2);
            MoveLikedActionCursor(sliderPoint); SendLikedActionMouse(0x200, 0, sliderPoint);
            SendLikedActionMouse(0x201, 1, sliderPoint);
            await WaitForLikedLayoutAsync(() => expandedVolumeSlider.IsMouseCaptured);
            SendLikedActionMouse(0x202, 0, sliderPoint);
            await WaitForLikedLayoutAsync(() => !expandedVolumeSlider.IsMouseCaptured);
            if (Math.Abs(volume.Value - previous) < .1 || volume.Value != expandedVolumeSlider.Value || volumeSlider.Value != volume.Value)
                throw new InvalidOperationException("Cover volume stopped sharing the player volume binding.");
            volume.Value = previous;
            CaptureUiPreview("expanded-volume");
            var outside = new Point(1, 1);
            MoveLikedActionCursor(outside); SendLikedActionMouse(0x200, 0, outside);
            await WaitForLikedLayoutAsync(() => !expandedVolume.IsMouseOver);
            if (expandedVolume.Width != openWidth || !expandedVolumeSlider.IsEnabled)
                throw new InvalidOperationException("Volume collapsed before the hover debounce elapsed.");
            MoveLikedActionCursor(icon); SendLikedActionMouse(0x200, 0, icon);
            await WaitForExpandedPointerAsync(icon, () => expandedVolume.IsMouseOver && expandedVolume.Width == openWidth && expandedVolume.ActualWidth > openWidth - 1);
            widths.Clear();
            MoveLikedActionCursor(outside); SendLikedActionMouse(0x200, 0, outside);
            await WaitForLikedLayoutAsync(() => Math.Abs(expandedVolume.ActualWidth - 38) <= 1 / Window.DpiScale && expandedVolumeSlider.Opacity == 0);
            if (widths.Count(width => width > CoverHeaderButtonSize && width < openWidth - 1) < 3 || expandedVolumeSlider.IsEnabled)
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
        throw new InvalidOperationException($"Pointer reveal failed: cover_hover={expandedCover.IsMouseOver}, volume_hover={expandedVolume.IsMouseOver}, width={expandedVolume.ActualWidth}, opacity={expandedVolumeSlider.Opacity}");
    }

    private async Task VerifyExpandedTimelineHoverAsync()
    {
        if (expandedPositionLabel.Opacity != 0 || expandedDurationLabel.Opacity != 0)
            throw new InvalidOperationException("Expanded time labels were visible before progress hover.");
        if (!OperatingSystem.IsWindows()) return;
        if (!GetLikedActionCursor(out var originalCursor)) throw new InvalidOperationException("Could not save cursor position.");
        var labelBounds = expandedPositionLabel.Bounds;
        var frames = new List<double>();
        void Sample() => frames.Add(expandedPositionLabel.Opacity);
        Window.FrameRendered += Sample;
        try
        {
            var point = new Point(expandedProgress.Bounds.X + expandedProgress.Bounds.Width * .4,
                expandedProgress.Bounds.Y + expandedProgress.Bounds.Height / 2);
            var outside = new Point(1, 1);
            MoveLikedActionCursor(point); SendLikedActionMouse(0x200, 0, point);
            await WaitForExpandedPointerAsync(point, () => expandedPositionLabel.Opacity > .99 && expandedDurationLabel.Opacity > .99);
            MoveLikedActionCursor(outside); SendLikedActionMouse(0x200, 0, outside);
            await WaitForLikedLayoutAsync(() => !expandedProgress.IsMouseOver);
            if (expandedPositionLabel.Opacity < .99) throw new InvalidOperationException("Time labels skipped their hide debounce.");
            MoveLikedActionCursor(point); SendLikedActionMouse(0x200, 0, point);
            await WaitForExpandedPointerAsync(point, () => expandedProgress.IsMouseOver);
            SendLikedActionMouse(0x201, 1, point);
            await WaitForLikedLayoutAsync(() => expandedProgress.IsMouseCaptured);
            MoveLikedActionCursor(outside); SendLikedActionMouse(0x200, 1, outside);
            await WaitForLikedLayoutAsync(() => !expandedProgress.IsMouseOver);
            var dragStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            await WaitForLikedLayoutAsync(() => System.Diagnostics.Stopwatch.GetElapsedTime(dragStarted).TotalMilliseconds > 350);
            if (expandedPositionLabel.Opacity < .99 || expandedDurationLabel.Opacity < .99)
                throw new InvalidOperationException("Time labels disappeared during a captured progress drag.");
            SendLikedActionMouse(0x202, 0, outside);
            await WaitForLikedLayoutAsync(() => !expandedProgress.IsMouseCaptured && !seeking);
            await WaitForLikedLayoutAsync(() => expandedPositionLabel.Opacity == 0 && expandedDurationLabel.Opacity == 0);
            if (frames.Count(value => value is > 0 and < 1) < 6 || expandedPositionLabel.Bounds != labelBounds)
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
