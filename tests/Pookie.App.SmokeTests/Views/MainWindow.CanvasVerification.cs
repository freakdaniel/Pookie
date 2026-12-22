using System.Diagnostics;
using System.Net;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Pookie.App.Playback;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private CancellationTokenSource? canvasDownload => _canvas.PlayerCanvas?.Request;
    private byte[]? canvasBytes => _canvas.PlayerCanvas?.Bytes;
    private long? canvasCachedTrack => _canvas.PlayerCanvas is { Request: null } clip ? clip.Id : null;

    private async Task VerifyCanvasAsync()
    {
        var probe = Environment.GetEnvironmentVariable("POOKIE_CANVAS_PROBE");
        var network = probe is "network" or "network-ru" or "network-dynasty";
        if (int.TryParse(Environment.GetEnvironmentVariable("POOKIE_PLAYER_PROBE_FPS"), out var cap) && cap > 0)
            Application.Current.RenderLoopSettings.TargetFps = cap;
        using var handler = new CanvasFixture(probe == "fixture-wide");
        using var local = new HttpClient(handler);
        var track = _playbackState.CurrentTrack! with
        {
            Sharing = "public", Title = "Kill Bill", Duration = 153946,
            PublisherMetadata = new() { Artist = "SZA", Isrc = "USRC12204584" }
        };
        var canvas = _playerControls.Expanded.Backdrop.Canvas;
        _playerControls.Expanded.SetOpen(true);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning && !_playerControls.Backdrop.Running);
        Console.WriteLine($"CANVAS_SETUP {_lifecycle.Display} playing={_playbackState.IsPlaying.Value}");
        var coverSource = _playerControls.Expanded.Artwork.Source;
        var coverBounds = _playerControls.Expanded.Artwork.Bounds;
        void CheckCover()
        {
            if (_playerControls.Expanded.Artwork.Source != coverSource || _playerControls.Expanded.Artwork.Bounds != coverBounds ||
                _playerControls.Expanded.Artwork.Opacity != 1 || !_playerControls.Expanded.Cover.ClipToBounds || !_playerControls.Expanded.Artwork.IsVisible)
                throw new InvalidOperationException("Canvas changed the track cover.");
        }
        await MeasureCanvasAsync("still");
        await MeasureCanvasAsync("still-queue", () => _playerControls.Expanded.TogglePanel(PlayerPanel.Queue));
        _playerControls.Expanded.TogglePanel(PlayerPanel.Queue);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.PanelAnimation.IsRunning);
        using var live = new HttpClient(new ShotRequests(null)) { Timeout = _runtime.Http.Timeout };
        _canvas.CanvasClient = new CanvasClient(network ? live : local);
        _playbackState.CurrentTrack = track with { Sharing = "private" };
        _canvas.RefreshCanvas();
        if (canvasDownload != null || _canvas.CanvasPlayback != null) throw new InvalidOperationException("Private metadata sent to a Canvas service.");
        _playbackState.CurrentTrack = probe switch
        {
            // The text hit has no video. A second release with its ISRC does.
            "network-ru" => track with
            {
                Title = "Дорадура", Duration = 134034, FullDuration = 134034,
                PublisherMetadata = new() { Artist = "Дора" }, Media = null
            },
            // SoundCloud and Spotify assigned different ISRCs to this duet.
            "network-dynasty" => track with
            {
                Title = "ДИНАСТИЯ", Duration = 150558, FullDuration = 150511,
                PublisherMetadata = new() { Artist = "VILLIAN & madk1d", Isrc = "QZMHL2662110" }, Media = null
            },
            _ => track
        };
        _canvas.RefreshCanvas();
        if (!network) await handler.Downloading.Task.WaitAsync(TimeSpan.FromSeconds(4));
        CheckCover();
        if (canvas.Amount != 0)
            throw new InvalidOperationException("Artwork faded before the first video frame.");
        if (!network) CaptureUiPreview("canvas-before");
        handler.Release.TrySetResult();
        await WaitForLikedLayoutAsync(() => canvas.Amount > 0 || canvasDownload == null && _canvas.CanvasPlayback == null, network ? 35000 : 22000);
        if (_canvas.CanvasFrame == 0 || canvas.Amount <= 0 || !_playerControls.Expanded.Layout.ReduceMotion && canvas.Amount >= 1)
            throw new InvalidOperationException($"Missing Canvas reveal, frame={_canvas.CanvasFrame}, amount={canvas.Amount}.");
        CheckCover();
        await MeasureCanvasAsync("first-frame-fade", duration: 460);
        await WaitForLikedLayoutAsync(() => canvas.Amount == 1);
        CheckCover();
        if (!network) CaptureUiPreview("canvas-playing");
        var session = _canvas.CanvasSession!;
        var length = session.Snapshot().Length;
        Console.WriteLine($"CANVAS_STARTED frame={_canvas.CanvasFrame} ms={length} bytes={canvasBytes?.Length}");
        await MeasureCanvasAsync("video");
        await MeasureCanvasAsync("queue", () => _playerControls.Expanded.TogglePanel(PlayerPanel.Queue));
        if (!network) CaptureExpandedPanelPreview("canvas-queue");
        _playerControls.Expanded.TogglePanel(PlayerPanel.Queue);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.PanelAnimation.IsRunning);
        _playback.SetPlaybackPaused(true);
        _playback.SetPlaybackPaused(false);
        _playback.SetPlaybackPaused(true);
        await Task.Delay(250);
        var pausedFrame = _canvas.CanvasFrame;
        await Task.Delay(350);
        if (_canvas.CanvasFrame != pausedFrame || canvas.Amount != 1 || session.Snapshot().Playing)
            throw new InvalidOperationException("Canvas did not freeze with the paused track.");
        VerifyCanvasBarTransition();
        _playback.SetPlaybackPaused(false);
        var resumed = _canvas.CanvasFrame;
        var previousFrame = 0L;
        var longestGap = 0d;
        void ObserveLoop()
        {
            var now = Stopwatch.GetTimestamp();
            if (previousFrame != 0) longestGap = Math.Max(longestGap, Stopwatch.GetElapsedTime(previousFrame, now).TotalMilliseconds);
            previousFrame = now;
        }
        canvas.Changed += ObserveLoop;
        try { await Task.Delay((int)Math.Clamp(length + 600, 2600, 9000)); }
        finally { canvas.Changed -= ObserveLoop; }
        Console.WriteLine($"CANVAS_LOOP frames={_canvas.CanvasFrame - resumed} max_video_gap_ms={longestGap:F2} state={session.Snapshot()}");
        if (session != _canvas.CanvasSession || canvas.Amount != 1 || _canvas.CanvasFrame < resumed + 15 || !session.Snapshot().Playing)
            throw new InvalidOperationException($"Canvas did not loop. frames={_canvas.CanvasFrame} resumed={resumed} state={session.Snapshot()}");
        _playerControls.Expanded.SetOpen(false);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Host.IsVisible && _canvas.CanvasCleanup.IsCompleted);
        if (_canvas.CanvasSession != null || canvas.Amount != 0)
            throw new InvalidOperationException("Closed player retained video.");
        _playerControls.Expanded.SetOpen(true);
        await WaitForLikedLayoutAsync(() => canvas.Amount == 1);
        if (!network && handler.Downloads != 1) throw new InvalidOperationException("Reopening downloaded the same Canvas twice.");
        Console.WriteLine($"CANVAS_REOPEN frame={_canvas.CanvasFrame}");
        _canvas.CanvasClient = new CanvasClient(local);
        await _playback.PlayAsync(_likesState.Tracks[1] with { Sharing = "public", PublisherMetadata = new() { Isrc = "USRC12100000" } });
        await WaitForLikedLayoutAsync(() => canvas.Amount == 0 && _canvas.CanvasSession == null);
        await WaitForLikedLayoutAsync(() => canvasCachedTrack == _likesState.Tracks[1].Id && canvasBytes == null);
        using var delayed = new CanvasFixture();
        using var delayedClient = new HttpClient(delayed);
        _canvas.CanvasClient = new CanvasClient(delayedClient);
        await _playback.PlayAsync(track);
        await delayed.Downloading.Task.WaitAsync(TimeSpan.FromSeconds(4));
        await _playback.PlayAsync(_likesState.Tracks[2] with { Sharing = "private" });
        await delayed.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(4));
        delayed.Release.TrySetResult();
        await Task.Delay(350);
        if (_canvas.CanvasSession != null || canvas.Amount != 0 || canvasDownload != null || _canvas.CanvasPlayback != null || canvasCachedTrack == track.Id)
            throw new InvalidOperationException("Superseded Canvas reached the player.");

        _playerControls.Expanded.SetOpen(false);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Host.IsVisible && _canvas.CanvasCleanup.IsCompleted);
        using var prefetch = new CanvasFixture();
        using var prefetchHttp = new HttpClient(prefetch);
        _canvas.CanvasClient = new CanvasClient(prefetchHttp);
        await _playback.PlayAsync(track);
        await prefetch.Downloading.Task.WaitAsync(TimeSpan.FromSeconds(4));
        var pending = canvasDownload;
        if (pending == null || _canvas.CanvasPlayback != null || _canvas.CanvasSession != null)
            throw new InvalidOperationException("Compact player should only download the clip.");
        _playerControls.Expanded.SetOpen(true);
        await WaitForLikedLayoutAsync(() => _playerControls.Expanded.Reveal == 1 && !_playerControls.Expanded.Animation.IsRunning);
        _playerControls.Expanded.SetOpen(false);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Host.IsVisible);
        if (canvasDownload != pending || prefetch.Cancelled.Task.IsCompleted || prefetch.Downloads != 1)
            throw new InvalidOperationException("Opening or closing interrupted a shared download.");
        prefetch.Release.TrySetResult();
        await WaitForLikedLayoutAsync(() => canvasCachedTrack == track.Id && canvasBytes != null);
        await WaitForLikedLayoutAsync(() => _canvas.CanvasSession != null && _canvas.CanvasFrame != 0 && !_canvas.CanvasSession.Snapshot().Playing);
        var prepared = _canvas.CanvasSession!;
        var warmFrame = _canvas.CanvasFrame;
        _playback.SetPlaybackPaused(true);
        _playback.SetPlaybackPaused(false);
        await Task.Delay(250);
        if (prepared.Snapshot().Playing || _canvas.CanvasFrame != warmFrame || canvas.Amount != 0)
            throw new InvalidOperationException("Hidden player did not stay paused at its first frame.");
        _playerControls.Expanded.SetOpen(true);
        await WaitForLikedLayoutAsync(() => canvas.Amount == 1);
        if (prefetch.Downloads != 1 || _canvas.CanvasSession != prepared || _canvas.CanvasFrame == 0)
            throw new InvalidOperationException("Opening did not reuse the prefetched video.");
        _queue.EndPlayback();
        await WaitForLikedLayoutAsync(() => canvas.Amount == 0 && _canvas.CanvasCleanup.IsCompleted);
        if (_canvas.CanvasSession != null || _canvas.CanvasPlayback != null || canvasBytes != null || canvasDownload != null)
            throw new InvalidOperationException("End of playback retained the video.");
        if (OperatingSystem.IsLinux() && !_playerControls.Expanded.Layout.ReduceMotion && Environment.GetEnvironmentVariable("POOKIE_HANDOFF_PROBE") == "1")
            await VerifyPlayerHandoffAsync();
        Console.WriteLine("CANVAS_PREFETCH_OK: compact download, cancellation, close while loading, cache reuse, teardown");
        Console.WriteLine("CANVAS_UI_OK: first frame, loop, pause, reopen, unchanged cover, private, missing and stale video");
    }

    private void VerifyCanvasBarTransition()
    {
        var reduced = _playerControls.Expanded.Layout.ReduceMotion;
        try
        {
            // Hold the same decoded frame and inspect the expanded layer alone.
            // A transparent strip here would expose the unrelated compact gradient.
            _playerControls.Expanded.Layout.ReduceMotion = false;
            var height = (int)Math.Ceiling(_playerControls.Expanded.Host.ActualHeight * Window.DpiScale);
            var bar = (int)Math.Round((_playerControls.Expanded.Backdrop.CompactTop - _playerControls.Expanded.Host.Bounds.Y) * Window.DpiScale);
            if (bar <= 0 || bar >= height - 1) throw new InvalidOperationException("Missing compact player bounds.");
            foreach (var reveal in new[] { .31, .62, .98, .85, .45, .2 })
            {
                _playerControls.Expanded.ApplyReveal(reveal);
                var pixels = CaptureSectionButton(_playerControls.Expanded.Host);
                var stride = pixels.Length / height;
                var x = (int)(_playerControls.Expanded.Host.ActualWidth * .93 * Window.DpiScale) * 4;
                var edge = bar * stride + x;
                var bottomAlpha = pixels[(height - 2) * stride + x + 3];
                if (_shellControls.PlayerContentFrame.Opacity > 0)
                {
                    if (bottomAlpha != 0 || _playerControls.Expanded.Backdrop.Canvas.Amount != 0)
                        throw new InvalidOperationException("Canvas covered visible compact controls.");
                    continue;
                }
                if (_playerControls.Expanded.Backdrop.Canvas.Amount <= 0 || bottomAlpha != 255)
                    throw new InvalidOperationException($"Canvas did not reach the bottom at {reveal}.");
                for (var channel = 0; channel < 4; channel++)
                    if (Math.Abs(pixels[edge + channel] - pixels[edge - stride + channel]) > 2)
                        throw new InvalidOperationException($"Canvas colour seam at {reveal}.");
            }
            Console.WriteLine("CANVAS_BAR_OK: continuous video through the compact strip in both directions");
        }
        finally { _playerControls.Expanded.Layout.ReduceMotion = reduced; _playerControls.Expanded.ApplyReveal(1); }
    }

    private async Task VerifyPlayerHandoffAsync()
    {
        _playerControls.Expanded.SetOpen(false);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Host.IsVisible);
        await Task.Delay(250);
        var connection = XOpenDisplay(0);
        if (connection == 0) throw new InvalidOperationException("Need an X11 window for the handoff check.");
        var original = Window.WindowSize;
        try
        {
            byte[] Sample()
            {
                var width = (uint)_lifecycle.Display.RenderWidth;
                var height = (uint)(96 * Window.DpiScale);
                var image = ChatXGetImage(connection, Window.Handle, 0, 0, width, height, nuint.MaxValue, 2);
                if (image == 0) throw new InvalidOperationException("No native page image.");
                var pixels = new List<byte>();
                try
                {
                    for (int y = 0; y < height; y += 3)
                        for (int x = 0; x < width; x += 3)
                            pixels.Add((byte)(ChatXGetPixel(image, x, y) & 255));
                    return pixels.ToArray();
                }
                finally { ChatXDestroyImage(image); }
            }
            var before = Sample();
            if (before.Max() - before.Min() < 60) throw new InvalidOperationException("No contrasting navigation controls.");
            _playerControls.Expanded.SetOpen(true);
            await WaitForLikedLayoutAsync(() => _identity.Workspace.PageImage.Source != null && _playerControls.Expanded.Reveal > .34);
            var during = Sample();
            _playerControls.Expanded.SetOpen(false);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Host.IsVisible);
            if (_identity.Workspace.PageImage.Source != null) throw new InvalidOperationException("Reversal retained the page.");
            var after = Sample();
            static double Difference(byte[] a, byte[] b) => a.Zip(b, (x, y) => Math.Abs(x - y)).Average();
            Console.WriteLine($"HANDOFF_PIXELS during={Difference(before, during):F3} after={Difference(before, after):F3}");
            if (Difference(before, during) > 1 || Difference(before, after) > 1)
                throw new InvalidOperationException("The visible part of the page changed during expansion.");
            _playerControls.Expanded.SetOpen(true);
            await WaitForLikedLayoutAsync(() => _identity.Workspace.PageImage.Source != null);
            var size = Window.ClientSize;
            Window.WindowSize = WindowSize.Resizable(size.Width + 90, size.Height, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => Window.ClientSize != size && _identity.Workspace.PageImage.Source == null);
            _playerControls.Expanded.SetOpen(false);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Host.IsVisible);
            Console.WriteLine("HANDOFF_RESIZE_OK");
        }
        finally { Window.WindowSize = original; XCloseDisplay(connection); }
    }

    private async Task MeasureCanvasAsync(string stage, Action? start = null, int duration = 1250, Func<Task>? during = null)
    {
        var work = new List<double>();
        var gaps = new List<double>();
        var worst = (gap: 0d, index: 0, render: 0d, present: 0d, layout: 0d, gc: false);
        var last = 0L;
        void Presented()
        {
            var now = Stopwatch.GetTimestamp();
            if (last != 0) gaps.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
            last = now;
            var stats = Window.LastFramePerformanceStats;
            if (!stats.IsEmpty) work.Add(stats.FrameMs);
            if (gaps.Count > 0 && gaps[^1] > worst.gap)
                worst = (gaps[^1], gaps.Count, stats.RenderBodyMs, stats.PresentMs, stats.LayoutMs,
                    stats.Gen0Collections + stats.Gen1Collections + stats.Gen2Collections > 0);
        }
        var pulse = new AnimationClock(during == null ? TimeSpan.FromMilliseconds(duration + 50) : TimeSpan.FromSeconds(90), Easing.Linear)
            { TickCallback = _ => { if (_playerControls.Expanded.IsOpen) _playerControls.Expanded.Progress.InvalidateVisual(); else _shellControls.PlayerContentFrame.InvalidateVisual(); } };
        WindowPresentation.FramePresented(Window) += Presented;
        try
        {
            start?.Invoke();
            pulse.Start();
            if (during == null) await Task.Delay(duration);
            else
            {
                last = Stopwatch.GetTimestamp();
                await during();
            }
        }
        finally { pulse.Stop(); WindowPresentation.FramePresented(Window) -= Presented; }
        static double P95(List<double> values) => values.Count == 0 ? 0 : values.Order().ElementAt((int)Math.Ceiling(values.Count * .95) - 1);
        Console.WriteLine($"CANVAS_STAGE {stage} frames={gaps.Count} work_p95_ms={P95(work):F2} work_max_ms={work.DefaultIfEmpty().Max():F2} interval_p95_ms={P95(gaps):F2} max_ms={worst.gap:F2} over10={gaps.Count(x => x > 10)} video_frame={_canvas.CanvasFrame}");
        if (during != null)
            Console.WriteLine($"PREFETCH_PEAK index={worst.index} render_ms={worst.render:F2} present_ms={worst.present:F2} layout_ms={worst.layout:F2} gc={worst.gc}");
    }

    private sealed class CanvasFixture(bool wide = false) : HttpMessageHandler
    {
        internal readonly TaskCompletionSource Downloading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Downloads;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "api.reccobeats.com")
                return new(HttpStatusCode.OK) { Content = new StringContent(uri.Query == "?ids=USRC12204584"
                    ? """{"content":[{"isrc":"USRC12204584","href":"https://open.spotify.com/track/3OHfY25tqY28d16oZczHc8"}]}"""
                    : """{"content":[]}""") };
            if (uri.Host is "tools.wallstream.com" or "api.music.yandex.net" or "itunes.apple.com") return new(HttpStatusCode.NotFound);
            if (uri.Host == "canvas.auramusic.site")
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"trackId":"3OHfY25tqY28d16oZczHc8","canvasUrl":"https://canvaz.scdn.co/fixture.mp4"}""") };
            if (uri.Host != "canvaz.scdn.co") throw new InvalidOperationException("Unexpected Canvas URL.");
            Downloads++;
            Downloading.TrySetResult();
            try { await Release.Task.WaitAsync(token); }
            catch (OperationCanceledException) { Cancelled.TrySetResult(); throw; }
            var content = new StreamContent(typeof(MainWindow).Assembly.GetManifestResourceStream(
                wide ? "Pookie.TestFixtures.Media.chat-video.mp4" : "Pookie.TestFixtures.Media.chat-video-portrait.mp4")!);
            content.Headers.ContentType = new("video/mp4");
            return new(HttpStatusCode.OK) { Content = content };
        }
    }
}
