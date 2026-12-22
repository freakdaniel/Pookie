using System.Net;
using System.Diagnostics;
using Aprillz.MewUI;
using Pookie.App.Playback;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task ProbeVideoShotsAsync(string selections, CancellationToken token)
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("POOKIE_PLAYER_PROBE_FPS"), out var cap) && cap > 0)
            Application.Current.RenderLoopSettings.TargetFps = cap;
        Window.WindowSize = WindowSize.Resizable(1536, 795);
        Window.Activate();
        var snapshot = Environment.GetEnvironmentVariable("POOKIE_VIDEOSHOT_SEARCH_JSON");
        using var requests = new ShotRequests(snapshot);
        using var client = new HttpClient(requests) { Timeout = http.Timeout };
        // The isolated test host normally disables regional discovery. Use the
        // production configuration only for explicitly requested live searches.
        using var pool = snapshot == null ? RegionalPlaybackPool.FromEnvironment() : null;
        if (pool != null)
            pool.VideoSearch.Attempted += (country, status) => Console.WriteLine($"SHOT_ROUTE {country} {status}");
        canvasClient = new CanvasClient(client, pool?.VideoSearch);
        if (Environment.GetEnvironmentVariable("POOKIE_LIVE_CANVAS_PREFETCH") == "1")
        {
            if (snapshot != null) throw new InvalidOperationException("Prefetch timing requires live metadata.");
            await ProbeCanvasPrefetchAsync(selections, requests, token);
            return;
        }
        foreach (var selection in selections.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!long.TryParse(selection, out var id))
            {
                var results = await api.SearchAsync(selection, token);
                foreach (var result in results.Tracks.Where(t => t.Sharing == "public").Take(8))
                {
                    var q = TrackLyrics.Identify(result);
                    Console.WriteLine($"SHOT_RESULT {result.Id} {q.Artist} - {q.Title} {q.Duration:F2} {result.Policy} timing={q.TimingAvailable}");
                }
                continue;
            }

            var track = await api.GetTrackAsync(id, token);
            if (track.Sharing != "public") throw new InvalidOperationException("Expected public track.");
            var pageTracks = await api.SearchAsync($"{track.Author} {track.Title}", token);
            libraryState.Likes = new([track, .. pageTracks.Tracks.Where(t => t.Id != id)], null);
            ShowLibraryTracks();
            SetQueue(track);
            await PlayAsync(track).WaitAsync(token);
            await WaitForTrackPageLiveAsync(() => audioReady && progress.Value > .1);
            Console.WriteLine($"LIVE_SHOT id={id} {Display} playing={isPlaying.Value} snapshot={snapshot != null}");
            fullPlayer.SetOpen(true);
            await WaitForLikedLayoutAsync(() => fullPlayer.Reveal == 1 && !fullPlayer.Animation.IsRunning && !playerBackdrop.Running);
            await WaitForLikedLayoutAsync(() => canvasAmount > 0 || canvasCachedTrack == id && canvasBytes == null || canvasDownload == null && canvasPlayback == null, 60000);
            if (canvasAmount == 0) throw new InvalidOperationException("No playable background returned.");
            if (canvasAmount < 1) await MeasureCanvasAsync("reveal", duration: 450);
            await WaitForLikedLayoutAsync(() => canvasAmount == 1);
            var position = progress.Value;
            var frame = canvasFrame;
            // Exercise a full loop while the UI is animating at the requested cap.
            var session = canvasSession!;
            var length = session.Snapshot().Length;
            if (length is <= 0 or > 60000) throw new InvalidOperationException($"Unexpected clip duration {length} ms.");
            // Fragmented MP4 can start at a non-zero timestamp. Observe the
            // actual playhead wrapping rather than assuming it returns to zero.
            var previous = session.Snapshot().Time;
            long wrapFrom = 0, wrapTo = 0, lastSample = 0;
            // Some silent MP4 files report a fixed playhead even though their
            // pixels advance. Check for repeated distinct frames one period apart.
            var signatures = new Dictionary<int, double>(64);
            var repeated = new HashSet<int>();
            var started = Stopwatch.GetTimestamp();
            void ObserveLoop()
            {
                var now = Stopwatch.GetTimestamp();
                var elapsed = Stopwatch.GetElapsedTime(started, now).TotalMilliseconds;
                if (elapsed < 1000 || elapsed > length - 400)
                {
                    var bounds = fullPlayer.Backdrop.Bounds;
                    var signature = new HashCode();
                    for (int i = 1; i < 6; i++)
                        signature.Add(fullPlayer.Backdrop.Canvas.Sample(bounds,
                            bounds.X + i * bounds.Width / 6, bounds.Y + i * bounds.Height / 6));
                    var key = signature.ToHashCode();
                    if (elapsed < 1000) signatures.TryAdd(key, elapsed);
                    else if (signatures.TryGetValue(key, out var first) && Math.Abs(elapsed - first - length) < 400)
                        repeated.Add(key);
                }
                if (wrapFrom != 0 || Stopwatch.GetElapsedTime(lastSample, now).TotalMilliseconds < 150) return;
                lastSample = now;
                var time = session.Snapshot().Time;
                if (time < 0) return;
                if (previous - time > 1000) (wrapFrom, wrapTo) = (previous, time);
                previous = time;
            }
            fullPlayer.Backdrop.Canvas.Changed += ObserveLoop;
            try { await MeasureCanvasAsync("playing", duration: (int)length + 1200); }
            finally { fullPlayer.Backdrop.Canvas.Changed -= ObserveLoop; }
            var replay = session.Snapshot();
            Console.WriteLine($"LIVE_SHOT_LOOP from_ms={wrapFrom} to_ms={wrapTo} repeated={repeated.Count}");
            if (canvasSession != session || !replay.Playing || (wrapFrom == 0 && repeated.Count < 3) || canvasFrame <= frame)
                throw new InvalidOperationException($"Video did not loop. {replay}");
            var beforeQueue = canvasFrame;
            await MeasurePlayerTransitionAsync("video-queue", () => fullPlayer.TogglePanel(PlayerPanel.Queue),
                () => !fullPlayer.PanelAnimation.IsRunning && fullPlayer.PanelReveal == 1);
            if (!audioReady || !isPlaying.Value || current?.Id != id || progress.Value <= position ||
                canvasFrame <= beforeQueue || canvasAmount != 1 || !fullPlayer.Artwork.IsVisible || fullPlayer.Artwork.Opacity != 1)
                throw new InvalidOperationException("Video, cover or playback did not survive the queue transition.");
            Console.WriteLine($"LIVE_SHOT_OK id={id} audio_s={progress.Value - position:F2} frames={canvasFrame - frame} length_ms={length} replay_ms={replay.Time} bytes={canvasBytes?.Length}");
            await MeasurePlayerTransitionAsync("video-hide", () => fullPlayer.TogglePanel(PlayerPanel.Queue),
                () => !fullPlayer.PanelAnimation.IsRunning && fullPlayer.PanelReveal == 0);
            fullPlayer.SetOpen(false);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Host.IsVisible && canvasCleanup.IsCompleted);
        }
    }

    private async Task ProbeCanvasPrefetchAsync(string selections, ShotRequests requests, CancellationToken token)
    {
        var queue = new List<SoundCloudTrack>();
        foreach (var id in selections.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var track = await api.GetTrackAsync(long.Parse(id), token);
            if (track.Sharing != "public") throw new InvalidOperationException("Expected public track.");
            queue.Add(track);
        }
        if (queue.Count < 2) throw new InvalidOperationException("Need a skipped track and at least one full prefetch.");
        libraryState.Likes = new([.. queue], null);
        ShowLibraryTracks();
        SetQueue(queue[0]);
        await WaitForLoginFrameAsync();
        await PlayAsync(queue[0]).WaitAsync(token);
        await WaitForTrackPageLiveAsync(() => audioReady && progress.Value > .1 && requests.Count > 0);
        if (fullPlayer.IsOpen || canvasDownload == null || canvasPlayback != null)
            throw new InvalidOperationException("Expected a pending download before the first skip.");
        Console.WriteLine($"PREFETCH_SKIP id={queue[0].Id} {Display}");
        foreach (var track in queue.Skip(1))
        {
            long ready = 0;
            await MeasureCanvasAsync("track-switch", during: async () =>
            {
                await SkipAsync(1).WaitAsync(token);
                ready = Stopwatch.GetTimestamp();
                if (current?.Id != track.Id || !audioReady || !isPlaying.Value ||
                    canvasDownload == null && canvasCachedTrack != track.Id)
                    throw new InvalidOperationException("Prefetch did not start with the selected track.");
                await WaitForTrackPageLiveAsync(() => progress.Value > .1);
                await Task.Delay(350, token);
            });
            await MeasureCanvasAsync("background-load", during: async () =>
            {
                await WaitForLikedLayoutAsync(() => canvasDownload == null, 60000);
                if (canvasBytes != null)
                    await WaitForLikedLayoutAsync(() => canvasSession != null && canvasFrame > 0 && !canvasSession.Snapshot().Playing);
                await Task.Delay(100, token);
            });
            if (fullPlayer.IsOpen || canvasSession == null || canvasSession.Snapshot().Playing || canvasAmount != 0 ||
                canvasCachedTrack != track.Id || canvasBytes == null)
                throw new InvalidOperationException("No prepared video or hidden decoder still playing.");
            var prepared = canvasSession;
            var count = requests.Count;
            var bytes = canvasBytes;
            var position = progress.Value;
            Console.WriteLine($"PREFETCH_READY id={track.Id} elapsed_ms={Stopwatch.GetElapsedTime(ready).TotalMilliseconds:F0} bytes={bytes.Length} requests={count}");
            if (queue.Count > 3 && track == queue[1])
            {
                Console.WriteLine($"PREFETCH_SKIP_READY id={track.Id}");
                continue;
            }
            long opening = 0;
            double first = 0;
            void Presented()
            {
                if (first == 0 && opening != 0 && fullPlayer.Backdrop.Canvas.Amount > 0 && canvasFrame > 0)
                    first = Stopwatch.GetElapsedTime(opening).TotalMilliseconds;
            }
            WindowPresentation.FramePresented(Window) += Presented;
            try
            {
                await MeasurePlayerTransitionAsync("prefetch-open", () =>
                {
                    opening = Stopwatch.GetTimestamp();
                    fullPlayer.SetOpen(true);
                }, () => fullPlayer.Reveal == 1 && !fullPlayer.Animation.IsRunning);
            }
            finally { WindowPresentation.FramePresented(Window) -= Presented; }
            var atOpen = canvasFrame;
            if (first == 0 || canvasSession != prepared || canvasBytes != bytes)
                throw new InvalidOperationException("First frame not presented before opening completed.");
            await WaitForLikedLayoutAsync(() => canvasAmount == 1 && canvasFrame > atOpen && progress.Value > position);
            if (requests.Count != count || !fullPlayer.Artwork.IsVisible || current?.Id != track.Id)
                throw new InvalidOperationException("Opening changed the recording or repeated the download.");
            Console.WriteLine($"PREFETCH_OK id={track.Id} visible_ms={first:F2} frame_at_open={atOpen} extra_requests={requests.Count - count}");
            await MeasurePlayerTransitionAsync("prefetch-close", () => fullPlayer.SetOpen(false),
                () => !fullPlayer.Host.IsVisible && !fullPlayer.Animation.IsRunning);
            await WaitForLikedLayoutAsync(() => canvasCleanup.IsCompleted);
        }
    }

    private sealed class ShotRequests(string? snapshot) : DelegatingHandler(new HttpClientHandler
        { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All })
    {
        private int count;
        internal int Count => Volatile.Read(ref count);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref count);
            var uri = request.RequestUri!;
            if (uri.Host == "api.music.yandex.net" && snapshot != null)
            {
                Console.WriteLine("SHOT_REQUEST yandex search REPLAY");
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(await File.ReadAllBytesAsync(snapshot, token)) };
            }
            var response = await base.SendAsync(request, token);
            Console.WriteLine($"SHOT_REQUEST {uri.Host} {(int)response.StatusCode}");
            return response;
        }
    }
}
