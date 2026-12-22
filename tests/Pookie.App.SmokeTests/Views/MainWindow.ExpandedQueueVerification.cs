using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Pookie.App.Playback;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyExpandedQueueDesignAsync()
    {
        await WaitForExpandedQueueSettledAsync();
        VerifyNowPlayingAnchor();
        var source = _playerControls.Expanded.Queue.Blocks.Single(pair => pair.Value?.Key == "source");
        var playing = _playerControls.Expanded.Queue.Rows.Values.Single(row => row.Track?.Id == _playbackState.CurrentTrack?.Id);
        var heading = ((StackPanel)((Grid)source.Key.Content!).Children[1]).Children.OfType<TextBlock>().Last();
        if (Math.Abs(playing.Cover.Bounds.X - heading.Bounds.X) > 1 ||
            playing.HoverFill.Bounds.X >= heading.Bounds.X || playing.HoverFill.Bounds.Right <= playing.Duration.Bounds.Right)
            throw new InvalidOperationException("Queue row background does not extend beyond the heading alignment.");
        if (!_playerControls.Expanded.Queue.Scroll.Bounds.Contains(playing.HoverFill.Bounds) || !playing.Root.Bounds.Contains(playing.HoverFill.Bounds) ||
            !_playerControls.Expanded.Panel.Parent!.Bounds.Contains(playing.HoverFill.Bounds))
            throw new InvalidOperationException("Queue hover background escapes its row or scroll viewport and clips its rounded edges.");
        VerifyCompactTrackCorners(playing);
        ((IVisualTreeHost)_playerControls.Expanded.Queue.Scroll).VisitChildren(element =>
        {
            if (element is ScrollBar bar && (bar.Opacity != 0 || bar.IsHitTestVisible))
                throw new InvalidOperationException("Fullscreen queue scrollbar is visible or interactive.");
            return true;
        });
        var origin = _queue.QueueOriginTitle;
        var originalPage = _navigation.CurrentPage.Value;
        _navigation.CurrentPage.Value = Page.Search; _playerControls.Expanded.Queue.Refresh(_queue.State, _queue.QueueOriginTitle, _queue.QueueOriginKind);
        if (_playerControls.Expanded.Queue.Data.Single(block => block.Kind == QueueBlockKind.Source).Title != origin)
            throw new InvalidOperationException("Playback origin followed page navigation instead of the queue.");
        _navigation.CurrentPage.Value = originalPage;

        var positions = new List<double>();
        var intervals = new List<double>();
        long previousMotionFrame = 0;
        void Sample()
        {
            var previous = _playerControls.Expanded.Queue.Blocks.FirstOrDefault(pair => pair.Value?.Track?.Id == _likesState.Tracks[0].Id).Key;
            if (previous != null) positions.Add(previous.VisualY);
            if (_playerControls.Expanded.Queue.Blocks.Keys.Any(row => row.Animating))
            {
                var now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (previousMotionFrame != 0) intervals.Add(System.Diagnostics.Stopwatch.GetElapsedTime(previousMotionFrame, now).TotalMilliseconds);
                previousMotionFrame = now;
            }
            else previousMotionFrame = 0;
        }
        Window.FrameRendered += Sample;
        try
        {
            await _playback.PlayAsync(_likesState.Tracks[1]);
            await WaitForLikedLayoutAsync(() => positions.Count >= 3 && _playerControls.Expanded.Queue.Blocks.Keys.Any(row => row.Animating));
            var moving = _playerControls.Expanded.Queue.Blocks.Single(pair => pair.Value?.Track?.Id == _likesState.Tracks[0].Id).Key;
            if (!moving.Animating) throw new InvalidOperationException("Previous queue row did not start moving.");
            typeof(ItemsControl).GetMethod("InvalidateItemBindings", System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic)!.Invoke(_playerControls.Expanded.Queue.List, [true]);
            await WaitForLoginFrameAsync();
            if (!moving.Animating) throw new InvalidOperationException("Rebinding the same queue row interrupted its movement.");
            var motionProgress = _playerControls.Expanded.Queue.Animation.Progress;
            var entry = _queue.State.Current!;
            var resolvedTrack = entry.Track with { Title = entry.Track.Title + " (resolved)" };
            _queue.State.SetPreparation(entry.EntryId, PlaybackPreparation.Ready, resolvedTrack);
            _queue.RefreshQueue();
            if (_playerControls.Expanded.Queue.Animation.Progress != motionProgress || !moving.Animating)
                throw new InvalidOperationException("Resolved track metadata restarted the queue animation.");
            await WaitForLoginFrameAsync();
            var retained = _playerControls.Expanded.Queue.Blocks.Single(pair => pair.Value?.Track?.Id == _likesState.Tracks[0].Id).Key;
            if (!ReferenceEquals(retained, moving) || _playerControls.Expanded.Queue.Animation.Progress < motionProgress || !moving.Animating)
                throw new InvalidOperationException("Metadata refresh recycled an animated row or reset its shared timeline.");
            if (!_playerControls.Expanded.Queue.Rows.Values.Any(row => row.Track?.Title == resolvedTrack.Title))
                throw new InvalidOperationException("Retained queue rows did not receive resolved metadata.");
            await WaitForExpandedQueueSettledAsync();
            VerifyNowPlayingAnchor();
            if (positions.Select(y => Math.Round(y, 1)).Distinct().Count() < 4)
                throw new InvalidOperationException($"Queue advance did not animate the previous row: frames={string.Join(',', positions)}");
        }
        finally { Window.FrameRendered -= Sample; }
        intervals.Sort();
        if (intervals.Count > 0)
            Console.WriteLine($"EXPANDED_QUEUE_ADVANCE_TIMING: p95_ms={intervals[(int)((intervals.Count - 1) * .95)]:F1}; max_ms={intervals[^1]:F1}; frames={intervals.Count}");
        CaptureExpandedPanelPreview("expanded-queue-advanced");

        var offsets = new List<double>();
        void SampleScroll() => offsets.Add(_playerControls.Expanded.Queue.Scroll.VerticalOffset);
        Window.FrameRendered += SampleScroll;
        var offset = _playerControls.Expanded.Queue.Scroll.VerticalOffset;
        try
        {
            RouteSearchTestWheel(new Point(_playerControls.Expanded.Queue.List.Bounds.X + _playerControls.Expanded.Queue.List.ActualWidth * .5,
                _playerControls.Expanded.Queue.List.Bounds.Y + _playerControls.Expanded.Queue.List.ActualHeight * .5));
            if (Math.Abs(_playerControls.Expanded.Queue.Scroll.VerticalOffset - offset) > 1)
                throw new InvalidOperationException("Queue wheel input skipped directly to its target.");
            await WaitForLikedLayoutAsync(() => offsets.Select(y => Math.Round(y, 1)).Distinct().Count() >= 4 && _playerControls.Expanded.Queue.Scroll.VerticalOffset > offset + 20);
            if (_playerControls.Expanded.Queue.Scroll.VerticalOffset <= offset + 20 || offsets.Select(y => Math.Round(y, 1)).Distinct().Count() < 4)
                throw new InvalidOperationException("Fullscreen queue did not render smooth wheel scrolling.");
        }
        finally { Window.FrameRendered -= SampleScroll; }
        _navigation.SmoothScrolls[_playerControls.Expanded.Queue.Scroll].Stop();
        _playerControls.Expanded.Queue.Scroll.SetScrollOffsets(0, 1200);
        await WaitForLoginFrameAsync();
        await _playback.PlayAsync(_likesState.Tracks[2]);
        await WaitForExpandedQueueSettledAsync();
        VerifyNowPlayingAnchor();
        // The new current occurrence may be outside the realized rows.
        await _playback.PlayAsync(_likesState.Tracks[500]);
        await WaitForExpandedQueueSettledAsync();
        VerifyNowPlayingAnchor();
        await _playback.PlayAsync(_likesState.Tracks[501]);
        await WaitForExpandedQueueSettledAsync();
        VerifyNowPlayingAnchor();
        CaptureExpandedPanelPreview("expanded-queue-scrolled");
        await VerifyQueuePaletteTransitionAsync();
        await VerifyExpandedManualQueueAsync();
        await VerifyNativeQueueAdvanceAsync();
        await _playback.PlayAsync(_likesState.Tracks[^1]);
        await WaitForExpandedQueueSettledAsync();
        VerifyNowPlayingAnchor();
        _queue.SetQueue(_likesState.Tracks[0]);
        await _playback.PlayAsync(_likesState.Tracks[0]);
        await WaitForExpandedQueueSettledAsync();
        VerifyNowPlayingAnchor();
        Console.WriteLine("EXPANDED_QUEUE_DESIGN_OK: heading outsets, hidden scrollbar, retained playback origin, animated previous rows, smooth wheel scrolling and centered current occurrence through the first and last tracks");
    }

    private async Task VerifyNativeQueueAdvanceAsync()
    {
        var previous = _playbackState.AudioPlayer;
        await using var native = new Pookie.Audio.SoundFlowPlayer(silent: true);
        var intervals = new List<double>();
        long lastFrame = 0;
        void Sample()
        {
            if (!_playerControls.Expanded.Queue.Blocks.Keys.Any(row => row.Animating)) { lastFrame = 0; return; }
            var now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (lastFrame != 0) intervals.Add(System.Diagnostics.Stopwatch.GetElapsedTime(lastFrame, now).TotalMilliseconds);
            lastFrame = now;
        }
        _playbackState.AudioPlayer = native;
        Window.FrameRendered += Sample;
        try
        {
            _queue.SetQueue(_likesState.Tracks[0]);
            await _playback.PlayAsync(_likesState.Tracks[0]);
            await WaitForExpandedQueueSettledAsync();
            for (var index = 1; index <= 3; index++)
            {
                var transport = (Grid)((Grid)_playerControls.Expanded.Cover.Child!).Children[1];
                var next = ((StackPanel)transport.Children[1]).Children[2];
                RouteExpandedPointer(new Point(_playerControls.Expanded.Cover.Bounds.X + _playerControls.Expanded.Cover.Bounds.Width / 2,
                    _playerControls.Expanded.Cover.Bounds.Y + _playerControls.Expanded.Cover.Bounds.Height / 2));
                await WaitForLikedLayoutAsync(() => transport.Opacity > .999);
                RouteWaveformClick(new Point(next.Bounds.X + next.Bounds.Width / 2, next.Bounds.Y + next.Bounds.Height / 2));
                await WaitForLikedLayoutAsync(() => _playbackState.CurrentTrack?.Id == _likesState.Tracks[index].Id && _playbackState.AudioReady);
                await WaitForExpandedQueueSettledAsync();
                VerifyNowPlayingAnchor();
                if (!native.Poll().Playing || _queue.State.Current?.Track.Id != _playbackState.CurrentTrack?.Id)
                    throw new InvalidOperationException("Native audio and fullscreen queue diverged after Next on the cover.");
            }
            if (intervals.Count < 12) throw new InvalidOperationException("Native track changes did not render intermediate queue frames.");
            intervals.Sort();
            Console.WriteLine($"EXPANDED_NATIVE_QUEUE_OK: three cover Next clicks with real native decoder/device lifecycle on a silent backend; p95_ms={intervals[(int)((intervals.Count - 1) * .95)]:F1}; max_ms={intervals[^1]:F1}; frames={intervals.Count}");
        }
        finally
        {
            Window.FrameRendered -= Sample;
            await native.StopAsync();
            _playbackState.AudioPlayer = previous;
        }
    }

    private async Task WaitForExpandedQueueSettledAsync()
    {
        await WaitForLoginFrameAsync();
        var frames = 0;
        void Sample() => frames++;
        Window.FrameRendered += Sample;
        try
        {
            await WaitForLikedLayoutAsync(() => _playerControls.Expanded.Queue.Anchor == null &&
                !_playerControls.Expanded.Queue.Blocks.Keys.Any(row => row.Animating) &&
                !_playerControls.Expanded.Queue.List.IsMeasureDirty && !_playerControls.Expanded.Queue.List.IsArrangeDirty);
        }
        catch (Exception error)
        {
            var anchor = _playerControls.Expanded.Queue.Anchor == null ? null : _playerControls.Expanded.Queue.Blocks.FirstOrDefault(pair => pair.Value?.Key == _playerControls.Expanded.Queue.Anchor.Value.Key).Key;
            var ancestors = new List<string>();
            for (Element? element = _playerControls.Expanded.Queue.List; element != null; element = element.Parent)
                ancestors.Add($"{element.GetType().Name}:{element.IsMeasureDirty}/{element.IsArrangeDirty}:{(element as UIElement)?.IsVisible}");
            Console.Error.WriteLine("QUEUE_LAYOUT_CHAIN " + string.Join(" -> ", ancestors));
            Console.Error.WriteLine($"QUEUE_INNER_STATE dirty={_playerControls.Expanded.Queue.Scroll.IsMeasureDirty}/{_playerControls.Expanded.Queue.Scroll.IsArrangeDirty}, rows={string.Join(';', _playerControls.Expanded.Queue.Blocks.Where(pair => pair.Value != null).Select(pair => $"{pair.Value!.Key}:{pair.Key.IsMeasureDirty}/{pair.Key.IsArrangeDirty}:{pair.Key.Bounds}"))}");
            throw new InvalidOperationException($"Queue settle: anchor={_playerControls.Expanded.Queue.Anchor}, anchorBounds={anchor?.Bounds}, viewport={_playerControls.Expanded.Queue.Scroll.Bounds}, offset={_playerControls.Expanded.Queue.Scroll.VerticalOffset}/{SmoothScroll.Maximum(_playerControls.Expanded.Queue.Scroll)}, dirty={_playerControls.Expanded.Queue.List.IsMeasureDirty}/{_playerControls.Expanded.Queue.List.IsArrangeDirty}, moving={_playerControls.Expanded.Queue.Blocks.Keys.Count(row => row.Animating)}, following={_playerControls.Expanded.Queue.Following}, shown={_playerControls.Expanded.IsOpen}/{_playerControls.Expanded.Host.IsVisible}, mode={_playerControls.Expanded.Mode}, reveal={_playerControls.Expanded.PanelReveal}, frames={frames}.", error);
        }
        finally { Window.FrameRendered -= Sample; }
        await WaitForLoginFrameAsync();
    }

    private void VerifyNowPlayingAnchor()
    {
        var entryId = _queue.State.Current!.EntryId;
        var playing = _playerControls.Expanded.Queue.Rows.Values.SingleOrDefault(row => row.Track != null && row.EntryId == entryId);
        var center = _playerControls.Expanded.Queue.Scroll.Bounds.Center;
        // At 125% DPI one physical pixel is 0.8 DIP. Subtracting two
        // positions can turn that into 1.0000000000000142 pixels.
        if (playing == null || Math.Abs(playing.HoverFill.Bounds.Center.Y - center.Y) * Window.DpiScale > 1 + 1e-9 ||
            _playerControls.Expanded.Queue.Scroll.HitTest(center) is not { } hit || hit != playing.Root && !playing.Root.IsAncestorOf(hit))
            throw new InvalidOperationException($"Current queue entry {entryId} is off center: row={playing?.HoverFill.Bounds}, viewport={_playerControls.Expanded.Queue.Scroll.Bounds}, offset={_playerControls.Expanded.Queue.Scroll.VerticalOffset}.");
    }

    private async Task VerifyQueuePaletteTransitionAsync()
    {
        var palette = _playerControls.Expanded.Backdrop.Source;
        var original = palette.Target;
        var rendered = new HashSet<PlayerPalette>();
        var stale = 0;
        var backdropTextures = new HashSet<object>();
        var fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var baseField = typeof(PlayerBackdrop).GetField("rasterImage", fields)!;
        var fadeField = typeof(QueueEdgeFade).GetField("image", fields)!;
        var fadeTextures = new HashSet<object>();
        object? lastRaster = null;
        var pixelMismatch = 0;
        var nativeStages = new HashSet<int>();
        string? nativeMismatch = null;
        var nativeSupported = OperatingSystem.IsLinux() || OperatingSystem.IsWindows();
        var interruptedTarget = new PlayerPalette(Color.FromRgb(20, 35, 65), Color.FromRgb(20, 28, 50), Color.FromRgb(18, 25, 36));
        var settledReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Color[] settled = [];
        var waitingForSettled = false;
        void Sample()
        {
            if (!palette.Running)
            {
                if (waitingForSettled && palette.Target == interruptedTarget)
                {
                    settled = nativeSupported ? SamplePresentedBackdropPixels() : [];
                    settledReady.TrySetResult();
                }
                return;
            }
            rendered.Add(_playerControls.Expanded.Queue.Fade.RenderedPalette);
            if (_playerControls.Expanded.Queue.Fade.RenderedGradient != palette.CurrentGradient) stale++;
            lastRaster = baseField.GetValue(palette);
            if (lastRaster is { } texture) backdropTextures.Add(texture);
            if (fadeField.GetValue(_playerControls.Expanded.Queue.Fade) is { } fade) fadeTextures.Add(fade);
            var stage = (int)(palette.BlendAmount * 8);
            if (nativeSupported && nativeStages.Add(stage))
            {
                var native = SamplePresentedBackdropPixels();
                for (var i = 0; i < native.Length; i++)
                {
                    var expected = palette.CurrentGradient.Sample((i + .5) / native.Length);
                    if (Math.Abs(native[i].R - expected.X) > 2 || Math.Abs(native[i].G - expected.Y) > 2 || Math.Abs(native[i].B - expected.Z) > 2)
                        nativeMismatch ??= $"blend={palette.BlendAmount:F3}, expected={expected}, presented={native[i]}, sample={i}";
                }
            }
            var pixels = SampleExpandedBackdropPixels();
            for (var i = 0; i < pixels.Length; i++)
            {
                var expected = palette.CurrentGradient.Sample((i + .5) / pixels.Length);
                if (Math.Abs(pixels[i].R - expected.X) > 2 || Math.Abs(pixels[i].G - expected.Y) > 2 || Math.Abs(pixels[i].B - expected.Z) > 2)
                    pixelMismatch++;
            }
            var edges = SampleExpandedBackdropPixels(includeQueueFade: true);
            for (var i = 0; i < edges.Length; i++)
            {
                var x = _playerControls.Expanded.Queue.Fade.Bounds.X - _playerControls.Expanded.Backdrop.Bounds.X + (i + .5) / edges.Length * _playerControls.Expanded.Queue.Fade.Bounds.Width;
                var expected = palette.CurrentGradient.Sample(x / _playerControls.Expanded.Backdrop.ActualWidth);
                if (Math.Abs(edges[i].R - expected.X) > 2 || Math.Abs(edges[i].G - expected.Y) > 2 || Math.Abs(edges[i].B - expected.Z) > 2)
                    pixelMismatch++;
            }
        }
        // FrameRendered may describe the kept underlay before frequently
        // changing roots are drawn above it. Observe the completed native frame.
        Point? originalPosition = null;
        WindowPresentation.FramePresented(Window) += Sample;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (!ProbeSetWindowPos(Window.Handle, -1, 0, 0, 0, 0, 0x53))
                    throw new InvalidOperationException("Could not expose the native palette probe window.");
                originalPosition = await ExposeBottomEdgeAsync();
            }
            Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            palette.SetPalette(new(Color.FromRgb(65, 22, 30), Color.FromRgb(50, 18, 35), Color.FromRgb(32, 18, 28)));
            await WaitForLikedLayoutAsync(() => rendered.Count >= 4 && palette.BlendAmount > .2 && palette.CurrentGradient != PlayerGradient.FromPalette(original));
            nativeStages.Clear();
            waitingForSettled = true; palette.SetPalette(interruptedTarget);
            await settledReady.Task.WaitAsync(TimeSpan.FromSeconds(5), _runtime.Lifetime.Token);
            if (rendered.Count < 4 || stale != 0 || _playerControls.Expanded.Queue.Fade.RenderedPalette != palette.Target)
                throw new InvalidOperationException($"Queue edge fades did not follow the live background palette: intermediate={rendered.Count}, stale={stale}");
            if (backdropTextures.Count != 1)
                throw new InvalidOperationException($"Player replaced its gradient image {backdropTextures.Count} times during animation.");
            if (fadeTextures.Count != 1)
                throw new InvalidOperationException($"Queue edge fades replaced their texture {fadeTextures.Count} times during color animation.");
            if (lastRaster == null || !ReferenceEquals(lastRaster, baseField.GetValue(palette)))
                throw new InvalidOperationException("Completing the color transition replaced the displayed raster.");
            for (var i = 0; i < settled.Length; i++)
            {
                var expected = PlayerGradient.FromPalette(palette.Target).Sample((i + .5) / settled.Length);
                if (Math.Abs(settled[i].R - expected.X) > 2 || Math.Abs(settled[i].G - expected.Y) > 2 || Math.Abs(settled[i].B - expected.Z) > 2)
                    throw new InvalidOperationException($"Settled backdrop pixels differ from the transition target: sample={i}, expected={expected}, presented={settled[i]}, current={palette.CurrentGradient}, target={palette.Target}, bounds={_playerControls.Expanded.Backdrop.Bounds}, queue={_playerControls.Expanded.Queue.Fade.Bounds}.");
            }
            if (pixelMismatch != 0)
                throw new InvalidOperationException($"Rendered backdrop pixels disagreed with the displayed transition in {pixelMismatch} samples.");
            if (nativeMismatch != null)
                throw new InvalidOperationException("Presented background differed from the animation: " + nativeMismatch);
            if (nativeSupported && nativeStages.Count < 3)
                throw new InvalidOperationException("Native palette probe did not capture multiple intermediate frames after the interruption.");
        }
        finally
        {
            WindowPresentation.FramePresented(Window) -= Sample;
            if (originalPosition is { } restore) Window.Position = restore;
            palette.SetPalette(original);
            await WaitForLikedLayoutAsync(() => !palette.Running);
            await WaitForLoginFrameAsync();
        }
        Console.WriteLine($"EXPANDED_QUEUE_PALETTE_OK: presented and GPU-rendered backdrop/edge pixels match intermediate/settled colors and an interrupted transition; native={nativeSupported}, retained images: backdrop={backdropTextures.Count}, edges={fadeTextures.Count}, color frames={rendered.Count}");
    }

    private Color[] SamplePresentedBackdropPixels()
    {
        var result = new Color[5];
        var bounds = _playerControls.Expanded.Backdrop.Bounds;
        var y = Math.Min(bounds.Bottom, Window.ClientSize.Height) - 8 / Window.DpiScale;
        if (OperatingSystem.IsLinux())
        {
            var display = XOpenDisplay(0);
            if (display == 0) throw new InvalidOperationException("No X11 display for presented palette verification.");
            try
            {
                for (var i = 0; i < result.Length; i++)
                {
                    var pixel = ReadNativeChatVideoPixel(display, new Point(bounds.X + (i + .5) / result.Length * bounds.Width, y));
                    result[i] = Color.FromRgb((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel);
                }
            }
            finally { XCloseDisplay(display); }
        }
        else if (OperatingSystem.IsWindows())
        {
            if (ProbeDwmFlush() < 0) throw new InvalidOperationException("Could not synchronize the presented palette frame.");
            var dc = ProbeGetDC(0);
            try
            {
                for (var i = 0; i < result.Length; i++)
                {
                    var point = Window.ClientToScreen(new Point(bounds.X + (i + .5) / result.Length * bounds.Width, y));
                    var pixel = ProbeGetPixel(dc, (int)Math.Round(point.X), (int)Math.Round(point.Y));
                    if (pixel == uint.MaxValue)
                        throw new InvalidOperationException($"Palette sample outside the visible window, screen={point}, " +
                            $"origin={Window.ClientToScreen(Point.Zero)}, client={Window.ClientSize}, backdrop={bounds}, dpi={Window.DpiScale}.");
                    result[i] = Color.FromRgb((byte)pixel, (byte)(pixel >> 8), (byte)(pixel >> 16));
                }
            }
            finally { ProbeReleaseDC(0, dc); }
        }
        else throw new PlatformNotSupportedException("Native palette readback is implemented for X11 and Windows; GPU color checks remain available on other platforms.");
        return result;
    }

    private Color[] SampleExpandedBackdropPixels(bool includeQueueFade = false)
    {
        var bounds = includeQueueFade ? _playerControls.Expanded.Queue.Fade.Bounds : _playerControls.Expanded.Backdrop.Bounds;
        var width = (int)Math.Ceiling(bounds.Width * Window.DpiScale);
        using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.Offscreen(width, 1, Window.DpiScale));
        using var viewport = WindowPresentation.CaptureViewport(surface);
        using var context = Window.GraphicsFactory.CreateContext(surface);
        context.BeginFrame(surface);
        context.Translate(-bounds.X, -bounds.Y);
        _playerControls.Expanded.Backdrop.Render(context);
        if (includeQueueFade) _playerControls.Expanded.Queue.Fade.Render(context);
        context.EndFrame();
        var pixels = new byte[width * 4];
        if (!Window.GraphicsFactory.TryReadPixels(surface, pixels, width * 4))
            throw new InvalidOperationException("Could not read the GPU-rendered backdrop probe.");
        var result = new Color[5];
        for (var i = 0; i < result.Length; i++)
        {
            var offset = Math.Min(width - 1, (int)((i + .5) / 5 * width)) * 4;
            result[i] = Color.FromRgb(pixels[offset + 2], pixels[offset + 1], pixels[offset]);
        }
        return result;
    }

    private async Task VerifyExpandedManualQueueAsync()
    {
        var first = _queue.State.Enqueue(_likesState.Tracks[1]);
        var second = _queue.State.Enqueue(_likesState.Tracks[1]);
        _queue.RefreshQueue();
        await WaitForLikedLayoutAsync(() => _playerControls.Expanded.Queue.Rows.Values.Any(row => row.EntryId == first.EntryId && row.Root.ActualHeight > 0) &&
            _playerControls.Expanded.Queue.Rows.Values.Any(row => row.EntryId == second.EntryId && row.Root.ActualHeight > 0));
        if (_playerControls.Expanded.Queue.Data.Select(block => block.Key).Distinct().Count() != _playerControls.Expanded.Queue.Data.Length)
            throw new InvalidOperationException("Manual duplicate rows shared keys.");
        var offset = _playerControls.Expanded.Queue.Scroll.VerticalOffset;
        var selected = _queue.State.Current!.EntryId;
        await WaitForExpandedQueueSettledAsync();
        CaptureExpandedPanelPreview("expanded-manual-queue");
        _rowState.Menu.ChangeManualQueue(_queue.State.ClearManual);
        await WaitForLikedLayoutAsync(() => _queue.State.Snapshot.ManualUpcoming.Count == 0);
        if (_queue.State.Current.EntryId != selected || Math.Abs(_playerControls.Expanded.Queue.Scroll.VerticalOffset - offset) > 2)
            throw new InvalidOperationException("Clearing manual entries changed the current track or viewport.");

        var origin = _queue.State.Context!;
        _queue.StartQueueContext(origin with { NextHref = "fixture-page" }, _likesState.Tracks.ToArray(), _playbackState.CurrentTrack!);
        await _playback.PlayAsync(_playbackState.CurrentTrack!);
        await WaitForExpandedQueueSettledAsync();
        VerifyNowPlayingAnchor();
        RouteSearchTestWheel(_playerControls.Expanded.Queue.Scroll.Bounds.Center);
        await WaitForLikedLayoutAsync(() => !_navigation.SmoothScrolls[_playerControls.Expanded.Queue.Scroll].IsRunning);
        _playerControls.Expanded.Queue.Scroll.SetScrollOffsets(0, 400);
        await WaitForLoginFrameAsync();
        offset = _playerControls.Expanded.Queue.Scroll.VerticalOffset;
        _queue.State.Append(_queue.State.SourceVersion, "fixture-page", new([_likesState.Tracks[0]], null));
        _queue.RefreshQueue();
        await WaitForLoginFrameAsync();
        if (Math.Abs(_playerControls.Expanded.Queue.Scroll.VerticalOffset - offset) > 2)
            throw new InvalidOperationException("Appending a source page pulled the expanded queue back to now-playing.");
        _playerControls.Expanded.TogglePanel(PlayerPanel.Queue);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.PanelAnimation.IsRunning);
        _playerControls.Expanded.TogglePanel(PlayerPanel.Queue);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.PanelAnimation.IsRunning);
        VerifyNowPlayingAnchor();
        Console.WriteLine("EXPANDED_MANUAL_QUEUE_OK: duplicate occurrence keys, edits preserve current/viewport, and source pagination preserves a scrolled viewport");
    }

    private void VerifyCompactTrackCorners(CompactTrackRow row)
    {
        var bounds = row.HoverFill.Bounds;
        var scale = Window.DpiScale;
        using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(
            (int)Math.Ceiling(bounds.Width * scale), (int)Math.Ceiling(bounds.Height * scale), scale));
        using var context = Window.GraphicsFactory.CreateContext(surface);
        context.BeginFrame(surface);
        context.FillRectangle(new Rect(0, 0, bounds.Width, bounds.Height), Color.FromRgb(24, 24, 24));
        context.Translate(-bounds.X, -bounds.Y);
        // Render the real clipping ancestor, not just the border: an individually
        // rounded fill can still lose its corners at the panel's viewport edge.
        var cachedRows = _playerControls.Expanded.Queue.Blocks.Keys.Select(motion => (UIElement)motion.Content!).ToArray();
        var caches = cachedRows.Select(element => element.CacheMode).ToArray();
        try
        {
            // CPU reference surfaces cannot read the native GPU row caches.
            foreach (var element in cachedRows) element.CacheMode = null;
            ((UIElement)_playerControls.Expanded.Panel.Parent!).Render(context);
        }
        finally
        {
            for (var i = 0; i < cachedRows.Length; i++) cachedRows[i].CacheMode = caches[i];
        }
        context.EndFrame();
        var cpu = (ICpuPixelSurface)surface;
        var pixels = cpu.GetReadOnlyPixelSpan();
        var x = (int)(.5 * scale); var top = (int)(.5 * scale); var middle = (int)(bounds.Height / 2 * scale);
        if (pixels[middle * cpu.StrideBytes + x * 4 + 2] < 35 || pixels[top * cpu.StrideBytes + x * 4 + 2] > 27)
            throw new InvalidOperationException("Compact track hover background lost its rounded corners or visible horizontal inset.");
    }
}
