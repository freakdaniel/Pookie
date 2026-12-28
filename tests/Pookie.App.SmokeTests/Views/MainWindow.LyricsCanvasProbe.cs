using System.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Pookie.App.Playback;
using Pookie.App.Preview;
using Pookie.Lyrics;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    // Both the isolated and signed-in probes use the real audio engine. Never
    // fetch a stream or submit a listen for a performance check.
    private async Task ProbeLyricsCanvasAsync(CancellationToken token)
    {
        if (_playbackState.AudioPlayer is not Pookie.Audio.SoundFlowPlayer)
            throw new InvalidOperationException("The SoundFlow player is required.");
        _options.Preferences = _options.Preferences with { SendPlaybackHistory = false, RestoreLastTrack = false };
        _playerControls.Volume.Value = 0;
        Window.WindowSize = WindowSize.Resizable(1189, 680, minWidth: 1000, minHeight: 680);
        Application.Current.RenderLoopSettings.TargetFps = 144;
        var local = await Task.Run(() => DemoAudio.Create(440, 120), token);
        _runtime.AppLifetime.TrackDemoFile(local);
        _playback.LocalAudioSource = _ => local;
        var panel = _playerControls.Lyrics;
        var expanded = _playerControls.Expanded;
        var originalService = panel.Service;
        var originalCanvas = _canvas.CanvasClient;
        using var handler = new CanvasFixture();
        handler.Release.TrySetResult();
        using var http = new HttpClient(handler);
        var provider = new LyricsFixtureProvider();
        using var service = new LyricsService(provider, Path.Combine(_runtime.DataPaths.Cache, "CanvasFixtureLyrics"));
        var tracks = new List<SoundCloudTrack>();
        var ids = Environment.GetEnvironmentVariable("POOKIE_LIVE_LYRICS_TRACKS");
        var network = !_runtime.Demo && !string.IsNullOrEmpty(ids);
        if (network)
        {
            foreach (var id in ids!.Split(','))
            {
                var item = await _runtime.Api.GetTrackAsync(long.Parse(id), token);
                if (item.Sharing != "public") throw new InvalidOperationException("Expected public metadata.");
                tracks.Add(item);
            }
        }
        else
        {
            _canvas.CanvasClient = new CanvasClient(http);
            panel.Service = service;
            provider.Record = provider.Record with { Duration = 120,
                SyncedLyrics = string.Join('\n', Enumerable.Range(0, 60).Select(i =>
                    $"[{i * 2 / 60:00}:{i * 2 % 60:00}.00]Тестовая строка {i + 1}")) };
            provider.Reply.SetResult(provider.Record);
            for (var i = 0; i < 5; i++)
            {
                var item = new SoundCloudTrack { Id = 900001 + i, Title = provider.Record.TrackName!, Sharing = "public",
                    User = new() { Username = "Pookie preview" }, Duration = 120000, PublisherMetadata = new() { Isrc = "USRC12204584" } };
                tracks.Add(item);
                var pixels = new byte[256 * 256 * 4];
                for (var j = 0; j < pixels.Length; j += 4)
                {
                    pixels[j] = (byte)(45 + i * 40); pixels[j+1] = 90; pixels[j+2] = (byte)(200 - 40 * i); pixels[j+3] = 255;
                }
                _artwork.Loader.LibraryCoverCache[item.Id] = ImageSource.FromBgraPixels(256, 256, pixels);
            }
        }
        var frames = new List<(string Stage, double Gap, double Outside, double Work, double Render, double Present, double Gc, long Video,
            double Layout, double Arrange, double Animation, double Begin, double End)>(4096);
        var previousHold = WindowPresentation.HoldFrame(Window);
        long entered = 0, last = 0, pause = 0;
        int pass = 0;
        bool Hold()
        {
            if (previousHold?.Invoke() == true) return true;
            entered = Stopwatch.GetTimestamp();
            return false;
        }
        void Frame()
        {
            var now = Stopwatch.GetTimestamp();
            var stat = Window.LastFramePerformanceStats;
            var gc = GC.GetTotalPauseDuration().Ticks;
            if (last != 0)
            {
                var stage = panel.Result.Status == LyricsStatus.Loading ? "loading" : panel.Reveal.IsRunning || panel.Skeleton.IsVisible ? "reveal" : "playing";
                frames.Add((stage, Stopwatch.GetElapsedTime(last, now).TotalMilliseconds, Stopwatch.GetElapsedTime(last, entered).TotalMilliseconds,
                    stat.FrameMs, stat.RenderBodyMs, stat.PresentMs, (gc - pause) / 10000d, _canvas.CanvasFrame,
                    stat.LayoutMs, stat.ArrangeMs, stat.AnimationMs, stat.BeginFrameMs, stat.EndFrameMs));
            }
            pause = gc;
            last = now;
        }
        var clock = new AnimationClock(TimeSpan.FromSeconds(90), Easing.Linear) { TickCallback = _ => expanded.Progress.InvalidateVisual() };
        bool PlayingVideo() => _playbackState.AudioReady && _playbackState.IsPlaying.Value && _playerControls.Progress.Value > .1
            && _canvas.CanvasFrame > 0 && expanded.Backdrop.Canvas.Amount == 1 && _canvas.DecodingCanvas?.Id == tracks[pass].Id;
        try
        {
            _queue.SetQueue(tracks[0]);
            await _playback.PlayAsync(tracks[0]).WaitAsync(token);
            expanded.SetOpen(true);
            if (!_runtime.Demo) Window.Topmost = true;
            Window.Activate();
            await WaitForLikedLayoutAsync(() => !expanded.Animation.IsRunning && PlayingVideo(), 25000);
            clock.Start();
            await Task.Delay(500, token);
            Console.WriteLine($"LYRICS_CANVAS_SETUP account={_identity.SignedIn.Value} network={network} audio=SoundFlow pooled={panel.Rows.Count} {_lifecycle.Display}");
            for (; pass < tracks.Count; pass++)
            {
                frames.Clear();
                pause = GC.GetTotalPauseDuration().Ticks;
                WindowPresentation.HoldFrame(Window) = Hold;
                WindowPresentation.FramePresented(Window) += Frame;
                var started = last = Stopwatch.GetTimestamp();
                if (pass == 0) expanded.TogglePanel(PlayerPanel.Lyrics);
                else await _playback.PlayAsync(tracks[pass]).WaitAsync(token);
                var command = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                await WaitForLikedLayoutAsync(() => panel.Request == null && !panel.Skeleton.IsVisible && !panel.Reveal.IsRunning && PlayingVideo(), 26000);
                var audio = _playbackState.AudioPlayer.Poll();
                var video = _canvas.CanvasFrame;
                await Task.Delay(400, token);
                WindowPresentation.FramePresented(Window) -= Frame;
                WindowPresentation.HoldFrame(Window) = previousHold;
                var end = _playbackState.AudioPlayer.Poll();
                Console.WriteLine($"LYRICS_CANVAS pass={pass} status={panel.Result.Status} position={audio.Position:F2}..{end.Position:F2} video={video}..{_canvas.CanvasFrame} commandMs={command:F2} focus={Window.IsActive} rows={panel.Rows.Count} size={panel.FontSize:F2}");
                if (!PlayingVideo() || !audio.Playing || !end.Playing || end.Position <= audio.Position || video == _canvas.CanvasFrame || expanded.Mode != PlayerPanel.Lyrics ||
                    !panel.ListView.IsVisible || panel.Identity?.TrackId != tracks[pass].Id || !panel.Rows.Values.Any(row => row.Row?.Index >= 0) || panel.Content.Strength != 1 ||
                    frames.Count(f => f.Stage == "reveal") < 10)
                    throw new InvalidOperationException("Expected advancing audio and Canvas with visible lyrics.");
                foreach (var group in frames.GroupBy(x => x.Stage))
                {
                    var all = group.OrderBy(x => x.Gap).ToArray();
                    var index = (int)Math.Ceiling(all.Length * .95) - 1;
                    var worst = all[^1];
                    Console.WriteLine($"LYRICS_TIME pass={pass} stage={group.Key} frames={all.Length} p95={all[index].Gap:F2} max={worst.Gap:F2} " +
                        $"over10={all.Count(f => f.Gap > 10)} work95={all.Select(f => f.Work).Order().ElementAt(index):F2} workMax={all.Max(f => f.Work):F2} " +
                        $"outside={worst.Outside:F2} render={worst.Render:F2} present={worst.Present:F2} gc={worst.Gc:F2}");
                }
                if (Environment.GetEnvironmentVariable("POOKIE_LYRICS_TRACE") == "1")
                    foreach (var (f, i) in frames.Select((f, i) => (f, i)))
                    {
                        Console.WriteLine(FormattableString.Invariant($"TRACE {pass} {i} {f.Stage} {f.Gap:F3} {f.Outside:F3} {f.Work:F3} {f.Render:F3} {f.Present:F3} {f.Gc:F3} {f.Video}"));
                        if (f.Gap > 10 && f.Work > 0)
                            Console.WriteLine(FormattableString.Invariant($"LYRICS_SLOW pass={pass} index={i} layout={f.Layout:F3} arrange={f.Arrange:F3} animation={f.Animation:F3} begin={f.Begin:F3} end={f.End:F3}"));
                    }
                await Task.Delay(300, token);
            }
            expanded.TogglePanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => expanded.Panel.ContentOpacity == 1 && !expanded.PanelAnimation.IsRunning);
            var current = _queue.State.Current ?? throw new InvalidOperationException("No current queue entry.");
            if (_queue.QueuePresentationPending || current.Track.Id != tracks[^1].Id ||
                !expanded.Queue.Data.Any(block => block.EntryId == current.EntryId && block.Track?.Id == current.Track.Id))
                throw new InvalidOperationException("The expanded queue retained a previous track.");
            Console.WriteLine("LYRICS_QUEUE_OK");

        }
        finally
        {
            if (!_runtime.Demo) Window.Topmost = false;
            clock.Stop();
            WindowPresentation.HoldFrame(Window) = previousHold;
            WindowPresentation.FramePresented(Window) -= Frame;
            _canvas.CanvasClient = originalCanvas;
            panel.Service = originalService;
        }
    }
}
