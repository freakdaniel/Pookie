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
        using var client = new HttpClient(requests) { Timeout = _runtime.Http.Timeout };
        // The isolated test host normally disables regional discovery. Use the
        // production configuration only for explicitly requested live searches.
        using var pool = snapshot == null ? RegionalPlaybackPool.FromEnvironment() : null;
        if (pool != null)
            pool.VideoSearch.Attempted += (country, status) => Console.WriteLine($"SHOT_ROUTE {country} {status}");
        _canvas.CanvasClient = new CanvasClient(client, pool?.VideoSearch);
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
                var results = await _runtime.Api.SearchAsync(selection, token);
                foreach (var result in results.Tracks.Where(t => t.Sharing == "public").Take(8))
                {
                    var q = TrackLyrics.Identify(result);
                    Console.WriteLine($"SHOT_RESULT {result.Id} {q.Artist} - {q.Title} {q.Duration:F2} {result.Policy} timing={q.TimingAvailable}");
                }
                continue;
            }

            var track = await _runtime.Api.GetTrackAsync(id, token);
            if (track.Sharing != "public") throw new InvalidOperationException("Expected public track.");
            var pageTracks = await _runtime.Api.SearchAsync($"{track.Author} {track.Title}", token);
            _libraryView.State.Likes = new([track, .. pageTracks.Tracks.Where(t => t.Id != id)], null);
            _likes.ShowLibraryTracks();
            _queue.SetQueue(track);
            await _playback.PlayAsync(track).WaitAsync(token);
            await WaitForTrackPageLiveAsync(() => _playbackState.AudioReady && _playerControls.Progress.Value > .1);
            Console.WriteLine($"LIVE_SHOT id={id} {_lifecycle.Display} playing={_playbackState.IsPlaying.Value} snapshot={snapshot != null}");
            _playerControls.Expanded.SetOpen(true);
            await WaitForLikedLayoutAsync(() => _playerControls.Expanded.Reveal == 1 && !_playerControls.Expanded.Animation.IsRunning && !_playerControls.Backdrop.Running);
            await WaitForLikedLayoutAsync(() => _canvas.CanvasAmount > 0 || canvasCachedTrack == id && canvasBytes == null || canvasDownload == null && _canvas.CanvasPlayback == null, 60000);
            if (_canvas.CanvasAmount == 0) throw new InvalidOperationException("No playable background returned.");
            if (_canvas.CanvasAmount < 1) await MeasureCanvasAsync("reveal", duration: 450);
            await WaitForLikedLayoutAsync(() => _canvas.CanvasAmount == 1);
            var position = _playerControls.Progress.Value;
            var frame = _canvas.CanvasFrame;
            // Exercise a full loop while the UI is animating at the requested cap.
            var session = _canvas.CanvasSession!;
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
                    var bounds = _playerControls.Expanded.Backdrop.Bounds;
                    var signature = new HashCode();
                    for (int i = 1; i < 6; i++)
                        signature.Add(_playerControls.Expanded.Backdrop.Canvas.Sample(bounds,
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
            _playerControls.Expanded.Backdrop.Canvas.Changed += ObserveLoop;
            try { await MeasureCanvasAsync("playing", duration: (int)length + 1200); }
            finally { _playerControls.Expanded.Backdrop.Canvas.Changed -= ObserveLoop; }
            var replay = session.Snapshot();
            Console.WriteLine($"LIVE_SHOT_LOOP from_ms={wrapFrom} to_ms={wrapTo} repeated={repeated.Count}");
            if (_canvas.CanvasSession != session || !replay.Playing || (wrapFrom == 0 && repeated.Count < 3) || _canvas.CanvasFrame <= frame)
                throw new InvalidOperationException($"Video did not loop. {replay}");
            var beforeQueue = _canvas.CanvasFrame;
            await MeasurePlayerTransitionAsync("video-queue", () => _playerControls.Expanded.TogglePanel(PlayerPanel.Queue),
                () => !_playerControls.Expanded.PanelAnimation.IsRunning && _playerControls.Expanded.PanelReveal == 1);
            if (!_playbackState.AudioReady || !_playbackState.IsPlaying.Value || _playbackState.CurrentTrack?.Id != id || _playerControls.Progress.Value <= position ||
                _canvas.CanvasFrame <= beforeQueue || _canvas.CanvasAmount != 1 || !_playerControls.Expanded.Artwork.IsVisible || _playerControls.Expanded.Artwork.Opacity != 1)
                throw new InvalidOperationException("Video, cover or playback did not survive the queue transition.");
            Console.WriteLine($"LIVE_SHOT_OK id={id} audio_s={_playerControls.Progress.Value - position:F2} frames={_canvas.CanvasFrame - frame} length_ms={length} replay_ms={replay.Time} bytes={canvasBytes?.Length}");
            await MeasurePlayerTransitionAsync("video-hide", () => _playerControls.Expanded.TogglePanel(PlayerPanel.Queue),
                () => !_playerControls.Expanded.PanelAnimation.IsRunning && _playerControls.Expanded.PanelReveal == 0);
            _playerControls.Expanded.SetOpen(false);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Host.IsVisible && _canvas.CanvasCleanup.IsCompleted);
        }
    }

    private async Task ProbeCanvasPrefetchAsync(string selections, ShotRequests requests, CancellationToken token)
    {
        var queue = new List<SoundCloudTrack>();
        foreach (var id in selections.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var track = await _runtime.Api.GetTrackAsync(long.Parse(id), token);
            if (track.Sharing != "public") throw new InvalidOperationException("Expected public track.");
            queue.Add(track);
        }
        if (queue.Count < 2) throw new InvalidOperationException("Need a skipped track and at least one full prefetch.");
        _libraryView.State.Likes = new([.. queue], null);
        _likes.ShowLibraryTracks();
        _queue.SetQueue(queue[0]);
        await WaitForLoginFrameAsync();
        await _playback.PlayAsync(queue[0]).WaitAsync(token);
        await WaitForTrackPageLiveAsync(() => _playbackState.AudioReady && _playerControls.Progress.Value > .1 && requests.Count > 0);
        if (_playerControls.Expanded.IsOpen || canvasDownload == null || _canvas.CanvasPlayback != null)
            throw new InvalidOperationException("Expected a pending download before the first skip.");
        Console.WriteLine($"PREFETCH_SKIP id={queue[0].Id} {_lifecycle.Display}");
        foreach (var track in queue.Skip(1))
        {
            long ready = 0;
            await MeasureCanvasAsync("track-switch", during: async () =>
            {
                await _queue.SkipAsync(1).WaitAsync(token);
                ready = Stopwatch.GetTimestamp();
                if (_playbackState.CurrentTrack?.Id != track.Id || !_playbackState.AudioReady || !_playbackState.IsPlaying.Value ||
                    canvasDownload == null && canvasCachedTrack != track.Id)
                    throw new InvalidOperationException("Prefetch did not start with the selected track.");
                await WaitForTrackPageLiveAsync(() => _playerControls.Progress.Value > .1);
                await Task.Delay(350, token);
            });
            await MeasureCanvasAsync("background-load", during: async () =>
            {
                await WaitForLikedLayoutAsync(() => canvasDownload == null, 60000);
                if (canvasBytes != null)
                    await WaitForLikedLayoutAsync(() => _canvas.CanvasSession != null && _canvas.CanvasFrame > 0 && !_canvas.CanvasSession.Snapshot().Playing);
                await Task.Delay(100, token);
            });
            if (_playerControls.Expanded.IsOpen || _canvas.CanvasSession == null || _canvas.CanvasSession.Snapshot().Playing || _canvas.CanvasAmount != 0 ||
                canvasCachedTrack != track.Id || canvasBytes == null)
                throw new InvalidOperationException("No prepared video or hidden decoder still playing.");
            var prepared = _canvas.CanvasSession;
            var count = requests.Count;
            var bytes = canvasBytes;
            var position = _playerControls.Progress.Value;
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
                if (first == 0 && opening != 0 && _playerControls.Expanded.Backdrop.Canvas.Amount > 0 && _canvas.CanvasFrame > 0)
                    first = Stopwatch.GetElapsedTime(opening).TotalMilliseconds;
            }
            WindowPresentation.FramePresented(Window) += Presented;
            try
            {
                await MeasurePlayerTransitionAsync("prefetch-open", () =>
                {
                    opening = Stopwatch.GetTimestamp();
                    _playerControls.Expanded.SetOpen(true);
                }, () => _playerControls.Expanded.Reveal == 1 && !_playerControls.Expanded.Animation.IsRunning);
            }
            finally { WindowPresentation.FramePresented(Window) -= Presented; }
            var atOpen = _canvas.CanvasFrame;
            if (first == 0 || _canvas.CanvasSession != prepared || canvasBytes != bytes)
                throw new InvalidOperationException("First frame not presented before opening completed.");
            await WaitForLikedLayoutAsync(() => _canvas.CanvasAmount == 1 && _canvas.CanvasFrame > atOpen && _playerControls.Progress.Value > position);
            if (requests.Count != count || !_playerControls.Expanded.Artwork.IsVisible || _playbackState.CurrentTrack?.Id != track.Id)
                throw new InvalidOperationException("Opening changed the recording or repeated the download.");
            Console.WriteLine($"PREFETCH_OK id={track.Id} visible_ms={first:F2} frame_at_open={atOpen} extra_requests={requests.Count - count}");
            await MeasurePlayerTransitionAsync("prefetch-close", () => _playerControls.Expanded.SetOpen(false),
                () => !_playerControls.Expanded.Host.IsVisible && !_playerControls.Expanded.Animation.IsRunning);
            await WaitForLikedLayoutAsync(() => _canvas.CanvasCleanup.IsCompleted);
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
