using System.Diagnostics;
using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task ProbeLiveSessionAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(16));
        var dispatcher = Application.Current.Dispatcher!;
        var phase = "startup";
        var queued = 0;
        var sampling = true;
        var samples = new List<(string Phase, string Kind, double Ms, long Frame, DateTime At)>();
        var heartbeat = Task.Run(async () =>
        {
            while (await timer.WaitForNextTickAsync().ConfigureAwait(false) && !token.IsCancellationRequested)
            {
                if (Interlocked.Exchange(ref queued, 1) != 0) continue;
                var posted = Stopwatch.GetTimestamp();
                dispatcher.BeginInvoke(() =>
                {
                    Volatile.Write(ref queued, 0);
                    if (!sampling) return;
                    samples.Add((phase, "dispatcher", Stopwatch.GetElapsedTime(posted).TotalMilliseconds,
                        Window.LastFramePerformanceStats.FrameIndex, DateTime.UtcNow));
                });
            }
        });
        void Frame()
        {
            var frame = Window.LastFramePerformanceStats;
            if (!frame.IsEmpty) samples.Add((phase, "render", frame.FrameMs, frame.FrameIndex, DateTime.UtcNow));
        }
        async Task Visit(string name, Func<Task> navigate, bool scroll = true)
        {
            phase = name;
            Console.WriteLine($"LIVE_SESSION_MARK {name} {DateTime.UtcNow:O}");
            await navigate().WaitAsync(token);
            await WaitForLoginFrameAsync();
            if (!scroll) return;

            var extentWait = Stopwatch.StartNew();
            while (SmoothScroll.Maximum(_shellControls.ShellScroll) <= 1 && extentWait.ElapsedMilliseconds < 750)
                await Task.Delay(25, token);
            phase = name + "-scroll";
            if (SmoothScroll.Maximum(_shellControls.ShellScroll) <= 1)
            {
                Console.WriteLine($"LIVE_SESSION_NO_SCROLL {name}");
                return;
            }

            double minimum = _shellControls.ShellScroll.VerticalOffset, maximum = minimum;
            double previousOffset = minimum;
            long previousFrame = 0;
            void SampleMovement()
            {
                var now = Stopwatch.GetTimestamp();
                var offset = _shellControls.ShellScroll.VerticalOffset;
                minimum = Math.Min(minimum, offset); maximum = Math.Max(maximum, offset);
                if (previousFrame != 0 && Math.Abs(previousOffset - offset) > .01)
                    samples.Add((phase, "moving-gap", Stopwatch.GetElapsedTime(previousFrame, now).TotalMilliseconds,
                        Window.LastFramePerformanceStats.FrameIndex, DateTime.UtcNow));
                previousOffset = offset; previousFrame = now;
            }

            WindowPresentation.FramePresented(Window) += SampleMovement;
            try { await ScrollLiveSessionAsync(token); }
            finally { WindowPresentation.FramePresented(Window) -= SampleMovement; }
            Console.WriteLine($"LIVE_SESSION_SCROLL {name} distance={maximum - minimum:F1} {_lifecycle.Display}");
        }

        WindowPresentation.FramePresented(Window) += Frame;
        try
        {
            await Visit("home", () => _home.NavigateHomeAsync());
            await Visit("feed", () => _feed.OpenFeedAsync());
            _searchState.Query.Value = "Daft Punk";
            await Visit("search-all", () => _search.SearchAsync(SearchSection.All));
            await Visit("search-playlists", () => _search.SearchAsync(SearchSection.Playlists));
            if (_searchState.Results?.Items.FirstOrDefault(item => item.Playlist != null) is { } playlist)
                await Visit("playlist", () => _library.OpenLibraryItemAsync(playlist));
            await Visit("likes", () => _likes.LikesAsync(showAll: true));
            await Visit("likes-compact", () =>
            {
                _libraryView.State.LikesMode.Value = TrackViewMode.List;
                _pages.RestoreNavigationScroll(0);
                return Task.CompletedTask;
            });
            var track = await _runtime.Api.GetTrackAsync(1966465007, token);
            await Visit("track-page", () => _track.Details.OpenAsync(track));
            await Visit("drm-play", async () =>
            {
                _queue.SetQueue(track);
                var play = _playback.PlayAsync(track);
                await ScrollLiveSessionAsync(token);
                await play.WaitAsync(token);
                await WaitForTrackPageLiveAsync(() => _playbackState.AudioReady && _playerControls.Progress.Value > .1);
            }, scroll: false);
            await Visit("expanded", () =>
            {
                _playerControls.Expanded.SetOpen(true);
                return WaitForTrackPageLiveAsync(() => _playerControls.Expanded.Host.IsVisible && !_playerControls.Expanded.Animation.IsRunning);
            }, scroll: false);
            _playerControls.Expanded.SetOpen(false);
            if (track.User is { } artist) await Visit("artist", () => _profiles.OpenUserProfileAsync(artist));
            await Visit("chats-list", _chat.Page.Session.OpenAsync, scroll: false);
            Console.WriteLine("LIVE_SESSION_OK");
        }
        finally
        {
            WindowPresentation.FramePresented(Window) -= Frame;
            sampling = false;
            timer.Dispose();
            await heartbeat;
            foreach (var group in samples.GroupBy(sample => (sample.Phase, sample.Kind)))
            {
                var ordered = group.OrderByDescending(sample => sample.Ms).ToArray();
                var p95 = ordered[ordered.Length - (int)Math.Ceiling(ordered.Length * .95)].Ms;
                Console.WriteLine($"LIVE_SESSION_STATS {group.Key.Phase} {group.Key.Kind} n={ordered.Length} p95={p95:F1}ms max={ordered[0].Ms:F1}ms over40={ordered.Count(sample => sample.Ms > 40)}");
                foreach (var sample in ordered.Take(4).Where(sample => sample.Ms >= 32))
                    Console.WriteLine($"LIVE_SESSION_SLOW {sample.Phase} {sample.Kind} ms={sample.Ms:F1} frame={sample.Frame} at={sample.At:O}");
            }
        }
    }

    private async Task ScrollLiveSessionAsync(CancellationToken token)
    {
        var point = _shellControls.ShellScroll.Bounds.Center;
        if (!OperatingSystem.IsWindows())
        {
            // X11 can ignore synthetic core wheel events on XI2 scroll devices.
            RouteWaveformPointer(point);
            using var wheelTimer = new PeriodicTimer(TimeSpan.FromMilliseconds(16));
            for (var i = 0; i < 64; i++)
            {
                RouteSearchTestWheel(point, i < 40 ? -.5 : .5);
                await wheelTimer.WaitForNextTickAsync(token);
            }
            return;
        }

        var screen = Window.ClientToScreen(point);
        var coords = (nint)(((int)Math.Round(screen.Y) << 16) | ((int)Math.Round(screen.X) & 0xffff));
        var handle = Window.Handle;
        await Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(16));
            for (var i = 0; i < 64; i++)
            {
                var delta = i < 40 ? -60 : 60;
                if (!PostLikedActionMessage(handle, 0x20a, unchecked((nuint)(uint)(delta << 16)), coords))
                    throw new InvalidOperationException("Could not post session wheel input.");
                await timer.WaitForNextTickAsync(token).ConfigureAwait(false);
            }
        }, token);
    }
}
