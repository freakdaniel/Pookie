using System.Diagnostics;
using System.Runtime.InteropServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Microsoft.Win32.SafeHandles;
using Pookie.App.Storage;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task ProbePlaylistNotchesAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("This wheel probe uses X11 events.");
        if (Environment.GetEnvironmentVariable("POOKIE_LIVE_MIX_WHEEL") == "1")
        {
            await ProbeMixWaveformWheelAsync(token);
            return;
        }
        var playlist = await FindLiveWheelPlaylistAsync(token);
        await _library.OpenLibraryItemAsync(playlist).WaitAsync(token);
        Window.Activate();
        await WaitForTrackPageLiveAsync(() => Window.IsActive && _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) > 1500);
        await StartWheelPlaybackIfRequestedAsync(token);
        Console.WriteLine($"PLAYLIST_NOTCH_SETUP tracks={_libraryView.State.Collection?.Items.Length} {_lifecycle.Display} playing={_playbackState.IsPlaying.Value}");
        using var wheel = new LiveProbeWheel();
        await Task.Delay(750, token); // Let the compositor attach the virtual mouse.

        var waveformOnly = Environment.GetEnvironmentVariable("POOKIE_LIVE_PLAYLIST_WAVE_ONLY") == "1";
        TrackViewMode[] modes = waveformOnly ? [TrackViewMode.Waveform] : [TrackViewMode.List, TrackViewMode.Waveform, TrackViewMode.Cards];
        foreach (var mode in modes)
        {
            _libraryView.State.CollectionMode.Value = mode;
            _shellControls.ShellScroll.SetScrollOffsets(0, 360);
            await WaitForTrackPageLiveAsync(() => _shellControls.ShellPageScroll.IsReady && _shellControls.ShellScroll.VerticalOffset >= 300);
            Window.Activate();
            await WaitForTrackPageLiveAsync(() => Window.IsActive);
            wheel.PointAt(Window, _shellControls.ShellScroll.Bounds);
            await WaitForTrackPageLiveAsync(wheel.AtTarget);
            Console.WriteLine($"PLAYLIST_NOTCH_START mode={mode} frame={Window.LastFramePerformanceStats.FrameIndex}");
            var lastFrame = 0L;
            var previousOffset = _shellControls.ShellScroll.VerticalOffset;
            var sent = 0L;
            var startOffset = 0d;
            var direction = 0;
            var firstMovement = new List<double>();
            var usefulMovement = new List<double>();
            var movingGaps = new List<double>();
            var renderTimes = new List<double>();
            var slowFrames = new List<(double Gap, long Frame, double Offset, bool Collected)>();
            var missed = 0;
            var packetsMoving = false;
            var first = false;

            void Frame()
            {
                var now = Stopwatch.GetTimestamp();
                var offset = _shellControls.ShellScroll.VerticalOffset;
                if (sent != 0)
                {
                    var distance = (offset - startOffset) * direction;
                    if (!first && distance >= 1 / Window.DpiScale)
                    {
                        firstMovement.Add(Stopwatch.GetElapsedTime(sent, now).TotalMilliseconds);
                        first = true;
                    }
                    if (distance >= 5)
                    {
                        usefulMovement.Add(Stopwatch.GetElapsedTime(sent, now).TotalMilliseconds);
                        sent = 0;
                    }
                }
                if (packetsMoving && lastFrame != 0 && Math.Abs(offset - previousOffset) >= 1 / Window.DpiScale)
                {
                    var gap = Stopwatch.GetElapsedTime(lastFrame, now).TotalMilliseconds;
                    var stats = Window.LastFramePerformanceStats;
                    movingGaps.Add(gap);
                    if (!stats.IsEmpty) renderTimes.Add(stats.FrameMs);
                    if (waveformOnly && gap > 10)
                        slowFrames.Add((gap, stats.FrameIndex, offset, stats.Gen0Collections + stats.Gen1Collections + stats.Gen2Collections > 0));
                }
                lastFrame = now;
                previousOffset = offset;
            }

            WindowPresentation.FramePresented(Window) += Frame;
            try
            {
                for (var i = 0; i < 12; i++)
                {
                    direction = i % 2 == 0 ? 1 : -1;
                    startOffset = _shellControls.ShellScroll.VerticalOffset;
                    first = false;
                    sent = Stopwatch.GetTimestamp();
                    wheel.Turn(Window, -direction);
                    await Task.Delay(520, token);
                    if (sent != 0) { missed++; sent = 0; continue; }
                    var distance = (_shellControls.ShellScroll.VerticalOffset - startOffset) * direction;
                    if (Math.Abs(distance - ThemeManager.DefaultMetrics.ScrollWheelStep) > 1)
                        throw new InvalidOperationException($"A notch settled {distance:F1} DIPs from its start in {mode} mode.");
                }

                packetsMoving = true;
                lastFrame = 0;
                for (var i = 0; i < 60; i++)
                {
                    wheel.Turn(Window, i % 20 < 10 ? -1 : 1);
                    await Task.Delay(48, token);
                }
            }
            finally { WindowPresentation.FramePresented(Window) -= Frame; }
            Console.WriteLine($"PLAYLIST_NOTCH {mode} missed={missed} first={WindowWheelStats(firstMovement)} five_dip={WindowWheelStats(usefulMovement)} moving_gap={WindowWheelStats(movingGaps)} render={WindowWheelStats(renderTimes)}");
            if (movingGaps.Count < 60 || usefulMovement.Count < 10)
                throw new InvalidOperationException($"The virtual wheel did not consistently reach the {mode} playlist.");

            if (!waveformOnly) continue;
            await Task.Delay(450, token);
            for (var pass = 0; pass < 2; pass++)
            {
                _shellControls.ShellScroll.SetScrollOffsets(0, 800);
                await WaitForLoginFrameAsync();
                lastFrame = 0;
                movingGaps.Clear(); renderTimes.Clear(); slowFrames.Clear();
                Console.WriteLine($"PLAYLIST_WAVE_SWEEP_START pass={pass} frame={Window.LastFramePerformanceStats.FrameIndex}");
                WindowPresentation.FramePresented(Window) += Frame;
                try
                {
                    for (var i = 0; i < 240; i++)
                    {
                        wheel.Turn(Window, i < 120 ? -1 : 1);
                        await Task.Delay(25, token);
                    }
                }
                finally { WindowPresentation.FramePresented(Window) -= Frame; }
                if (movingGaps.Count < 250) throw new InvalidOperationException("The waveform sweep did not receive enough moving frames.");
                var gc = renderTimes.Count == 0 ? "disabled" : slowFrames.Count(frame => frame.Collected).ToString();
                Console.WriteLine($"PLAYLIST_WAVE_SWEEP pass={pass} gap={WindowWheelStats(movingGaps)} render={WindowWheelStats(renderTimes)} over10={slowFrames.Count} gc={gc}");
                foreach (var frame in slowFrames.OrderByDescending(frame => frame.Gap).Take(8))
                    Console.WriteLine($"PLAYLIST_WAVE_SLOW frame={frame.Frame} gap={frame.Gap:F2} offset={frame.Offset:F0} gc={frame.Collected}");
                await Task.Delay(450, token);
            }
        }
        Console.WriteLine("PLAYLIST_NOTCH_OK");

        static string WindowWheelStats(List<double> values)
        {
            if (values.Count == 0) return "disabled";
            values.Sort();
            return $"n:{values.Count}/p50:{values[(int)Math.Ceiling(values.Count * .5) - 1]:F2}/p95:{values[(int)Math.Ceiling(values.Count * .95) - 1]:F2}/p99:{values[(int)Math.Ceiling(values.Count * .99) - 1]:F2}/max:{values[^1]:F2}";
        }
    }

    private async Task<LibraryItem> FindLiveWheelPlaylistAsync(CancellationToken token)
    {
        var playlists = await _runtime.Api.GetOwnedPlaylistsAsync(_identity.User!.Id, token);
        var playlist = playlists.Where(item => item.Playlist?.TrackCount >= 30).MaxBy(item => item.Playlist!.TrackCount);
        if (playlist == null)
        {
            _searchState.Query.Value = "Daft Punk";
            await _search.SearchAsync(SearchSection.Playlists).WaitAsync(token);
            playlist = _searchState.Results?.Items.Where(item => item.Playlist?.TrackCount >= 30).MaxBy(item => item.Playlist!.TrackCount);
        }
        return playlist ?? throw new InvalidOperationException("No sufficiently long playlist for the wheel probe.");
    }

    private async Task ProbePlaybackWheelAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("This wheel probe uses X11 events.");
        var playlist = await FindLiveWheelPlaylistAsync(token);
        var checkPixels = Environment.GetEnvironmentVariable("POOKIE_LIVE_SCROLL_PIXELS") == "1";
        if (LiveProbeWheel.IsIsolated)
        {
            // The test X server has no window manager to maximize the window.
            Window.WindowSize = WindowSize.Resizable(1536, 795);
            await WaitForTrackPageLiveAsync(() => Math.Abs(Window.ClientSize.Width - 1536) < 1 &&
                Math.Abs(Window.ClientSize.Height - 795) < 1);
        }
        else if (!checkPixels)
        {
            var width = Window.ClientSize.Width;
            Window.WindowState = WindowState.Maximized;
            await WaitForTrackPageLiveAsync(() => Window.WindowState == WindowState.Maximized && Window.ClientSize.Width > width);
        }
        _libraryView.State.CollectionMode.Value = TrackViewMode.Waveform;
        await _library.OpenLibraryItemAsync(playlist).WaitAsync(token);
        Window.Activate();
        await WaitForTrackPageLiveAsync(() => Window.IsActive && _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) > 1500);
        if (Environment.GetEnvironmentVariable("POOKIE_LIVE_OVERLAYS") == "1")
        {
            _libraryView.State.CollectionMode.Value = TrackViewMode.List;
            bool Visible(CompactTrackRow row) => row.CollectionRow && row.Root.FindVisualRoot() == Window &&
                row.Root.IsVisible && row.Root.ActualWidth > 200 && _shellControls.ShellScroll.Bounds.Contains(row.Cover.Bounds.Center) &&
                row.Cover.Bounds.Center.Y < Window.ClientSize.Height - 110 &&
                row.Track is { Policy: "ALLOW" or "MONETIZE", DurationSeconds: > 60 };
            await WaitForTrackPageLiveAsync(() => _rowState.CompactTrackRows.Any(Visible));
            var selected = _rowState.CompactTrackRows.Where(Visible).OrderBy(row => row.Root.Bounds.Y).First().Track!;
            var position = Array.FindIndex(_libraryView.State.Collection!.Items, item => item.Track?.Id == selected.Id);
            await _collection.PlayCollectionTrackAsync(selected, position).WaitAsync(token);
            await WaitForTrackPageLiveAsync(() => _playbackState.AudioReady && _playerControls.Progress.Value > .1);
            await VerifyOverlayFrameBudgetAsync(playlist, selected, livePlayback: true);
            return;
        }
        var (track, index) = _libraryView.State.Collection!.Items.Select((item, position) => (item.Track, Position: position))
            .Where(entry => entry.Track is { Policy: "ALLOW" or "MONETIZE", DurationSeconds: > 100 })
            .OrderByDescending(entry => entry.Track!.CommentCount >= 40)
            .First();
        if (Environment.GetEnvironmentVariable("POOKIE_LIVE_QUEUE") == "1")
        {
            // Exercise the standard backdrop even if this particular track has a video.
            _canvas.CanvasClient = null;
            await _collection.PlayCollectionTrackAsync(track!, index).WaitAsync(token);
            await WaitForTrackPageLiveAsync(() => _playbackState.AudioReady && _playerControls.Progress.Value > .1);
            await ProbeFirstQueueAsync(token);
            return;
        }
        if (Environment.GetEnvironmentVariable("POOKIE_PLAYER_MOTION_PROBE") == "1")
        {
            await _collection.PlayCollectionTrackAsync(track!, index).WaitAsync(token);
            await WaitForTrackPageLiveAsync(() => _playbackState.AudioReady && _playerControls.Progress.Value > .1);
            await MeasurePlayerMotionAsync();
            return;
        }
        if (checkPixels)
        {
            await _collection.PlayCollectionTrackAsync(track!, index).WaitAsync(token);
            await WaitForTrackPageLiveAsync(() => _playbackState.AudioReady && _playerControls.Progress.Value > .1);
            await CheckLiveScrollPixelsAsync("wave", token);
            _libraryView.State.CollectionMode.Value = TrackViewMode.List;
            await CheckLiveScrollPixelsAsync("list", token);
            _libraryView.State.CollectionMode.Value = TrackViewMode.Cards;
            await CheckLiveScrollPixelsAsync("cards", token);
            await _track.Details.OpenAsync(_playbackState.CurrentTrack!).WaitAsync(token);
            await WaitForTrackPageLiveAsync(() => _playbackState.CurrentTrack?.Id == _track.Details.State?.Track.Id && _track.Details.Waveform.HasSamples);
            await CheckLiveScrollPixelsAsync("track", token);
            return;
        }
        using var wheel = new LiveProbeWheel();
        await Task.Delay(750, token);
        using var process = Process.GetCurrentProcess();
        Console.WriteLine($"PLAYBACK_WHEEL_SETUP tracks={_libraryView.State.Collection.Items.Length} {_lifecycle.Display}");

        if (Environment.GetEnvironmentVariable("POOKIE_LIVE_PROFILE_WHEEL") == "1")
        {
            await _collection.PlayCollectionTrackAsync(track!, index).WaitAsync(token);
            await WaitForTrackPageLiveAsync(() => _playbackState.AudioReady && _playerControls.Progress.Value > .1);
            await _profiles.OpenUserProfileAsync(_identity.User!).WaitAsync(token);
            await WaitForTrackPageLiveAsync(() => _shellControls.ShellPageScroll.IsReady && _profiles.ProfileState?.User.Id == _identity.User!.Id &&
                _profiles.SelectedSection.Value == UserSection.Overview && SmoothScroll.Maximum(_shellControls.ShellScroll) > 150);
            await Task.Delay(700, token);
            var extent = SmoothScroll.Maximum(_shellControls.ShellScroll);
            var step = ThemeManager.DefaultMetrics.ScrollWheelStep;
            Console.WriteLine($"PROFILE_WHEEL extent={extent:F0} header={_profiles.UserHero.Bounds.Height:F0} waves={_profiles.UserPublicationRows.Count} previews={_profiles.UserPreviewRows.Count}");
            await VerifyNotchesAsync("profile");
            if (extent >= 100 + 5 * step) await VerifyContinuousOffsetAsync("PROFILE");
            async Task ProfilePassAsync(string state)
            {
                await SweepAsync("profile-top-" + state, 0, 100, Math.Clamp((int)(extent / step) - 1, 2, 6));
                if (extent > 700)
                    await SweepAsync("profile-activity-" + state, 500, 100, Math.Clamp((int)((extent - 500) / step) - 1, 2, 20));
            }
            await ProfilePassAsync("playing");
            if (!_playbackState.IsPlaying.Value || !_playbackState.AudioReady || _playbackState.CurrentTrack?.Id != track!.Id)
                throw new InvalidOperationException("Playback stopped during the profile sweep.");
            if (Environment.GetEnvironmentVariable("POOKIE_LIVE_PLAYBACK_WHEEL_PAUSE_CONTROL") == "1")
            {
                await _playback.ToggleAsync();
                await ProfilePassAsync("paused");
            }
            Console.WriteLine("PROFILE_WHEEL_OK");
            return;
        }

        if (Environment.GetEnvironmentVariable("POOKIE_LIVE_MAIN_WHEEL") == "1")
        {
            await _collection.PlayCollectionTrackAsync(track!, index).WaitAsync(token);
            await WaitForTrackPageLiveAsync(() => _playbackState.AudioReady && _playerControls.Progress.Value > .1);
            await _home.NavigateHomeAsync().WaitAsync(token);
            await MainPageAsync("home");
            await _likes.LikesAsync().WaitAsync(token);
            await MainPageAsync("library");
            Console.WriteLine("MAIN_WHEEL_OK");
            return;
        }

        async Task MainPageAsync(string name)
        {
            await WaitForTrackPageLiveAsync(() => _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) > 150);
            await Task.Delay(700, token);
            var extent = SmoothScroll.Maximum(_shellControls.ShellScroll);
            var leg = Math.Clamp((int)(extent / ThemeManager.DefaultMetrics.ScrollWheelStep) - 1, 2, 20);
            Console.WriteLine($"MAIN_WHEEL {name} extent={extent:F0} leg={leg}");
            await VerifyNotchesAsync(name);
            await SweepAsync(name + "-playing", 0, 100, leg);
            if (!_playbackState.IsPlaying.Value || !_playbackState.AudioReady || _playbackState.CurrentTrack?.Id != track!.Id)
                throw new InvalidOperationException($"Playback stopped on {name}.");
            if (Environment.GetEnvironmentVariable("POOKIE_LIVE_PLAYBACK_WHEEL_PAUSE_CONTROL") == "1")
            {
                await _playback.ToggleAsync();
                await SweepAsync(name + "-paused", 0, 100, leg);
                await _playback.ToggleAsync();
            }
        }

        await SweepAsync("wave-idle", 520, 126, 17);
        await SweepAsync("wave-first-play", 520, 220, 17, () => _collection.PlayCollectionTrackAsync(track!, index));
        await WaitForTrackPageLiveAsync(() => _playbackState.AudioReady && _playerControls.Progress.Value > .1);
        await SweepAsync("wave-playing", 520, 126, 17);
        _libraryView.State.CollectionMode.Value = TrackViewMode.List;
        await SweepAsync("list-playing", 520, 126, 17);
        _libraryView.State.CollectionMode.Value = TrackViewMode.Cards;
        await SweepAsync("cards-playing", 520, 126, 17);

        await _track.Details.OpenAsync(_playbackState.CurrentTrack!).WaitAsync(token);
        if (_track.Details.State?.Comments.NextHref != null && _track.Details.State.Comments.Comments.Length < 65)
            await _track.Details.Comments.MoreAsync().WaitAsync(token);
        await WaitForTrackPageLiveAsync(() => _playbackState.CurrentTrack?.Id == _track.Details.State?.Track.Id && _playbackState.AudioReady && _shellControls.ShellPageScroll.IsReady);
        Console.WriteLine($"PLAYBACK_WHEEL_DETAIL comments={_track.Details.State?.Comments.Comments.Length} extent={SmoothScroll.Maximum(_shellControls.ShellScroll):F0}");
        await VerifyContinuousOffsetAsync("TRACK");
        await SweepAsync("track-hero-playing", 0, 126, 5);
        if (SmoothScroll.Maximum(_shellControls.ShellScroll) > 800) await SweepAsync("track-comments-playing", 750, 126, 14);
        if (!_playbackState.IsPlaying.Value || !_playbackState.AudioReady || _playbackState.CurrentTrack?.Id != track!.Id)
            throw new InvalidOperationException("The selected track stopped playing during the wheel probe.");
        if (Environment.GetEnvironmentVariable("POOKIE_LIVE_PLAYBACK_WHEEL_PAUSE_CONTROL") == "1")
        {
            await _playback.ToggleAsync();
            await SweepAsync("track-hero-paused", 0, 126, 5);
            if (SmoothScroll.Maximum(_shellControls.ShellScroll) > 800) await SweepAsync("track-comments-paused", 750, 126, 14);
        }
        Console.WriteLine("PLAYBACK_WHEEL_OK");

        async Task VerifyNotchesAsync(string name)
        {
            await WaitForTrackPageLiveAsync(() => !_track.TrackScrollInMotion() && _shellControls.ShellPageScroll.IsReady);
            wheel.PointAt(Window, _shellControls.ShellScroll.Bounds);
            await WaitForTrackPageLiveAsync(wheel.AtTarget);
            // XI2 reports absolute scroll values. Establish the initial axis
            // reading on a newly attached mouse against the top boundary.
            if (_shellControls.ShellScroll.VerticalOffset != 0) throw new InvalidOperationException($"{name} did not open at the top.");
            wheel.Turn(Window, 1);
            await Task.Delay(150, token);
            var step = ThemeManager.DefaultMetrics.ScrollWheelStep;
            var motion = _navigation.SmoothScrolls[_shellControls.ShellScroll];
            var latency = new List<double>();
            for (var i = 0; i < 6; i++)
            {
                var direction = i % 2 == 0 ? 1 : -1;
                var start = _shellControls.ShellScroll.VerticalOffset;
                var last = start;
                var reverse = 0d;
                var received = 0L;
                void OnInput() => received = Stopwatch.GetTimestamp();
                var sent = Stopwatch.GetTimestamp();
                void Observe()
                {
                    var y = _shellControls.ShellScroll.VerticalOffset;
                    reverse = Math.Max(reverse, (last - y) * direction);
                    if (latency.Count == i && (y - start) * direction >= 1 / Window.DpiScale)
                        latency.Add(Stopwatch.GetElapsedTime(sent).TotalMilliseconds);
                    last = y;
                }
                WindowPresentation.FramePresented(Window) += Observe;
                motion.UserScrolling += OnInput;
                try
                {
                    wheel.Turn(Window, -direction);
                    await Task.Delay(480, token);
                }
                finally
                {
                    motion.UserScrolling -= OnInput;
                    WindowPresentation.FramePresented(Window) -= Observe;
                }
                if (received == 0 || latency.Count <= i || reverse > 1 || Math.Abs(last - start - direction * step) > 1)
                    throw new InvalidOperationException($"{name} notch {i} moved {last - start:F1} DIPs with {reverse:F1} DIPs of reverse motion.");
                var inputMs = Stopwatch.GetElapsedTime(sent, received).TotalMilliseconds;
                Console.WriteLine($"MAIN_NOTCH {name} index={i} input_ms={inputMs:F2} to_frame_ms={latency[i] - inputMs:F2}");
            }
            latency.Sort();
            Console.WriteLine($"MAIN_NOTCH_OK {name} n={latency.Count} first_move_ms_p50={(latency[2] + latency[3]) / 2:F2} max={latency[^1]:F2}");
        }

        async Task VerifyContinuousOffsetAsync(string pageName)
        {
            const double origin = 80;
            var step = ThemeManager.DefaultMetrics.ScrollWheelStep;
            var packets = Math.Min(20, (int)((SmoothScroll.Maximum(_shellControls.ShellScroll) - origin - 20) / step));
            if (packets < 5) throw new InvalidOperationException($"The live {pageName} page is too short to verify scroll position.");
            _shellControls.ShellScroll.SetScrollOffsets(0, origin);
            await WaitForLoginFrameAsync();
            wheel.PointAt(Window, _shellControls.ShellScroll.Bounds);
            await WaitForTrackPageLiveAsync(wheel.AtTarget);
            var previous = _shellControls.ShellScroll.VerticalOffset;
            var largestReverse = 0d;
            void Observe()
            {
                var offset = _shellControls.ShellScroll.VerticalOffset;
                largestReverse = Math.Max(largestReverse, previous - offset);
                previous = offset;
            }
            _shellControls.ShellScroll.ScrollChanged += Observe;
            try
            {
                await Task.Run(async () =>
                {
                    using var clock = new PeriodicTimer(TimeSpan.FromMilliseconds(40));
                    for (var i = 0; i < packets; i++)
                    {
                        wheel.Turn(Window, -1);
                        await clock.WaitForNextTickAsync(token);
                    }
                }, token);
                await WaitForTrackPageLiveAsync(() => !_track.TrackScrollInMotion() && _shellControls.ShellPageScroll.IsReady);
            }
            finally { _shellControls.ShellScroll.ScrollChanged -= Observe; }
            if (largestReverse > 1 || Math.Abs(_shellControls.ShellScroll.VerticalOffset - (origin + packets * step)) > 1)
                throw new InvalidOperationException($"{pageName} wheel moved back {largestReverse:F1} DIPs or lost its position at {_shellControls.ShellScroll.VerticalOffset:F1}.");
            Console.WriteLine($"{pageName}_SCROLL_OFFSET_OK start={origin:F0} end={_shellControls.ShellScroll.VerticalOffset:F0} packets={packets} reverse={largestReverse:F1}");
        }

        async Task SweepAsync(string name, double offset, int packets, int leg, Func<Task>? startPlayback = null)
        {
            await WaitForTrackPageLiveAsync(() => _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) > 150);
            await WaitForTrackPageLiveAsync(() => !_track.TrackScrollInMotion());
            _shellControls.ShellScroll.SetScrollOffsets(0, offset);
            await Task.Delay(340, token);
            wheel.PointAt(Window, _shellControls.ShellScroll.Bounds);
            await WaitForTrackPageLiveAsync(wheel.AtTarget);
            var frames = new List<(double Gap, double Work, double Layout, long Index, double At, double Offset, string State, bool Gc)>(1500);
            var previous = 0L;
            var previousOffset = _shellControls.ShellScroll.VerticalOffset;
            var origin = Stopwatch.GetTimestamp();
            var startPosition = _playerControls.Progress.Value;
            var playAt = 0d;
            var playingFrames = 0;
            void Sample()
            {
                var now = Stopwatch.GetTimestamp();
                var currentOffset = _shellControls.ShellScroll.VerticalOffset;
                if (currentOffset == previousOffset) return;
                if (previous != 0)
                {
                    var stats = Window.LastFramePerformanceStats;
                    frames.Add((Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds, stats.FrameMs, stats.LayoutMs, stats.FrameIndex,
                        Stopwatch.GetElapsedTime(origin, now).TotalMilliseconds, currentOffset, _playbackState.AudioPreparing ? "loading" : _playbackState.AudioReady ? _playbackState.Paused ? "paused" : "playing" : "idle",
                        stats.Gen0Collections + stats.Gen1Collections + stats.Gen2Collections > 0));
                    if (startPlayback != null && playAt > 0 && frames[^1].State == "playing")
                        Interlocked.Increment(ref playingFrames);
                }
                previous = now; previousOffset = currentOffset;
            }
            Console.WriteLine($"PLAYBACK_WHEEL_STAGE {name} process_ms={(DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalMilliseconds:F1}");
            WindowPresentation.FramePresented(Window) += Sample;
            Task? playback = null;
            try
            {
                var burst = Task.Run(async () =>
                {
                    using var clock = new PeriodicTimer(TimeSpan.FromMilliseconds(34));
                    // A cold stream may need longer than the fixed sweep.
                    // Keep the wheel moving through startup for up to 15 extra seconds.
                    var limit = packets + (startPlayback == null ? 0 : 440);
                    for (var i = 0; i < limit; i++)
                    {
                        if (i >= packets && Volatile.Read(ref playingFrames) >= 30) break;
                        wheel.Turn(Window, i / leg % 2 == 0 ? -1 : 1);
                        await clock.WaitForNextTickAsync(token);
                    }
                }, token);
                if (startPlayback != null)
                {
                    await Task.Delay(360, token);
                    playAt = Stopwatch.GetElapsedTime(origin).TotalMilliseconds;
                    playback = startPlayback();
                    Console.WriteLine($"PLAYBACK_WHEEL_SELECT turn_ms={Stopwatch.GetElapsedTime(origin).TotalMilliseconds - playAt:F2} at={playAt:F1}");
                }
                await burst;
            }
            finally { WindowPresentation.FramePresented(Window) -= Sample; }
            if (playback != null) await playback.WaitAsync(token);
            if (frames.Count < 150) throw new InvalidOperationException($"Insufficient moving frames in {name} ({frames.Count}).");
            if (startPlayback != null && (!frames.Any(frame => frame.State == "loading") || playingFrames == 0))
                throw new InvalidOperationException($"Incomplete startup sweep: loading={frames.Count(frame => frame.State == "loading")}, playing={playingFrames}.");
            frames.Sort((a, b) => a.Gap.CompareTo(b.Gap));
            Console.WriteLine($"PLAYBACK_WHEEL {name} n={frames.Count} p50={frames[frames.Count / 2].Gap:F2} p95={frames[(int)Math.Ceiling(frames.Count * .95) - 1].Gap:F2} p99={frames[(int)Math.Ceiling(frames.Count * .99) - 1].Gap:F2} max={frames[^1].Gap:F2} over10={frames.Count(frame => frame.Gap > 10)} advance={_playerControls.Progress.Value - startPosition:F1}");
            foreach (var frame in frames.TakeLast(8).Reverse())
                Console.WriteLine($"PLAYBACK_WHEEL_SLOW {name} gap={frame.Gap:F2} frame={frame.Index} work={frame.Work:F2} layout={frame.Layout:F2} at={frame.At:F1} y={frame.Offset:F0} state={frame.State} gc={frame.Gc}");
            if (playAt > 0)
            {
                var selection = frames.Where(frame => frame.At >= playAt && frame.At < playAt + 100).MaxBy(frame => frame.Gap);
                var ready = frames.Where(frame => frame.State == "playing").Min(frame => frame.At);
                var handoff = frames.Where(frame => Math.Abs(frame.At - ready) < 100).MaxBy(frame => frame.Gap);
                Console.WriteLine($"PLAYBACK_WHEEL_COLD selection_gap={selection.Gap:F2} first_ready={ready:F1} ready_gap={handoff.Gap:F2}");
            }
        }
    }

    // Readbacks deliberately run outside the timing probes. This path can
    // also run on an isolated X display without ever attaching a system mouse.
    private async Task CheckLiveScrollPixelsAsync(string pageName, CancellationToken token)
    {
        await WaitForTrackPageLiveAsync(() => _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) > 1050);
        _shellControls.ShellScroll.SetScrollOffsets(0, 0);
        await Task.Delay(350, token);
        using var wheel = LiveProbeWheel.IsIsolated ? new LiveProbeWheel() : null;
        if (wheel != null)
        {
            wheel.PointAt(Window, _shellControls.ShellScroll.Bounds);
            await WaitForTrackPageLiveAsync(wheel.AtTarget);
        }
        var display = XOpenDisplay(0);
        if (display == 0) throw new InvalidOperationException("No display for live pixel verification.");
        var start = _playerControls.Progress.Value;
        var last = _shellControls.ShellScroll.VerticalOffset;
        var reverse = 0d;
        var frames = 0;
        int failures = 0, missingHeader = 0, missingPlayer = 0, missingContent = 0;
        var scale = Window.DpiScale;
        bool HasContrast(Point center, double width, double height)
        {
            int w = (int)(width * scale), h = (int)(height * scale);
            var image = ChatXGetImage(display, Window.Handle, (int)(center.X * scale) - w / 2,
                (int)(center.Y * scale) - h / 2, (uint)w, (uint)h, nuint.MaxValue, 2);
            if (image == 0) throw new InvalidOperationException("The X server could not read the presented window.");
            try
            {
                int low = 255, high = 0;
                for (var y = 0; y < h; y += 2)
                for (var x = 0; x < w; x += 2)
                {
                    var value = (int)(ChatXGetPixel(image, x, y) >> 8 & 255);
                    low = Math.Min(low, value); high = Math.Max(high, value);
                    if (high - low > 45) return true;
                }
                return false;
            }
            finally { ChatXDestroyImage(image); }
        }
        void Frame()
        {
            var y = _shellControls.ShellScroll.VerticalOffset;
            reverse = Math.Max(reverse, last - y);
            last = y;
            frames++;
            var header = HasContrast(_shellControls.StartupHeader.NavigationCard.Bounds.Center, 220, 32);
            var player = HasContrast(_playerControls.PlayerPlayButton.Bounds.Center, 32, 32);
            var content = HasContrast(_shellControls.ShellScroll.Bounds.Center, Window.ClientSize.Width - 100, 260);
            if (!header) missingHeader++;
            if (!player) missingPlayer++;
            if (!content) missingContent++;
            if (!header || !player || !content) failures++;
        }
        WindowPresentation.FramePresented(Window) += Frame;
        try
        {
            for (var i = 0; i < 20; i++)
            {
                if (wheel != null) wheel.Turn(Window, -1);
                else RouteSearchTestWheel(_shellControls.ShellScroll.Bounds.Center, -1);
                await Task.Delay(55, token);
            }
            await WaitForTrackPageLiveAsync(() => !_track.TrackScrollInMotion() && _shellControls.ShellPageScroll.IsReady);
        }
        finally { WindowPresentation.FramePresented(Window) -= Frame; XCloseDisplay(display); }
        Console.WriteLine($"LIVE_SCROLL_PIXELS {pageName} frames={frames} blank={failures} reverse={reverse:F1} end={last:F1} advance={_playerControls.Progress.Value - start:F1} input={(wheel != null ? "XTEST" : "MewUI")} missing={missingHeader}/{missingPlayer}/{missingContent}");
        if (frames < 10 || failures != 0 || reverse > 1 || Math.Abs(last - 20 * ThemeManager.DefaultMetrics.ScrollWheelStep) > 1 ||
            !_playbackState.AudioReady || !_playbackState.IsPlaying.Value || _playerControls.Progress.Value <= start)
            throw new InvalidOperationException($"Live pixel or playback check failed on {pageName}.");
    }

    private async Task StartWheelPlaybackIfRequestedAsync(CancellationToken token)
    {
        if (Environment.GetEnvironmentVariable("POOKIE_LIVE_PLAYLIST_PLAYING") == "1")
        {
            var items = _libraryView.State.Collection!.Items;
            var index = Array.FindIndex(items, item => item.Track is { Policy: "ALLOW" or "MONETIZE", DurationSeconds: > 60 });
            if (index < 0) throw new InvalidOperationException("The selected playlist has no playable track for the probe.");
            await _collection.PlayCollectionTrackAsync(items[index].Track!, index).WaitAsync(token);
            await WaitForTrackPageLiveAsync(() => _playbackState.AudioReady && _playerControls.Progress.Value > .1);
        }
    }

    private async Task ProbeMixWaveformWheelAsync(CancellationToken token)
    {
        LibraryItem[] available;
        Task? home = null;
        if (Environment.GetEnvironmentVariable("POOKIE_LIVE_MIX_HOME") == "1")
        {
            var saved = ConfigurationStore.Read(Path.Combine(AppDataPaths.DefaultRoot(), "Config", ConfigurationStore.FileName));
            _options.Preferences = _options.Preferences with { RestoreLastTrack = saved.RestoreLastTrack, LastTrack = saved.LastTrack };
            _playback.RestoreLastPlayerTrack();
            home = _home.NavigateHomeAsync();
            await WaitForTrackPageLiveAsync(() => _library.LibraryPages.TryGetValue("mixes", out var shelf) && shelf.Items.Length > 0);
            available = _library.LibraryPages["mixes"].Items;
        }
        else available = await _runtime.Api.GetPersonalMixesAsync(_identity.User!.Id, token);
        var mixes = available.Where(LibraryItemRules.IsSystemCollection).ToArray();
        int.TryParse(Environment.GetEnvironmentVariable("POOKIE_LIVE_MIX_INDEX"), out var index);
        if ((uint)index >= (uint)mixes.Length) throw new InvalidOperationException($"No real personalized mix at index {index}; available={mixes.Length}.");
        Console.WriteLine($"LIVE_MIX_AVAILABLE count={mixes.Length} selected={index}");
        _libraryView.State.CollectionMode.Value = TrackViewMode.Waveform;
        Window.Activate();
        if (Environment.GetEnvironmentVariable("POOKIE_LIVE_MIX_MAXIMIZED") == "1")
        {
            var width = Window.ClientSize.Width;
            Window.WindowState = WindowState.Maximized;
            await WaitForTrackPageLiveAsync(() => Window.WindowState == WindowState.Maximized && Window.ClientSize.Width > width);
        }
        await WaitForTrackPageLiveAsync(() => Window.IsActive && _shellControls.ShellScroll.Bounds.Width > 100);
        using var wheel = new LiveProbeWheel();
        await Task.Delay(750, token);
        wheel.PointAt(Window, _shellControls.ShellScroll.Bounds);
        await WaitForTrackPageLiveAsync(wheel.AtTarget);
        using var process = Process.GetCurrentProcess();
        var origin = DateTime.UtcNow;
        Console.WriteLine($"LIVE_MIX_TRACE_ORIGIN utc={origin:O} process_ms={(origin - process.StartTime.ToUniversalTime()).TotalMilliseconds:F1}");
        var stopwatch = Stopwatch.StartNew();
        var moving = new List<(double Gap, double Offset, long Index, double Render, double Layout, double Time, bool Loading)>();
        var opening = _library.OpenLibraryItemAsync(mixes[index]);
        await WaitForTrackPageLiveAsync(() => _libraryView.State.Collection is { Items.Length: > 0 } && SmoothScroll.Maximum(_shellControls.ShellScroll) > 200);
        await StartWheelPlaybackIfRequestedAsync(token);
        Console.WriteLine($"LIVE_MIX_READY tracks={_libraryView.State.Collection!.Items.Length} {_lifecycle.Display} player={_playerControls.PlayerVisible.Value} ms={stopwatch.Elapsed.TotalMilliseconds:F1} frame={Window.LastFramePerformanceStats.FrameIndex}");

        foreach (var pass in new[] { "cold", "warm" })
        {
            moving.Clear();
            var startPosition = _playerControls.Progress.Value;
            var previous = Stopwatch.GetTimestamp();
            var lastOffset = _shellControls.ShellScroll.VerticalOffset;
            void Sample()
            {
                var now = Stopwatch.GetTimestamp();
                var offset = _shellControls.ShellScroll.VerticalOffset;
                if (offset != lastOffset)
                {
                    var stats = Window.LastFramePerformanceStats;
                    moving.Add((Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds, offset, stats.FrameIndex,
                        stats.FrameMs, stats.LayoutMs, stopwatch.Elapsed.TotalMilliseconds, _library.CollectionLoadingView.Skeleton.IsVisible));
                    previous = now; lastOffset = offset;
                }
            }
            WindowPresentation.FramePresented(Window) += Sample;
            try
            {
                await Task.Run(async () =>
                {
                    using var clock = new PeriodicTimer(TimeSpan.FromMilliseconds(34));
                    for (var i = 0; i < 150; i++)
                    {
                        wheel.Turn(Window, i < 85 ? -1 : 1);
                        await clock.WaitForNextTickAsync(token);
                    }
                }, token);
            }
            finally { WindowPresentation.FramePresented(Window) -= Sample; }
            if (Environment.GetEnvironmentVariable("POOKIE_LIVE_PLAYLIST_PLAYING") == "1" &&
                (!_playbackState.AudioReady || !_playbackState.IsPlaying.Value || _playerControls.Progress.Value <= startPosition))
                throw new InvalidOperationException("Mix playback did not advance while scrolling.");
            if (moving.Count < 200) throw new InvalidOperationException("Native wheel did not move the live mix.");
            moving.Sort((a, b) => a.Gap.CompareTo(b.Gap));
            Console.WriteLine($"LIVE_MIX_WHEEL {pass} n={moving.Count} p95={moving[(int)Math.Ceiling(moving.Count * .95) - 1].Gap:F2} p99={moving[(int)Math.Ceiling(moving.Count * .99) - 1].Gap:F2} max={moving[^1].Gap:F2} over10={moving.Count(f => f.Gap > 10)} over20={moving.Count(f => f.Gap > 20)} fading={moving.Count(f => f.Loading)}");
            foreach (var frame in moving.TakeLast(8).Reverse())
                Console.WriteLine($"LIVE_MIX_SLOW pass={pass} gap={frame.Gap:F2} offset={frame.Offset:F0} frame={frame.Index} work={frame.Render:F2} layout={frame.Layout:F2} at={frame.Time:F1} loading={frame.Loading}");
            await opening.WaitAsync(token);
            await Task.Delay(400, token);
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            await WaitForLoginFrameAsync();
        }
        if (home != null) await home.WaitAsync(token);
        Console.WriteLine("LIVE_MIX_WHEEL_OK");
    }

    private sealed class LiveProbeWheel : IDisposable
    {
        internal static bool IsIsolated => Environment.GetEnvironmentVariable("POOKIE_LIVE_XTEST_DISPLAY") != null;
        private readonly FileStream? device;
        private readonly nint display, root;
        private readonly int originalX, originalY;
        private int localX, localY;
        private Rect viewportPixels;
        private nint windowHandle;

        internal LiveProbeWheel()
        {
            try
            {
                if (Environment.GetEnvironmentVariable("POOKIE_LIVE_XTEST_DISPLAY") is { } isolated)
                {
                    if (isolated.Length == 0 || isolated != Environment.GetEnvironmentVariable("DISPLAY"))
                        throw new InvalidOperationException("The selected XTEST display does not match DISPLAY.");
                }
                else
                {
                    device = new("/dev/uinput", FileMode.Open, FileAccess.Write, FileShare.ReadWrite, bufferSize: 1);
                    Set(0x40045564, 1); // UI_SET_EVBIT, EV_KEY
                    Set(0x40045564, 2); // UI_SET_EVBIT, EV_REL
                    Set(0x40045565, 0x110); // UI_SET_KEYBIT, BTN_LEFT
                    foreach (var axis in new[] { 0, 1, 8, 11 }) Set(0x40045566, axis); // REL_X/Y/WHEEL/WHEEL_HI_RES
                    var setup = new byte[92]; // input_id, 80-byte name, ff_effects_max
                    setup[0] = 3; // BUS_USB
                    "Pookie wheel test"u8.CopyTo(setup.AsSpan(8));
                    if (Setup(device.SafeFileHandle, 0x405c5503, setup) != 0) throw Error("configure");
                    Set(0x5501, 0); // UI_DEV_CREATE
                }
                display = XOpenDisplay(0);
                if (display == 0) throw new InvalidOperationException("No X11 display for the wheel probe.");
                root = XDefaultRootWindow(display);
                XQueryPointer(display, root, out _, out _, out originalX, out originalY, out _, out _, out _);
            }
            catch { Dispose(); throw; }
        }

        internal void PointAt(Window window, Rect viewport)
        {
            var firstTarget = windowHandle == 0;
            windowHandle = window.Handle;
            viewportPixels = new Rect(viewport.X * window.DpiScale, (viewport.Y + ShellHeader.HeaderHeight) * window.DpiScale,
                viewport.Width * window.DpiScale, (viewport.Height - ShellHeader.HeaderHeight) * window.DpiScale);
            localX = (int)Math.Round(viewport.Center.X * window.DpiScale);
            localY = (int)Math.Round(viewport.Center.Y * window.DpiScale);
            XWarpPointer(display, 0, windowHandle, 0, 0, 0, 0, localX, localY);
            XFlush(display);
            // Give the newly attached virtual mouse pointer focus in the
            // compositor too. XWarpPointer alone may only move the X11 cursor.
            if (device != null && firstTarget && window.IsActive && AtTarget())
            {
                Span<WheelInput> motion = [new(2, 0, 1), new(0, 0, 0)];
                device.Write(MemoryMarshal.AsBytes(motion));
            }
        }

        private bool ReadPointer(out int x, out int y) =>
            XQueryPointer(display, windowHandle, out _, out _, out _, out _, out x, out y, out _) != 0;

        internal bool AtTarget() => windowHandle != 0 && ReadPointer(out var x, out var y) &&
            Math.Abs(x - localX) <= 4 && Math.Abs(y - localY) <= 4;

        internal void Turn(Window window, int direction)
        {
            if (!window.IsActive) throw new InvalidOperationException("The wheel probe window lost focus.");
            if (!ReadPointer(out var x, out var y) || !viewportPixels.Contains(new Point(x, y)))
                throw new InvalidOperationException("The pointer moved outside the wheel probe viewport.");
            if (device == null)
            {
                var button = direction > 0 ? 4u : 5u;
                if (XTestFakeButtonEvent(display, button, 1, 0) == 0 ||
                    XTestFakeButtonEvent(display, button, 0, 0) == 0)
                    throw new InvalidOperationException("The isolated X server rejected the wheel event.");
                XFlush(display);
                return;
            }
            Span<WheelInput> events = [new(2, 11, 120 * direction), new(2, 8, direction), new(0, 0, 0)];
            device.Write(MemoryMarshal.AsBytes(events));
        }

        private void Set(nuint request, int value)
        { if (Control(device!.SafeFileHandle, request, value) != 0) throw Error("initialize"); }

        private static InvalidOperationException Error(string action) =>
            new($"Could not {action} the virtual wheel (errno {Marshal.GetLastPInvokeError()}).");

        public void Dispose()
        {
            if (display != 0)
            {
                if (AtTarget()) XWarpPointer(display, 0, root, 0, 0, 0, 0, originalX, originalY);
                XCloseDisplay(display);
            }
            if (device == null) return;
            Control(device.SafeFileHandle, 0x5502, 0); // UI_DEV_DESTROY
            device.Dispose();
        }

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct WheelInput(ushort eventType, ushort eventCode, int eventValue)
        {
            private readonly nint seconds = 0, microseconds = 0;
            private readonly ushort type = eventType, code = eventCode;
            private readonly int value = eventValue;
        }

        [DllImport("libXtst.so.6")]
        private static extern int XTestFakeButtonEvent(nint display, uint button, int pressed, nuint delay);
        [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)]
        private static extern int Control(SafeFileHandle fd, nuint request, int value);
        [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)]
        private static extern int Setup(SafeFileHandle fd, nuint request, byte[] data);
        [DllImport("libX11.so.6")]
        private static extern int XWarpPointer(nint display, nint source, nint destination, int sourceX, int sourceY, uint width, uint height, int x, int y);
        [DllImport("libX11.so.6")]
        private static extern int XQueryPointer(nint display, nint window, out nint root, out nint child,
            out int rootX, out int rootY, out int x, out int y, out uint mask);
    }
}
