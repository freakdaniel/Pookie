using System.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Auth;
using Pookie.App.Browser;
using Pookie.App.Storage;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyTrackPageLiveUiAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            using var savedVault = SessionVault.Open(new AppDataPaths());
            var account = savedVault.Load() ?? throw new InvalidOperationException("No saved account for the live track page check.");
            // Use the saved account with a private browser profile so this
            // probe can run while the user's normal Pookie session is open.
            // The opt-in profile uses the normal exclusive browser lease so
            // the website can renew an expired session through its own flow.
            var profilePath = Environment.GetEnvironmentVariable("POOKIE_LIVE_BROWSER_PROFILE") == "1"
                ? BrowserProfile.DefaultPath() : Path.Combine(_runtime.DataPaths.Browser, "LiveProbe");
            var connected = new NativeBrowserSession(Window, account, profilePath: profilePath);
            _account.AttachBrowser(connected);
            _identity.User = await _account.RestoreSoundCloudProfileAsync(connected, timeout.Token);
            _runtime.Api.Session = connected.Account; _identity.SignedIn.Value = true;
            _options.Preferences = _options.Preferences with { SendPlaybackHistory = false };
            await _account.ShowWorkspaceAsync();
            _playerControls.Volume.Value = 0; // Exercise real audio decoding without sound or an OS media session.
            if (Environment.GetEnvironmentVariable("POOKIE_LYRICS_CANVAS_PROBE") == "1")
            {
                await ProbeLyricsCanvasAsync(timeout.Token);
                return;
            }
            Window.WindowSize = WindowSize.Resizable(1160, 900, minWidth: 1000, minHeight: 680);
            if (Environment.GetEnvironmentVariable("POOKIE_LIVE_VIDEOSHOTS") is { Length: > 0 } shots)
            {
                await ProbeVideoShotsAsync(shots, timeout.Token);
                return;
            }
            if (Environment.GetEnvironmentVariable("POOKIE_TRENDS_PROBE") == "1")
            {
                await VerifyLiveTrendingActionPixelsAsync(timeout.Token);
                return;
            }
            if (Environment.GetEnvironmentVariable("POOKIE_LIVE_SESSION") == "1")
            {
                await ProbeLiveSessionAsync(timeout.Token);
                return;
            }
            if (Environment.GetEnvironmentVariable("POOKIE_LIVE_PLAYLIST_WHEEL") == "1")
            {
                await ProbePlaylistNotchesAsync(timeout.Token);
                return;
            }
            if (Environment.GetEnvironmentVariable("POOKIE_LIVE_PLAYBACK_WHEEL") == "1")
            {
                await ProbePlaybackWheelAsync(timeout.Token);
                return;
            }
            var seekProbe = Environment.GetEnvironmentVariable("POOKIE_SEEK_LIVE") == "1";
            var scrollResizeProbe = Environment.GetEnvironmentVariable("POOKIE_SCROLL_RESIZE") == "1";
            var scrollLoadingProbe = scrollResizeProbe && Environment.GetEnvironmentVariable("POOKIE_SCROLL_LOADING") == "1";
            var seekTrack = scrollResizeProbe ? Environment.GetEnvironmentVariable("POOKIE_SCROLL_TRACK") :
                seekProbe ? Environment.GetEnvironmentVariable("POOKIE_SEEK_TRACK") : null;
            var track = long.TryParse(seekTrack, out var trackId)
                ? await _runtime.Api.GetTrackAsync(trackId, timeout.Token)
                : await _runtime.Api.ResolveAsync(seekTrack ?? "https://soundcloud.com/kar-tonw/dipins-etazhi-speed-up", timeout.Token);
            _libraryView.State.Likes = new([track], null); _likes.ShowLibraryTracks(); _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
            await WaitForTrackPageLiveAsync(() => _rowState.LikedRows.Values.Any(row => row.Track?.Id == track.Id && row.Title.ActualWidth > 100));
            var title = _rowState.LikedRows.Values.First(row => row.Track?.Id == track.Id && row.Title.ActualWidth > 100).Title;
            ClickLiveTrackElement(title);
            await WaitForTrackPageLiveAsync(() => _navigation.CurrentPage.Value == Page.Track && _track.Details.State is { MetadataLoading: false } &&
                _track.Details.PlayIcon.ActualWidth > 0);
            if (seekTrack == null)
                await WaitForTrackPageLiveAsync(() => _track.Details.State is { CommentsLoading: false, RelatedLoading: false, SidebarLoading: false } &&
                    !_navigation.NavigationHistory[_pages.NavigationIndex].Pending && _track.Details.Waveform.HasSamples && _track.Details.Cover.Source is ImageSource);
            if (_track.Details.State!.MetadataError.Length > 0 || _playbackState.CurrentTrack != null ||
                seekTrack == null && (_track.Details.State.CommentsError.Length > 0 || _track.Details.State.RelatedError.Length > 0 ||
                    _track.Details.State.Comments.Comments.Length == 0 || _track.Details.State.Related.Tracks.Length == 0))
                throw new InvalidOperationException("Live track page did not load all sections, or title click started playback.");
            if (seekTrack == null)
                await WaitForTrackPageLiveAsync(() => _track.Details.RelatedRows.Any(row => row.Track != null && row.Root.IsVisible &&
                    row.Root.ActualWidth > 100 && row.Root.ActualHeight > 30));
            await WaitForLoginFrameAsync();
            CaptureUiPreview("track-page-live");
            var firstPageCount = _track.Details.State.Comments.Comments.Length;
            if (seekTrack == null)
            {
                await _track.Details.Comments.MoreAsync();
                if (_track.Details.State.Comments.Comments.Length <= firstPageCount)
                    throw new InvalidOperationException("Live comments pagination did not add rows.");
            }
            Button? playButton = null;
            VisualTree.Visit(_track.Details.Scroll, element => { if (element is Button button && button.Content == _track.Details.PlayIcon) playButton = button; });
            if (playButton == null) throw new InvalidOperationException("Track page play button was not found.");
            if (scrollLoadingProbe)
            {
                await ProbeTrackHeroScrollingAsync(timeout.Token, () => ClickLiveTrackElement(playButton));
                await WaitForTrackPageLiveAsync(() => _playbackState.CurrentTrack?.Id == track.Id && _playbackState.AudioReady && _playerControls.Progress.Value > .1);
                Console.WriteLine("TRACK_WHEEL_LOADING_OK: playback started after the resize and wheel input");
                return;
            }
            ClickLiveTrackElement(playButton);
            await WaitForTrackPageLiveAsync(() => _playbackState.CurrentTrack?.Id == track.Id && _playbackState.AudioReady && _playerControls.Progress.Value > .1);
            Console.WriteLine("TRACK_PAGE_LIVE_PLAY_OK: native play click, real audio decoding and advancing position");
            if (scrollResizeProbe)
            {
                await ProbeTrackHeroScrollingAsync(timeout.Token);
                return;
            }
            if (seekProbe)
            {
                await ProbeTrackPageSeekingAsync(timeout.Token);
                return;
            }
            if (Environment.GetEnvironmentVariable("POOKIE_SCROLL_LIVE") == "1")
            {
                for (var batch = 0; batch < 20 && _track.Details.State.Comments.Comments.Length < 500 && _track.Details.State.Comments.NextHref != null; batch++)
                {
                    var count = _track.Details.State.Comments.Comments.Length;
                    await _track.Details.Comments.MoreAsync();
                    if (_track.Details.State.Comments.Comments.Length <= count) break;
                }
                await WaitForTrackPageLiveAsync(() => _shellControls.ShellPageScroll.IsReady && _playbackState.AudioReady);
                Console.WriteLine($"LIVE_SCROLL_SETUP comments={_track.Details.State.Comments.Comments.Length}; real audio, comments and avatars; muted");
                void Avatars(string phase)
                {
                    var sources = new HashSet<ImageSource>();
                    LogicalTree.Visit(_track.Details.Comments.Rows, element =>
                    { if (element is Image { Source: ImageSource image } && image.PixelWidth >= 48) sources.Add(image); });
                    Console.WriteLine($"LIVE_AVATAR_PIXELS {phase} unique={sources.Count}; rgba_bytes={sources.Sum(ArtworkLoader.ArtworkBytes)}; max_side={sources.Select(image=>Math.Max(image.PixelWidth,image.PixelHeight)).DefaultIfEmpty().Max()}");
                }
                Avatars("before");
                await MeasureCommentMotionAsync("live");
                await ProbeWheelReactivationAsync();
                if (Environment.GetEnvironmentVariable("POOKIE_SCROLL_PRESENTATION") == "1")
                    await ProbeNativeTouchpadScrollingAsync("live-wheel-" + _track.Details.State.Comments.Comments.Length, wheelNotches: true);
                await ProbeContinuousScrollAsync("live-track-" + _track.Details.State.Comments.Comments.Length);
                Avatars("after");
                Console.WriteLine("LIVE_SCROLL_OK");
                return;
            }
            var waveformPoint = new Point(_track.Details.Waveform.Bounds.X + _track.Details.Waveform.Bounds.Width * .25,
                _track.Details.Waveform.Bounds.Y + _track.Details.Waveform.Bounds.Height / 2);
            SendLikedActionMouse(0x201, 1, waveformPoint); SendLikedActionMouse(0x202, 0, waveformPoint);
            await WaitForTrackPageLiveAsync(() => _playerControls.Progress.Value >= track.DurationSeconds * .25 - .5 && _playerControls.Progress.Value < track.DurationSeconds * .25 + 3);
            ClickLiveTrackElement(playButton);
            await WaitForTrackPageLiveAsync(() => !_playbackState.IsPlaying.Value);
            var timed = _track.Details.State.Comments.Comments.First(comment => comment.Timestamp > 1000 && comment.Timestamp < track.Duration);
            var index = Array.FindIndex(_track.Details.State.Comments.Comments, comment => comment.Id == timed.Id);
            Button? timeButton = null;
            VisualTree.Visit(_track.Details.Comments.Rows.Children[index], element =>
            {
                if (element is Button { Content: TextBlock label } button && label.Text == TrackText.FormatTime(timed.Timestamp!.Value / 1000))
                    timeButton ??= button;
            });
            if (timeButton == null) throw new InvalidOperationException("Live timed comment button was not rendered.");
            _track.Details.Scroll.SetScrollOffsets(0, Math.Max(0, timeButton.Bounds.Y - Window.ClientSize.Height * .6));
            await WaitForLoginFrameAsync();
            ClickLiveTrackElement(timeButton);
            await WaitForTrackPageLiveAsync(() => Math.Abs(_playerControls.Progress.Value - timed.Timestamp!.Value / 1000) < 1);
            Console.WriteLine("TRACK_PAGE_LIVE_SEEK_OK: native waveform and comment timestamp clicks, pause button");
            await _navigation.PageCoordinator.MoveAsync(-1);
            if (_navigation.CurrentPage.Value != Page.LibraryTracks || _libraryView.State.LikesMode.Value != TrackViewMode.Waveform || _playbackState.CurrentTrack?.Id != track.Id)
                throw new InvalidOperationException("Live back navigation lost the list or playback.");
            await _navigation.PageCoordinator.MoveAsync(1);
            if (_navigation.CurrentPage.Value != Page.Track || _track.Details.State?.Track.Id != track.Id || _track.Details.State.Comments.Comments.Length <= firstPageCount)
                throw new InvalidOperationException("Live forward navigation lost the page or comments.");
            Console.WriteLine("TRACK_PAGE_LIVE_UI_OK: preserved account, real track data/artwork/waveform/comments/related, native title/play/pause/seek and back/forward; no likes or clipboard writes");
        }
        catch (Exception error)
        { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("TRACK_PAGE_LIVE_UI_FAILED: " + error); }
        finally { Window.Close(); }
    }

    private void ClickLiveTrackElement(FrameworkElement element)
    {
        var point = new Point(element.Bounds.X + element.Bounds.Width / 2, element.Bounds.Y + element.Bounds.Height / 2);
        SendLikedActionMouse(0x200, 0, point); SendLikedActionMouse(0x201, 1, point); SendLikedActionMouse(0x202, 0, point);
    }

    private async Task ProbeTrackPageSeekingAsync(CancellationToken token)
    {
        if (Environment.GetEnvironmentVariable("POOKIE_SEEK_IMMEDIATE") == "1")
        {
            var first = _track.Details.Waveform.Bounds;
            var clickPoint = new Point(first.X + first.Width * .75, first.Y + first.Height * .4);
            var at = Stopwatch.GetTimestamp();
            SendLikedActionMouse(0x201, 1, clickPoint); SendLikedActionMouse(0x202, 0, clickPoint);
            Console.WriteLine($"TRACK_SEEK_FIRST_WAVE: audio_resume={await WaitForSeekAsync(_playerControls.Progress.Maximum * .75, at):F0}ms");
            return;
        }
        await ResizeTrackProbeWindowAsync(token);
        await WaitForTrackPageLiveAsync(() => _shellControls.ShellPageScroll.IsReady && _playerControls.Progress.Bounds.Width > 50);
        var rail = _playerControls.Progress.Bounds;
        var wave = _track.Details.Waveform.Bounds;
        long lastFrame = 0;
        var frames = new List<double>();
        var handling = new List<double>();
        void Frame()
        {
            var now = Stopwatch.GetTimestamp();
            if (lastFrame != 0) frames.Add(Stopwatch.GetElapsedTime(lastFrame, now).TotalMilliseconds);
            lastFrame = now;
        }
        var start = Stopwatch.GetTimestamp();
        var dispatcher = Application.Current.Dispatcher!;
        Point RailPoint(double fraction) => new(rail.X + rail.Width * fraction, rail.Center.Y);
        void Drag(Point point)
        {
            var began = Stopwatch.GetTimestamp();
            RouteActionHeldPointer(point);
            handling.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
        }
        double requested;
        Window.FrameRendered += Frame;
        try
        {
            SendLikedActionMouse(0x200, 0, RailPoint(.15));
            SendLikedActionMouse(0x201, 1, RailPoint(.15));
            if (!_playback.SeekDragging || !_playerControls.Progress.IsMouseCaptured)
                throw new InvalidOperationException("The native slider did not capture the drag.");
            // Schedule on wall time, so stalled frames cannot slow down the input source.
            await Task.Run(async () =>
            {
                using var moves = new PeriodicTimer(TimeSpan.FromMilliseconds(12));
                for (var step = 1; step <= 80; step++)
                {
                    await moves.WaitForNextTickAsync(token).ConfigureAwait(false);
                    var point = RailPoint(.15 + step * .6 / 80);
                    dispatcher.BeginInvoke(() => Drag(point));
                }
            }, token);
            Drag(RailPoint(.75));
            requested = _playerControls.Progress.Value;
            if (Math.Abs(requested / _playerControls.Progress.Maximum - .75) > .025 || !_playback.SeekDragging)
                throw new InvalidOperationException($"The slider did not reach its preview: {requested:F1}/{_playerControls.Progress.Maximum:F1}; dragging={_playback.SeekDragging}.");
        }
        finally { Window.FrameRendered -= Frame; }
        var released = Stopwatch.GetTimestamp();
        SendLikedActionMouse(0x202, 0, RailPoint(.75));
        var dragResume = await WaitForSeekAsync(requested, released);
        var sorted = frames.Order().ToArray();
        if (sorted.Length < 10) throw new InvalidOperationException("Too few rendered frames during seek.");
        var input = handling.Order().ToArray();
        Console.WriteLine($"TRACK_SEEK_DRAG: frames={sorted.Length} p95={sorted[(int)(sorted.Length * .95)]:F1}ms max={sorted[^1]:F1}ms input_count={input.Length} input_p95={input[(int)(input.Length * .95)]:F2}ms input_max={input[^1]:F2}ms drag_ms={Stopwatch.GetElapsedTime(start, released).TotalMilliseconds:F0} audio_resume={dragResume:F0}ms");
        var click = new Point(wave.X + wave.Width * .25, wave.Y + wave.Height * .4);
        var clicked = Stopwatch.GetTimestamp();
        SendLikedActionMouse(0x201, 1, click); SendLikedActionMouse(0x202, 0, click);
        Console.WriteLine($"TRACK_SEEK_WAVE: audio_resume={await WaitForSeekAsync(_playerControls.Progress.Maximum * .25, clicked):F0}ms");
        Console.WriteLine($"TRACK_SEEK_RESIZED_OK: track={_playbackState.CurrentTrack?.Id}; viewport={Window.ClientSize}; PlayReady={_playbackState.AudioPlayer is Playback.WindowsPlayReadyAudioPlayer { HasProtectedSession: true }}");

        async Task<double> WaitForSeekAsync(double position, long inputTime)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            using var poll = new PeriodicTimer(TimeSpan.FromMilliseconds(10));
            double? firstPlaying = null;
            do
            {
                var state = _playbackState.AudioPlayer!.Poll();
                if (_playback.SeekDragging || _playback.Seeking || _playback.PendingSeek != null || Math.Abs(state.Position - position) >= 2 ||
                    !state.Playing || state.Buffering) continue;
                firstPlaying ??= state.Position;
                if (state.Position > firstPlaying) return Stopwatch.GetElapsedTime(inputTime).TotalMilliseconds;
            } while (await poll.WaitForNextTickAsync(deadline.Token));
            throw new InvalidOperationException("Playback did not advance after seeking.");
        }
    }

    private async Task ResizeTrackProbeWindowAsync(CancellationToken token)
    {
        var scale = Window.DpiScale;
        Window.Activate();
        foreach (var width in new[] { 1450, 1050, 1330, 1140 })
        {
            if (!ProbeSetWindowPos(Window.Handle, 0, 0, 0, (int)(width * scale), (int)(820 * scale), 0x16))
                throw new InvalidOperationException("Could not resize the track window.");
            await WaitForLoginFrameAsync().WaitAsync(token);
        }
    }

    private async Task ProbeTrackHeroScrollingAsync(CancellationToken token, Action? startLoading = null)
    {
        await ResizeTrackProbeWindowAsync(token);
        await WaitForTrackPageLiveAsync(() => _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) > 100);
        var max = SmoothScroll.Maximum(_shellControls.ShellScroll);
        var motion = _navigation.SmoothScrolls[_shellControls.ShellScroll];
        var handle = Window.Handle;
        var local = new Point(_shellControls.ShellScroll.Bounds.Center.X, 300);
        var screen = Window.ClientToScreen(local);
        var coordinates = (nint)(((int)Math.Round(screen.Y) << 16) | ((int)Math.Round(screen.X) & 0xffff));
        SendLikedActionMouse(0x200, 0, local);
        Console.WriteLine($"TRACK_WHEEL_SETUP track={_playbackState.CurrentTrack?.Id} comments={_track.Details.State!.Comments.Comments.Length} max={max:F0} viewport={Window.ClientSize}");

        var notch = Environment.GetEnvironmentVariable("POOKIE_SCROLL_NOTCH") == "1" ? 120 : 60;
        await Sweep(startLoading == null ? "hero-after-resize" : "hero-loading-after-resize", 0, notch, resize: true);
        if (startLoading == null && max >= 1400) await Sweep("below-hero", 700, 30);

        async Task Sweep(string name, double origin, int delta, bool resize = false)
        {
            motion.Stop(); _shellControls.ShellScroll.SetScrollOffsets(0, origin);
            await WaitForLoginFrameAsync().WaitAsync(token);
            var intervals = new List<double>();
            var movement = new List<double>();
            var slowFrames = new List<(long Frame, double Gap, DateTime At, bool Preparing, bool LoadingComments)>();
            var last = 0L;
            var firstInput = 0L;
            var firstHandled = 0L;
            var lastReversal = 0L;
            var inputDirection = 0;
            var actualDirection = 0;
            var reversals = 0;
            var resizeStarted = 0L;
            var resizeWall = default(DateTime);
            var resizeReturned = 0L;
            var resizePresented = 0L;
            var resizeCoalescing = false;
            var loadingAtInput = false;
            var resizeFrameMs = 0d;
            var directResizeFrame = false;
            var resizeBlurReady = false;
            var oldSize = Window.ClientSize;
            var firstMovedAt = 0L;
            var firstMovedFrame = 0L;
            var firstMovedDrawnAt = 0L;
            double firstMove = 0, reversed = 0, furthest = origin, previous = origin;
            void Drawn()
            {
                if (firstMovedDrawnAt == 0 && resizeStarted != 0 && Window.ClientSize != oldSize &&
                    Volatile.Read(ref firstInput) != 0 && Math.Abs(_shellControls.ShellScroll.VerticalOffset - origin) > .01)
                    firstMovedDrawnAt = Stopwatch.GetTimestamp();
            }
            void HandleWheel()
            {
                if (firstHandled != 0 || Volatile.Read(ref firstInput) == 0) return;
                firstHandled = Stopwatch.GetTimestamp();
                loadingAtInput = _playbackState.AudioPreparing;
            }
            void Frame()
            {
                var now = Stopwatch.GetTimestamp();
                var offset = _shellControls.ShellScroll.VerticalOffset;
                if (resizeStarted != 0 && resizePresented == 0 && Window.ClientSize != oldSize)
                {
                    resizePresented = now;
                    resizeFrameMs = Window.LastFramePerformanceStats.FrameMs;
                    directResizeFrame = WindowPresentation.DrawDirectly(Window);
                    resizeBlurReady = _shellControls.StartupHeader is ShellHeader header && HeaderBackdrop(header).Ready;
                }
                if (last != 0)
                {
                    var gap = Stopwatch.GetElapsedTime(last, now).TotalMilliseconds;
                    intervals.Add(gap);
                    if (Math.Abs(previous - offset) > .01) movement.Add(gap);
                    if (gap >= 35)
                        slowFrames.Add((Window.LastFramePerformanceStats.FrameIndex, gap, DateTime.UtcNow,
                            _playbackState.AudioPreparing, _track.Details.State?.CommentsLoading == true));
                }
                if (Math.Abs(offset - previous) > .01 && Volatile.Read(ref firstInput) is > 0 and var sent)
                {
                    if (firstMovedAt == 0 && (!resize || Window.ClientSize != oldSize))
                    {
                        firstMovedAt = now;
                        firstMovedFrame = Window.LastFramePerformanceStats.FrameIndex;
                        firstMove = Stopwatch.GetElapsedTime(sent, now).TotalMilliseconds;
                    }
                    var direction = Math.Sign(offset - previous);
                    if (direction != actualDirection && direction == Volatile.Read(ref inputDirection))
                    {
                        if (actualDirection != 0) reversals++;
                        actualDirection = direction;
                    }
                    if (reversed == 0 && reversals > 0 && Volatile.Read(ref lastReversal) is > 0 and var turn)
                        reversed = Stopwatch.GetElapsedTime(turn, now).TotalMilliseconds;
                }
                furthest = Math.Max(furthest, offset); last = now; previous = offset;
            }
            var firstFrame = Window.LastFramePerformanceStats.FrameIndex;
            motion.UserScrolling += HandleWheel;
            Window.FrameRendered += Drawn;
            WindowPresentation.FramePresented(Window) += Frame;
            try
            {
                if (resize)
                {
                    startLoading?.Invoke();
                    var dpi = Window.DpiScale;
                    resizeWall = DateTime.UtcNow;
                    resizeStarted = Stopwatch.GetTimestamp();
                    if (!ProbeSetWindowPos(handle, 0, 0, 0, (int)(1275 * dpi), (int)(850 * dpi), 0x16))
                        throw new InvalidOperationException("Could not resize before posting wheel input.");
                    resizeReturned = Stopwatch.GetTimestamp();
                    resizeCoalescing = _track.Details.IsResizeCoalescing;
                }
                await Task.Run(async () =>
                {
                    const int packetsPerDirection = 12;
                    using var ticks = new PeriodicTimer(TimeSpan.FromMilliseconds(16));
                    for (var i = 0; i < 8 * packetsPerDirection; i++)
                    {
                        if (i != 0) await ticks.WaitForNextTickAsync(token).ConfigureAwait(false);
                        else Volatile.Write(ref firstInput, Stopwatch.GetTimestamp());
                        var direction = i / packetsPerDirection % 2 == 0 ? 1 : -1;
                        if (i != 0 && i % packetsPerDirection == 0) Volatile.Write(ref lastReversal, Stopwatch.GetTimestamp());
                        Volatile.Write(ref inputDirection, direction);
                        if (!PostLikedActionMessage(handle, 0x20a, unchecked((uint)(-direction * delta << 16)), coordinates))
                            throw new InvalidOperationException("Could not post wheel input.");
                    }
                }, token);
                using var settle = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
                while (motion.IsRunning) await settle.WaitForNextTickAsync(token);
            }
            finally
            {
                motion.UserScrolling -= HandleWheel;
                Window.FrameRendered -= Drawn;
                WindowPresentation.FramePresented(Window) -= Frame;
                motion.Stop();
            }
            if (movement.Count < 10 || firstHandled == 0 || firstMove <= 0 || reversals < 4 || furthest - origin < 20 || furthest - _shellControls.ShellScroll.VerticalOffset < 20)
                throw new InvalidOperationException($"The native wheel did not move in both directions ({name}, offset={_shellControls.ShellScroll.VerticalOffset:F1}, maximum={furthest:F1}).");
            if (startLoading != null && !loadingAtInput)
                throw new InvalidOperationException("Playback was no longer preparing when the first wheel packet was handled.");
            if (resize && resizePresented == 0) throw new InvalidOperationException("The resized viewport was not rendered.");
            if (resize && !resizeBlurReady) throw new InvalidOperationException("The pinned header lost its blur on the first resized frame.");
            intervals.Sort(); movement.Sort();
            var afterResize = resizeReturned == 0 ? 0 : Stopwatch.GetElapsedTime(resizeReturned, firstInput).TotalMilliseconds;
            if (resize)
            {
                Console.WriteLine($"TRACK_RESIZE_MARK {resizeWall:O}");
                Console.WriteLine($"TRACK_RESIZE_FIRST {name}: first_frame={resizeFrameMs:F1}ms resize_to_frame={Stopwatch.GetElapsedTime(resizeStarted, resizePresented).TotalMilliseconds:F1}ms resize_to_movement={Stopwatch.GetElapsedTime(resizeStarted, firstMovedAt).TotalMilliseconds:F1}ms movement_frame={firstMovedFrame} set_window_pos={Stopwatch.GetElapsedTime(resizeStarted, resizeReturned).TotalMilliseconds:F1}ms coalescing={resizeCoalescing} direct={directResizeFrame} loading_at_input={loadingAtInput}");
                if (firstMovedDrawnAt != 0)
                    Console.WriteLine($"TRACK_RESIZE_PHASES {name}: wheel_to_draw={Stopwatch.GetElapsedTime(firstHandled, firstMovedDrawnAt).TotalMilliseconds:F1}ms draw_to_present={Stopwatch.GetElapsedTime(firstMovedDrawnAt, firstMovedAt).TotalMilliseconds:F1}ms");
            }
            foreach (var slow in slowFrames.OrderByDescending(frame => frame.Gap).Take(6))
                Console.WriteLine($"TRACK_WHEEL_SLOW {name}: frame={slow.Frame} gap={slow.Gap:F1}ms at={slow.At:O} audio_preparing={slow.Preparing} comments_loading={slow.LoadingComments}");
            Console.WriteLine($"TRACK_WHEEL_RESIZE {name}: movement_frames={movement.Count} p95={movement[(int)(movement.Count * .95)]:F1}ms max={intervals[^1]:F1}ms over33={intervals.Count(gap => gap >= 33)} first={firstMove:F1}ms input_queue={Stopwatch.GetElapsedTime(firstInput, firstHandled).TotalMilliseconds:F1}ms reverse={reversed:F1}ms reversals={reversals} resize_to_input={afterResize:F1}ms furthest={furthest:F0} final={_shellControls.ShellScroll.VerticalOffset:F0} frames={firstFrame}-{Window.LastFramePerformanceStats.FrameIndex}");
        }
    }

    private async Task WaitForTrackPageLiveAsync(Func<bool> ready)
    {
        var started = Stopwatch.GetTimestamp();
        while (!ready())
        {
            if (Stopwatch.GetElapsedTime(started) > TimeSpan.FromSeconds(30))
                throw new InvalidOperationException($"Live track UI did not settle: page={_navigation.CurrentPage.Value}; audio_ready={_playbackState.AudioReady}; preparing={_playbackState.AudioPreparing}; status={_navigation.Status.Value}");
            await WaitForLoginFrameAsync();
        }
    }
}
