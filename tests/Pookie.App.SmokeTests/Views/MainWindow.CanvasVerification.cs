using System.Diagnostics;
using System.Net;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Pookie.App.Playback;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private CancellationTokenSource? canvasDownload => playerCanvas?.Request;
    private byte[]? canvasBytes => playerCanvas?.Bytes;
    private long? canvasCachedTrack => playerCanvas is { Request: null } clip ? clip.Id : null;

    private async Task VerifyCanvasAsync()
    {
        var probe = Environment.GetEnvironmentVariable("POOKIE_CANVAS_PROBE");
        var network = probe is "network" or "network-ru" or "network-dynasty";
        if (int.TryParse(Environment.GetEnvironmentVariable("POOKIE_PLAYER_PROBE_FPS"), out var cap) && cap > 0)
            Application.Current.RenderLoopSettings.TargetFps = cap;
        using var handler = new CanvasFixture(probe == "fixture-wide");
        using var local = new HttpClient(handler);
        var track = current! with
        {
            Sharing = "public", Title = "Kill Bill", Duration = 153946,
            PublisherMetadata = new() { Artist = "SZA", Isrc = "USRC12204584" }
        };
        var canvas = fullPlayer.Backdrop.Canvas;
        fullPlayer.SetOpen(true);
        await WaitForLikedLayoutAsync(() => !fullPlayer.Animation.IsRunning && !playerBackdrop.Running);
        Console.WriteLine($"CANVAS_SETUP {Display} playing={isPlaying.Value}");
        var coverSource = fullPlayer.Artwork.Source;
        var coverBounds = fullPlayer.Artwork.Bounds;
        void CheckCover()
        {
            if (fullPlayer.Artwork.Source != coverSource || fullPlayer.Artwork.Bounds != coverBounds ||
                fullPlayer.Artwork.Opacity != 1 || !fullPlayer.Cover.ClipToBounds || !fullPlayer.Artwork.IsVisible)
                throw new InvalidOperationException("Canvas changed the track cover.");
        }
        await MeasureCanvasAsync("still");
        await MeasureCanvasAsync("still-queue", () => fullPlayer.TogglePanel(PlayerPanel.Queue));
        fullPlayer.TogglePanel(PlayerPanel.Queue);
        await WaitForLikedLayoutAsync(() => !fullPlayer.PanelAnimation.IsRunning);
        using var live = new HttpClient(new ShotRequests(null)) { Timeout = http.Timeout };
        canvasClient = new CanvasClient(network ? live : local);
        current = track with { Sharing = "private" };
        RefreshCanvas();
        if (canvasDownload != null || canvasPlayback != null) throw new InvalidOperationException("Private metadata sent to a Canvas service.");
        current = probe switch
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
        RefreshCanvas();
        if (!network) await handler.Downloading.Task.WaitAsync(TimeSpan.FromSeconds(4));
        CheckCover();
        if (canvas.Amount != 0)
            throw new InvalidOperationException("Artwork faded before the first video frame.");
        if (!network) CaptureUiPreview("canvas-before");
        handler.Release.TrySetResult();
        await WaitForLikedLayoutAsync(() => canvas.Amount > 0 || canvasDownload == null && canvasPlayback == null, network ? 35000 : 22000);
        if (canvasFrame == 0 || canvas.Amount <= 0 || !fullPlayer.Layout.ReduceMotion && canvas.Amount >= 1)
            throw new InvalidOperationException($"Missing Canvas reveal, frame={canvasFrame}, amount={canvas.Amount}.");
        CheckCover();
        await MeasureCanvasAsync("first-frame-fade", duration: 460);
        await WaitForLikedLayoutAsync(() => canvas.Amount == 1);
        CheckCover();
        if (!network) CaptureUiPreview("canvas-playing");
        var session = canvasSession!;
        var length = session.Snapshot().Length;
        Console.WriteLine($"CANVAS_STARTED frame={canvasFrame} ms={length} bytes={canvasBytes?.Length}");
        await MeasureCanvasAsync("video");
        await MeasureCanvasAsync("queue", () => fullPlayer.TogglePanel(PlayerPanel.Queue));
        if (!network) CaptureExpandedPanelPreview("canvas-queue");
        fullPlayer.TogglePanel(PlayerPanel.Queue);
        await WaitForLikedLayoutAsync(() => !fullPlayer.PanelAnimation.IsRunning);
        SetPlaybackPaused(true);
        SetPlaybackPaused(false);
        SetPlaybackPaused(true);
        await Task.Delay(250);
        var pausedFrame = canvasFrame;
        await Task.Delay(350);
        if (canvasFrame != pausedFrame || canvas.Amount != 1 || session.Snapshot().Playing)
            throw new InvalidOperationException("Canvas did not freeze with the paused track.");
        VerifyCanvasBarTransition();
        SetPlaybackPaused(false);
        var resumed = canvasFrame;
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
        Console.WriteLine($"CANVAS_LOOP frames={canvasFrame - resumed} max_video_gap_ms={longestGap:F2} state={session.Snapshot()}");
        if (session != canvasSession || canvas.Amount != 1 || canvasFrame < resumed + 15 || !session.Snapshot().Playing)
            throw new InvalidOperationException($"Canvas did not loop. frames={canvasFrame} resumed={resumed} state={session.Snapshot()}");
        fullPlayer.SetOpen(false);
        await WaitForLikedLayoutAsync(() => !fullPlayer.Host.IsVisible && canvasCleanup.IsCompleted);
        if (canvasSession != null || canvas.Amount != 0)
            throw new InvalidOperationException("Closed player retained video.");
        fullPlayer.SetOpen(true);
        await WaitForLikedLayoutAsync(() => canvas.Amount == 1);
        if (!network && handler.Downloads != 1) throw new InvalidOperationException("Reopening downloaded the same Canvas twice.");
        Console.WriteLine($"CANVAS_REOPEN frame={canvasFrame}");
        canvasClient = new CanvasClient(local);
        await PlayAsync(tracks[1] with { Sharing = "public", PublisherMetadata = new() { Isrc = "USRC12100000" } });
        await WaitForLikedLayoutAsync(() => canvas.Amount == 0 && canvasSession == null);
        await WaitForLikedLayoutAsync(() => canvasCachedTrack == tracks[1].Id && canvasBytes == null);
        using var delayed = new CanvasFixture();
        using var delayedClient = new HttpClient(delayed);
        canvasClient = new CanvasClient(delayedClient);
        await PlayAsync(track);
        await delayed.Downloading.Task.WaitAsync(TimeSpan.FromSeconds(4));
        await PlayAsync(tracks[2] with { Sharing = "private" });
        await delayed.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(4));
        delayed.Release.TrySetResult();
        await Task.Delay(350);
        if (canvasSession != null || canvas.Amount != 0 || canvasDownload != null || canvasPlayback != null || canvasCachedTrack == track.Id)
            throw new InvalidOperationException("Superseded Canvas reached the player.");

        fullPlayer.SetOpen(false);
        await WaitForLikedLayoutAsync(() => !fullPlayer.Host.IsVisible && canvasCleanup.IsCompleted);
        using var prefetch = new CanvasFixture();
        using var prefetchHttp = new HttpClient(prefetch);
        canvasClient = new CanvasClient(prefetchHttp);
        await PlayAsync(track);
        await prefetch.Downloading.Task.WaitAsync(TimeSpan.FromSeconds(4));
        var pending = canvasDownload;
        if (pending == null || canvasPlayback != null || canvasSession != null)
            throw new InvalidOperationException("Compact player should only download the clip.");
        fullPlayer.SetOpen(true);
        await WaitForLikedLayoutAsync(() => fullPlayer.Reveal == 1 && !fullPlayer.Animation.IsRunning);
        fullPlayer.SetOpen(false);
        await WaitForLikedLayoutAsync(() => !fullPlayer.Host.IsVisible);
        if (canvasDownload != pending || prefetch.Cancelled.Task.IsCompleted || prefetch.Downloads != 1)
            throw new InvalidOperationException("Opening or closing interrupted a shared download.");
        prefetch.Release.TrySetResult();
        await WaitForLikedLayoutAsync(() => canvasCachedTrack == track.Id && canvasBytes != null);
        await WaitForLikedLayoutAsync(() => canvasSession != null && canvasFrame != 0 && !canvasSession.Snapshot().Playing);
        var prepared = canvasSession!;
        var warmFrame = canvasFrame;
        SetPlaybackPaused(true);
        SetPlaybackPaused(false);
        await Task.Delay(250);
        if (prepared.Snapshot().Playing || canvasFrame != warmFrame || canvas.Amount != 0)
            throw new InvalidOperationException("Hidden player did not stay paused at its first frame.");
        fullPlayer.SetOpen(true);
        await WaitForLikedLayoutAsync(() => canvas.Amount == 1);
        if (prefetch.Downloads != 1 || canvasSession != prepared || canvasFrame == 0)
            throw new InvalidOperationException("Opening did not reuse the prefetched video.");
        EndPlayback();
        await WaitForLikedLayoutAsync(() => canvas.Amount == 0 && canvasCleanup.IsCompleted);
        if (canvasSession != null || canvasPlayback != null || canvasBytes != null || canvasDownload != null)
            throw new InvalidOperationException("End of playback retained the video.");
        if (OperatingSystem.IsLinux() && !fullPlayer.Layout.ReduceMotion && Environment.GetEnvironmentVariable("POOKIE_HANDOFF_PROBE") == "1")
            await VerifyPlayerHandoffAsync();
        Console.WriteLine("CANVAS_PREFETCH_OK: compact download, cancellation, close while loading, cache reuse, teardown");
        Console.WriteLine("CANVAS_UI_OK: first frame, loop, pause, reopen, unchanged cover, private, missing and stale video");
    }

    private void VerifyCanvasBarTransition()
    {
        var reduced = fullPlayer.Layout.ReduceMotion;
        try
        {
            // Hold the same decoded frame and inspect the expanded layer alone.
            // A transparent strip here would expose the unrelated compact gradient.
            fullPlayer.Layout.ReduceMotion = false;
            var height = (int)Math.Ceiling(fullPlayer.Host.ActualHeight * Window.DpiScale);
            var bar = (int)Math.Round((fullPlayer.Backdrop.CompactTop - fullPlayer.Host.Bounds.Y) * Window.DpiScale);
            if (bar <= 0 || bar >= height - 1) throw new InvalidOperationException("Missing compact player bounds.");
            foreach (var reveal in new[] { .31, .62, .98, .85, .45, .2 })
            {
                fullPlayer.ApplyReveal(reveal);
                var pixels = CaptureSectionButton(fullPlayer.Host);
                var stride = pixels.Length / height;
                var x = (int)(fullPlayer.Host.ActualWidth * .93 * Window.DpiScale) * 4;
                var edge = bar * stride + x;
                var bottomAlpha = pixels[(height - 2) * stride + x + 3];
                if (playerContentFrame.Opacity > 0)
                {
                    if (bottomAlpha != 0 || fullPlayer.Backdrop.Canvas.Amount != 0)
                        throw new InvalidOperationException("Canvas covered visible compact controls.");
                    continue;
                }
                if (fullPlayer.Backdrop.Canvas.Amount <= 0 || bottomAlpha != 255)
                    throw new InvalidOperationException($"Canvas did not reach the bottom at {reveal}.");
                for (var channel = 0; channel < 4; channel++)
                    if (Math.Abs(pixels[edge + channel] - pixels[edge - stride + channel]) > 2)
                        throw new InvalidOperationException($"Canvas colour seam at {reveal}.");
            }
            Console.WriteLine("CANVAS_BAR_OK: continuous video through the compact strip in both directions");
        }
        finally { fullPlayer.Layout.ReduceMotion = reduced; fullPlayer.ApplyReveal(1); }
    }

    private async Task VerifyPlayerHandoffAsync()
    {
        fullPlayer.SetOpen(false);
        await WaitForLikedLayoutAsync(() => !fullPlayer.Host.IsVisible);
        await Task.Delay(250);
        var connection = XOpenDisplay(0);
        if (connection == 0) throw new InvalidOperationException("Need an X11 window for the handoff check.");
        var original = Window.WindowSize;
        try
        {
            byte[] Sample()
            {
                var width = (uint)Display.RenderWidth;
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
            fullPlayer.SetOpen(true);
            await WaitForLikedLayoutAsync(() => workspace.PageImage.Source != null && fullPlayer.Reveal > .34);
            var during = Sample();
            fullPlayer.SetOpen(false);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Host.IsVisible);
            if (workspace.PageImage.Source != null) throw new InvalidOperationException("Reversal retained the page.");
            var after = Sample();
            static double Difference(byte[] a, byte[] b) => a.Zip(b, (x, y) => Math.Abs(x - y)).Average();
            Console.WriteLine($"HANDOFF_PIXELS during={Difference(before, during):F3} after={Difference(before, after):F3}");
            if (Difference(before, during) > 1 || Difference(before, after) > 1)
                throw new InvalidOperationException("The visible part of the page changed during expansion.");
            fullPlayer.SetOpen(true);
            await WaitForLikedLayoutAsync(() => workspace.PageImage.Source != null);
            var size = Window.ClientSize;
            Window.WindowSize = WindowSize.Resizable(size.Width + 90, size.Height, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => Window.ClientSize != size && workspace.PageImage.Source == null);
            fullPlayer.SetOpen(false);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Host.IsVisible);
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
            { TickCallback = _ => { if (fullPlayer.IsOpen) fullPlayer.Progress.InvalidateVisual(); else playerContentFrame.InvalidateVisual(); } };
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
        Console.WriteLine($"CANVAS_STAGE {stage} frames={gaps.Count} work_p95_ms={P95(work):F2} work_max_ms={work.DefaultIfEmpty().Max():F2} interval_p95_ms={P95(gaps):F2} max_ms={worst.gap:F2} over10={gaps.Count(x => x > 10)} video_frame={canvasFrame}");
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
