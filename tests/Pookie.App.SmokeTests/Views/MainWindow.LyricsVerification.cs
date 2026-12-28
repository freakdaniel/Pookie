using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Lyrics;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyLyricsUiAsync()
    {
        if (Environment.GetEnvironmentVariable("POOKIE_LYRICS_CANVAS_PROBE") == "1")
        {
            try { await ProbeLyricsCanvasAsync(_runtime.Lifetime.Token); }
            catch (Exception error) { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("LYRICS_CANVAS_FAILED: " + error); }
            finally { Window.Close(); }
            return;
        }
        var original = _playbackState.AudioPlayer; var originalService = _playerControls.Lyrics.Service;
        var audio = new BufferFixturePlayer(); var provider = new LyricsFixtureProvider();
        using var service = new LyricsService(provider, Path.Combine(_runtime.DataPaths.Cache, "FixtureLyrics"));
        _playback.PollTimer.Stop(); _playbackState.AudioPlayer = audio; _playerControls.Lyrics.Service = service;
        try
        {
            var track = new SoundCloudTrack { Id = 901, Title = "Тестовая песня", Duration = 3000000, User = new() { Username = "Pookie preview" } };
            var published = TrackLyrics.Identify(track with { PublisherMetadata = new() { Artist = "Исполнитель", AlbumTitle = "Альбом" } });
            if (published.Artist != "Исполнитель" || published.Album != "Альбом" ||
                TrackLyrics.Identify(track with { PublisherMetadata = new() { Artist = " " } }).Artist != track.Author ||
                TrackLyrics.Identify(track with { FullDuration = track.Duration + 3000 }).TimingAvailable)
                throw new InvalidOperationException("Lyrics identity lost publisher metadata or treated a preview as a full recording.");
            _likes.ReplaceTracks(new([track], null)); _queue.SetQueue(track); await _playback.PlayAsync(track);
            if (provider.Calls != 0) throw new InvalidOperationException("Closed lyrics panel fetched the network.");
            var pixels = new byte[256 * 256 * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            { pixels[i] = 35; pixels[i + 1] = 125; pixels[i + 2] = 38; pixels[i + 3] = 255; }
            _artwork.SetPlayerArtwork(ImageSource.FromBgraPixels(256, 256, pixels), _playbackState.PlayGeneration);
            _playerControls.Expanded.SetOpen(true); _playerControls.Expanded.TogglePanel(PlayerPanel.Lyrics);
            VerifyDirectLyricsReveal();
            if (Environment.GetEnvironmentVariable("POOKIE_LYRICS_SWITCH_PROBE") == "1")
            {
                await ProbeLyricsSwitchAsync(track, provider);
                return;
            }
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.PanelAnimation.IsRunning && _playerControls.Lyrics.Skeleton.IsVisible);
            CaptureExpandedPanelPreview("lyrics-loading"); provider.Reply.SetResult(provider.Record);
            await WaitForLikedLayoutAsync(() => _playerControls.Lyrics.Result.Status == LyricsStatus.Synced && _playerControls.Lyrics.ListView.ActualHeight > 100 && _playerControls.Lyrics.Request == null);
            await VerifyLyricsLoadingFadeAsync("lyrics-transition");
            audio.State = new(12, 3000, false, false, false); _playback.Poll(); await Task.Delay(900, _runtime.Lifetime.Token);
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            for (var i = 0; i < 2000; i++) _playerControls.Lyrics.Tick(12, false);
            Console.WriteLine($"LYRICS_STEADY_TICKS: repeats=2000; elapsed_ms={System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F2}; bytes={GC.GetAllocatedBytesForCurrentThread() - allocated}");
            var active = _playerControls.Lyrics.Rows.Single(pair => pair.Value.Row?.Index == 4);
            if (_playerControls.Lyrics.ActiveLine != 4 || Math.Abs(active.Key.Bounds.Y + active.Key.ActualHeight / 2 - _playerControls.Lyrics.Scroll.Bounds.Y - _playerControls.Lyrics.Scroll.ActualHeight * .4) > 4 || active.Value.Text.Foreground.A / 255d < .99)
                throw new InvalidOperationException("Active lyric was not centered/highlighted.");
            if (_playerControls.Lyrics.Rows.Count > 64) throw new InvalidOperationException("Lyrics materialized all 1000 rows instead of virtualizing them.");
            CaptureExpandedPanelPreview("lyrics-synced");
            if (OperatingSystem.IsLinux()) VerifyScaledLyricInk(active.Value.Zoom);
            await VerifyLyricEmphasisAsync();
            await VerifyLyricsFollowPixelAlignmentAsync();
            var restingGap = _playerControls.Lyrics.Rows.Values.Single(view => view.Row?.Index == 3);
            if (LyricsWaveDots.Diameter <= 10 || restingGap.Dots.WaveAmount != 0 ||
                Enumerable.Range(0, 3).Any(index => restingGap.Dots.VerticalOffset(index) != 0) ||
                Math.Abs(restingGap.Dots.Foreground.A / 255d - restingGap.Text.Foreground.A / 255d) > .01)
                throw new InvalidOperationException("Inactive dots were not thicker, aligned and shaded like lyric lines.");
            await Task.Delay(300, _runtime.Lifetime.Token); _playback.Poll();
            if (_playerControls.Lyrics.ActiveLine != 4) throw new InvalidOperationException("Paused lyrics advanced with wall time.");
            var lineFrames = new List<double>();
            long previousFrame = 0;
            void SampleLineScroll()
            {
                if (!_navigation.SmoothScrolls[_playerControls.Lyrics.Scroll].IsRunning) { previousFrame = 0; return; }
                var now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (previousFrame != 0) lineFrames.Add(System.Diagnostics.Stopwatch.GetElapsedTime(previousFrame, now).TotalMilliseconds);
                previousFrame = now;
            }
            Window.FrameRendered += SampleLineScroll;
            try { await VerifyLyricsFollowAcrossWrappedLinesAsync(audio); }
            finally { Window.FrameRendered -= SampleLineScroll; }
            lineFrames.Sort();
            if (lineFrames.Count > 0)
                Console.WriteLine($"LYRICS_FOLLOW_TIMING: p95_ms={lineFrames[(lineFrames.Count - 1) * 95 / 100]:F1}; frames={lineFrames.Count}; max_ms={lineFrames[^1]:F1}");

            Window.Activate();
            await WaitForLikedLayoutAsync(() => Window.IsActive);
            RouteExpandedPointer(new Point(1, 1));
            var next = _playerControls.Lyrics.Rows.First(pair => pair.Value.Row?.Index == 5);
            // A previous native test can leave the OS cursor over this row.
            // Start from its actual resting color before sampling the hover.
            await WaitForLikedLayoutAsync(() => !next.Value.Hovered && next.Value.Text.Foreground.A == (byte)Math.Round(.48 * 255));
            var beforeHover = next.Value.Text.Foreground.A / 255d;
            RouteExpandedPointer(new Point(next.Key.Bounds.X + next.Key.ActualWidth / 2, next.Key.Bounds.Y + next.Key.ActualHeight / 2));
            await Task.Delay(80, _runtime.Lifetime.Token);
            if (next.Value.Text.Foreground.A / 255d <= beforeHover || next.Value.Text.Foreground.A / 255d >= 1)
                throw new InvalidOperationException($"Lyric hover had no intermediate animation: before={beforeHover}, after={next.Value.Text.Foreground.A / 255d}, hovered={next.Value.Hovered}, active={Window.IsActive}, bounds={next.Key.Bounds}.");
            await Task.Delay(220, _runtime.Lifetime.Token);
            if (next.Value.Text.Foreground.A / 255d < .99 || next.Key.Background != Color.Transparent || !next.Value.Zoom.Transform.IsIdentity)
                throw new InvalidOperationException("Lyric hover did not highlight the text transparently.");
            RouteWaveformClick(new Point(next.Key.Bounds.X + next.Key.ActualWidth / 2, next.Key.Bounds.Y + next.Key.ActualHeight / 2));
            await WaitForLikedLayoutAsync(() => audio.SeekCount > 0);
            if (Math.Abs(audio.State.Position - 15) > .001) throw new InvalidOperationException("Clicking a lyric did not seek to its timestamp.");
            RouteExpandedPointer(new Point(1, 1));
            await VerifyLyricsProgressSeekingAsync(audio);

            // The real seven-second timer is reset by another wheel event.
            var wheelPoint = new Point(_playerControls.Lyrics.Scroll.Bounds.X + 40, _playerControls.Lyrics.Scroll.Bounds.Y + 80);
            RouteSearchTestWheel(wheelPoint); await Task.Delay(650, _runtime.Lifetime.Token);
            var offset = _playerControls.Lyrics.Scroll.VerticalOffset;
            audio.State = audio.State with { Position = 90 }; _playback.Poll(); await Task.Delay(1800, _runtime.Lifetime.Token);
            if (_playerControls.Lyrics.Follow || Math.Abs(offset - _playerControls.Lyrics.Scroll.VerticalOffset) > 1)
                throw new InvalidOperationException("Lyric changes took over a manually scrolled viewport.");
            RouteSearchTestWheel(wheelPoint); await Task.Delay(5500, _runtime.Lifetime.Token);
            if (_playerControls.Lyrics.Follow) throw new InvalidOperationException("Auto-follow timer did not restart after scrolling.");
            await WaitForLikedLayoutAsync(() => _playerControls.Lyrics.Follow); await Task.Delay(900, _runtime.Lifetime.Token);
            var followed = _playerControls.Lyrics.Rows.Single(pair => pair.Value.Row?.Index == 30).Key;
            if (Math.Abs(followed.Bounds.Y + followed.ActualHeight / 2 - _playerControls.Lyrics.Scroll.Bounds.Y - _playerControls.Lyrics.Scroll.ActualHeight * .4) > 4)
                throw new InvalidOperationException("Timed return did not smoothly center the current line.");

            // Moving within the active line's viewport uses the shorter idle delay.
            var centeredOffset = _playerControls.Lyrics.Scroll.VerticalOffset;
            RouteSearchTestWheel(wheelPoint, 2);
            await Task.Delay(1800, _runtime.Lifetime.Token);
            if (_playerControls.Lyrics.Follow || centeredOffset - _playerControls.Lyrics.Scroll.VerticalOffset < 30 ||
                !_playerControls.Lyrics.Scroll.Bounds.Contains(followed.Bounds.Center))
                throw new InvalidOperationException("Nearby lyric scrolling did not preserve the active line during the short pause.");
            await WaitForLikedLayoutAsync(() => _playerControls.Lyrics.Follow, timeoutMs: 1600);
            Console.WriteLine("LYRICS_FOLLOW_DELAY_OK: short return with the active line visible and seven-second return elsewhere");

            audio.State = audio.State with { Position = 9, Playing = true }; _playback.Poll();
            await WaitForLikedLayoutAsync(() => _playerControls.Lyrics.Rows.Values.Any(view => view.Row?.Index == 3 && view.Dots.IsVisible));
            await Task.Delay(80, _runtime.Lifetime.Token);
            var startingGap = _playerControls.Lyrics.Rows.Values.Single(view => view.Row?.Index == 3);
            if (startingGap.Dots.WaveAmount <= 0 || startingGap.Dots.WaveAmount >= 1 || startingGap.Dots.Foreground.A / 255d >= 1)
                throw new InvalidOperationException("Wave dots snapped into movement or active color.");
            await Task.Delay(350, _runtime.Lifetime.Token);
            var gap = _playerControls.Lyrics.Rows.Values.Single(view => view.Row?.Index == 3);
            if (!gap.Dots.IsVisible || gap.Text.IsVisible || !gap.Zoom.Transform.IsIdentity)
                throw new InvalidOperationException("Timed gap did not use the unscaled wave dots.");
            var phase = gap.Dots.Phase; await Task.Delay(150, _runtime.Lifetime.Token);
            if (phase == gap.Dots.Phase) throw new InvalidOperationException("Wave dots did not move while playing.");
            audio.State = audio.State with { Playing = false }; _playback.Poll();
            phase = gap.Dots.Phase; await Task.Delay(250, _runtime.Lifetime.Token);
            if (phase != gap.Dots.Phase) throw new InvalidOperationException("Wave dots kept moving on pause.");
            await Task.Delay(150, _runtime.Lifetime.Token);
            if (gap.Dots.WaveAmount != 0) throw new InvalidOperationException("Paused dots did not settle into a row.");
            audio.State = audio.State with { Playing = true }; _playback.Poll(); await Task.Delay(400, _runtime.Lifetime.Token);
            CaptureExpandedPanelPreview("lyrics-gap");
            audio.State = audio.State with { Position = 12 }; _playback.Poll(); await Task.Delay(80, _runtime.Lifetime.Token);
            if (gap.Dots.WaveAmount <= 0 || gap.Dots.WaveAmount >= 1 || gap.Dots.Foreground.A / 255d <= .48 || gap.Dots.Foreground.A / 255d >= 1)
                throw new InvalidOperationException("Completed gap did not smoothly settle or dim.");
            await Task.Delay(350, _runtime.Lifetime.Token);
            if (gap.Dots.WaveAmount != 0 || Math.Abs(gap.Dots.Foreground.A / 255d - .48) > .01)
                throw new InvalidOperationException("Completed gap did not return to an aligned inactive row.");
            CaptureExpandedPanelPreview("lyrics-gap-settled");

            _playerControls.Lyrics.PauseFollowing(); _playerControls.Lyrics.ListView.ScrollIntoView(_playerControls.Lyrics.Items.DataCount - 2);
            await WaitForLikedLayoutAsync(() => _playerControls.Lyrics.Rows.Values.Any(view => view.Row?.Index == -3 && view.Credit is { ActualWidth: > 0 }));
            var credit = _playerControls.Lyrics.Rows.Values.Single(view => view.Row?.Index == -3).Credit!;
            if (credit.FindVisualChild<TextBlock>() is not TextBlock { Text: "Текст предоставлен" } label ||
                label.Foreground != TextAppearance.Secondary ||
                credit.FindVisualChild<Image>() is not Image { Source: ImageSource { PixelWidth: 200, PixelHeight: 200 } } ||
                !credit.IsVisible || !credit.IsHitTestVisible || !credit.Focusable)
                throw new InvalidOperationException("The LRCLIB credit lost its clickable button or official logo.");
            CaptureExpandedPanelPreview("lyrics-credit");
            var lrclib = _playerControls.Lyrics.Result;
            _playerControls.Lyrics.Apply(new(LyricsStatus.Plain, lrclib.Document! with { Source = LrcRedSearch.Name, Lines = [] }));
            _playerControls.Lyrics.ListView.ScrollIntoView(_playerControls.Lyrics.Items.DataCount - 2);
            await WaitForLikedLayoutAsync(() => _playerControls.Lyrics.Rows.Values.Any(view => view.Row?.Index == -3 &&
                view.CreditProvider == LrcRedSearch.Name && view.Credit is { IsVisible: true, IsHitTestVisible: true, Focusable: true }));
            var fallbackCredit = _playerControls.Lyrics.Rows.Values.Single(view => view.Row?.Index == -3).Credit!;
            if (!_playerControls.Lyrics.ListView.IsVisible || _playerControls.Lyrics.Message.IsVisible || _playerControls.Lyrics.ActiveLine != -1 ||
                fallbackCredit.FindVisualChild<Image>() != null ||
                VisualTree.Find(fallbackCredit, element => element is TextBlock { Text: LrcRedSearch.Name }) == null)
                throw new InvalidOperationException("Untimed lrc.red lyrics were not shown with their own credit.");
            CaptureExpandedPanelPreview("lyrics-credit-lrc-red");
            _playerControls.Lyrics.Apply(lrclib);
            _playerControls.Lyrics.ResumeFollowing();
            _playerControls.Expanded.SetOpen(false); await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning);
            _playerControls.Expanded.SetOpen(true); VerifyDirectLyricsReveal(); await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning);
            if (provider.Calls != 1) throw new InvalidOperationException("Reopening lyrics repeated a resolved lookup.");
            _playerControls.Expanded.TogglePanel(PlayerPanel.Lyrics);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.PanelAnimation.IsRunning);
            _playerControls.Expanded.TogglePanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.PanelAnimation.IsRunning);
            _playerControls.Expanded.TogglePanel(PlayerPanel.Queue);
            // Reopen during the closing motion: retained queue content must not slide out.
            _playerControls.Expanded.TogglePanel(PlayerPanel.Lyrics); VerifyDirectLyricsReveal();
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.PanelAnimation.IsRunning);
            _playerControls.Expanded.TogglePanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.PanelAnimation.IsRunning && _playerControls.Expanded.Panel.ContentOpacity == 1);
            _playerControls.Expanded.TogglePanel(PlayerPanel.Lyrics);
            if (_playerControls.Expanded.PanelAnimation.IsRunning || _playerControls.Expanded.Panel.Transition.Kind != ContentTransitionKind.Slide || _playerControls.Expanded.Panel.ContentOpacity >= 1)
                throw new InvalidOperationException("Switching two visible panels lost the content transition.");
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.PanelAnimation.IsRunning && _playerControls.Expanded.Panel.ContentOpacity == 1);

            var plain = provider.Record with { SyncedLyrics = null, PlainLyrics = "Первая строка без времени\nВторая строка без времени" };
            _playerControls.Lyrics.Apply(new(LyricsStatus.Plain, plain.ToDocument()));
            await Task.Delay(350, _runtime.Lifetime.Token); await WaitForLoginFrameAsync(); CaptureExpandedPanelPreview("lyrics-plain");
            if (_playerControls.Lyrics.Rows.Values.Any(view => view.Row is { Index: >= 0 } && !view.Zoom.Transform.IsIdentity))
                throw new InvalidOperationException("Plain lyrics retained a highlighted row after recycling.");
            if (_playerControls.Lyrics.Rows.Keys.Any(button => button.IsHitTestVisible)) throw new InvalidOperationException("Plain text offered timestamp seeking.");
            foreach (var status in new[] { LyricsStatus.NotFound, LyricsStatus.Instrumental, LyricsStatus.Unavailable })
            {
                _playerControls.Lyrics.Apply(new(LyricsStatus.Loading)); await WaitForLoginFrameAsync();
                _playerControls.Lyrics.Apply(new(status)); await VerifyLyricsLoadingFadeAsync("lyrics-empty-transition");
                if (!_playerControls.Lyrics.Message.IsVisible || _playerControls.Lyrics.Message.Text != "Для текущего трека\nотсутствует текст" || _playerControls.Lyrics.Message.FontWeight != FontWeight.Bold ||
                    Math.Abs(_playerControls.Lyrics.Message.FontSize - _playerControls.Lyrics.FontSize) > .1)
                    throw new InvalidOperationException("Missing text was not a two-line active-style caption.");
            }
            CaptureExpandedPanelPreview("lyrics-empty");
            _playerControls.Lyrics.Apply(new(LyricsStatus.Synced, provider.Record.ToDocument()));
            Window.WindowState = WindowState.Normal;
            Window.WindowSize = WindowSize.Resizable(1000, 680, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => _playerControls.Lyrics.Scroll.ActualWidth < 500 && _playerControls.Lyrics.FontSize <= 32 && !_playerControls.Expanded.Layout.IsMeasureDirty);
            await Task.Delay(650, _runtime.Lifetime.Token); CaptureExpandedPanelPreview("lyrics-narrow");
            Window.WindowSize = WindowSize.Resizable(1440, 900, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => _playerControls.Lyrics.Scroll.ActualWidth > 500);

            var spedIdentity = new LyricsIdentity(track.Id, track.Title + " (ꜱᴘᴇᴇᴅ + reverb by DJ Speed)", track.Author, 2500);
            var adjusted = LyricsMatcher.SpedUpDocument(spedIdentity, provider.Record);
            _playerControls.Lyrics.Apply(new(LyricsStatus.Synced, adjusted));
            audio.State = audio.State with { Position = 50 }; _playback.Poll();
            await WaitForLikedLayoutAsync(() => _playerControls.Lyrics.ActiveLine == 20 && _playerControls.Lyrics.Rows.Values.Any(view => view.Row?.Index == 21));
            await Task.Delay(650, _runtime.Lifetime.Token);
            var spedRow = _playerControls.Lyrics.Rows.First(pair => pair.Value.Row?.Index == 21).Key;
            RouteWaveformClick(new Point(spedRow.Bounds.X + spedRow.ActualWidth / 2, spedRow.Bounds.Y + spedRow.ActualHeight / 2));
            await WaitForLikedLayoutAsync(() => Math.Abs(audio.State.Position - 52.5) < .001);
            CaptureExpandedPanelPreview("lyrics-spedup");
            _playerControls.Lyrics.Apply(new(LyricsStatus.Synced, provider.Record.ToDocument()));

            var calls = provider.Calls;
            var track2 = track with { Id = 902, Title = "Новый трек" };
            provider.Record = provider.Record with { TrackName = "Новый трек" };
            provider.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await _playback.PlayAsync(track2); await WaitForLikedLayoutAsync(() => provider.Calls == calls + 1);
            var oldReply = provider.Reply;
            var windowThread = Environment.CurrentManagedThreadId;
            var cancelled = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = provider.LastToken.Register(() => cancelled.TrySetResult(Environment.CurrentManagedThreadId));
            provider.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            provider.Record = provider.Record with { TrackName = "Следующий трек" };
            await _playback.PlayAsync(track2 with { Id = 903, Title = "Следующий трек" });
            if (await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(3)) == windowThread)
                throw new InvalidOperationException("Superseded lyrics lookup cancelled on the window thread.");
            oldReply.SetResult(provider.Record with { TrackName = "Новый трек" });
            await WaitForLikedLayoutAsync(() => provider.Calls == calls + 2); provider.Reply.SetResult(provider.Record);
            await WaitForLikedLayoutAsync(() => _playerControls.Lyrics.Result.Document?.Title == "Следующий трек");
            if (_playerControls.Lyrics.Identity?.TrackId != 903) throw new InvalidOperationException("Late lyric reply replaced the selected track.");
            await VerifyPlainLyricsTrackSwitchAsync(audio, provider, track with { Id = 904, Title = "Трек без таймкодов" });
            await VerifyDelayedLyricsRevealAsync(provider, track with { Id = 905, Title = "Песня (с intro concert)" });
            await VerifyDelayedLyricsRevealAsync(provider, track with { Id = 906, Title = "Песня" });
            Console.WriteLine("LYRICS_UI_OK: direct panel reveal without queue slides, skeleton crossfade to text/missing, larger shaded wave dots with smooth aligned start/finish, 1000 virtualized lines, original/scaled click seeking and highlighting, seven-second return, end credit, responsive layout and stale replies");
        }
        catch (Exception error) { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("LYRICS_UI_FAILED: " + error); }
        finally { _playbackState.AudioPlayer = original; _playerControls.Lyrics.Service = originalService; Window.Close(); }
    }

    private async Task VerifyPlainLyricsTrackSwitchAsync(BufferFixturePlayer audio, LyricsFixtureProvider provider, SoundCloudTrack track)
    {
        var motion = _navigation.SmoothScrolls[_playerControls.Lyrics.Scroll];
        audio.State = audio.State with { Position = 90 };
        _playback.Poll();
        await WaitForLikedLayoutAsync(() => _playerControls.Lyrics.Scroll.VerticalOffset > 1500 && !motion.IsRunning);
        motion.Scroll(300);

        provider.Record = provider.Record with
        {
            TrackName = track.Title,
            SyncedLyrics = null,
            PlainLyrics = string.Join('\n', Enumerable.Range(0, 75).Select(index => index % 5 == 2
                ? $"Длинная строка {index}, которая переносится при прокрутке текста"
                : $"Строка {index}"))
        };
        provider.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.Reply.SetResult(provider.Record);
        var firstPaint = new TaskCompletionSource<(double Offset, bool FirstLine)>();
        void Sample()
        {
            if (_playerControls.Lyrics.Result.Status == LyricsStatus.Plain && _playerControls.Lyrics.Content.Strength > 0)
                firstPaint.TrySetResult((_playerControls.Lyrics.Scroll.VerticalOffset, _playerControls.Lyrics.Rows.Any(pair =>
                    pair.Value.Row?.Index == 0 && _playerControls.Lyrics.Scroll.Bounds.Contains(pair.Key.Bounds.Center))));
        }
        Window.FrameRendered += Sample;
        try
        {
            await _playback.PlayAsync(track);
            var first = await firstPaint.Task.WaitAsync(TimeSpan.FromSeconds(4), _runtime.Lifetime.Token);
            if (first.Offset > 1 || !first.FirstLine || motion.IsRunning)
                throw new InvalidOperationException($"Plain lyrics opened at {first.Offset} with first line visible={first.FirstLine} and scrolling={motion.IsRunning}.");
        }
        finally { Window.FrameRendered -= Sample; }

        await WaitForLikedLayoutAsync(() => !_playerControls.Lyrics.Reveal.IsRunning);
        _playerControls.Lyrics.Scroll.SetScrollOffsets(0, SmoothScroll.Maximum(_playerControls.Lyrics.Scroll));
        await WaitForLoginFrameAsync();
        var before = _playerControls.Lyrics.Scroll.VerticalOffset;
        var point = new Point(_playerControls.Lyrics.Scroll.Bounds.X + 40, _playerControls.Lyrics.Scroll.Bounds.Y + 80);
        RouteSearchTestWheel(point, 3);
        await WaitForLikedLayoutAsync(() => !motion.IsRunning);
        var after = _playerControls.Lyrics.Scroll.VerticalOffset;
        audio.State = audio.State with { Position = 160 };
        _playback.Poll();
        await WaitForLoginFrameAsync();
        if (after <= 1 || before - after < 80 || Math.Abs(after - _playerControls.Lyrics.Scroll.VerticalOffset) > 1)
            throw new InvalidOperationException($"Scrolling plain lyrics up did not settle independently of playback: {before} → {after} → {_playerControls.Lyrics.Scroll.VerticalOffset}.");
        Console.WriteLine("LYRICS_PLAIN_SCROLL_OK: first visible line after changing tracks and independent manual upward scrolling");
    }

    private async Task VerifyDelayedLyricsRevealAsync(LyricsFixtureProvider provider, SoundCloudTrack track)
    {
        const string url = "https://wave.sndcdn.com/intro-fixture.json";
        track = track with { Duration = 117000, WaveformUrl = url };
        var panel = _playerControls.Lyrics;
        var studio = new LyricsCandidate
        {
            Id = 9051, TrackName = "Песня", ArtistName = track.Author, Duration = 117,
            SyncedLyrics = "[00:12]One\n[00:15]Two\n[00:18]Three\n[00:21]Four\n[00:24]Five\n[00:38]Verse\n" +
                "[01:12]One\n[01:15]Two\n[01:18]Three\n[01:21]Four\n[01:24]Five\n[01:45]Last\n[01:47]"
        };
        provider.TimingReply = null;
        provider.Record = studio;
        provider.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.Reply.SetResult(studio);
        var service = panel.Service;
        var token = _runtime.Lifetime.Token;
        await Task.Run(() => service.ResolveAsync(TrackLyrics.Identify(track), token), token);
        var random = new Random(31);
        var samples = Enumerable.Range(0, 1170).Select(_ => .5f + .5f * random.NextSingle()).ToArray();
        Array.Fill(samples, .1f, 180, 30);
        Array.Copy(samples, 200, samples, 800, 160);
        _rows.WaveformRequests[url] = Task.FromResult<float[]?>(samples);
        var delayed = provider.TimingReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = provider.Calls;
        await _playback.PlayAsync(track);
        await WaitForLikedLayoutAsync(() => provider.Calls > calls);
        await Task.Delay(350, _runtime.Lifetime.Token);
        var pending = panel.Result.Status;
        var loading = panel.Skeleton.IsVisible && panel.Content.Strength == 0;
        delayed.SetResult([studio with { Duration = 108 }, studio with { Id = 9052, Duration = 108 }]);
        await WaitForLikedLayoutAsync(() => panel.Request == null && panel.Content.Strength > 0 &&
            panel.Rows.Values.Any(view => view.Row?.Index == 2));
        var row = panel.Rows.Values.Single(view => view.Row?.Index == 2);
        if (!loading || pending != LyricsStatus.Loading || panel.Result.Status != LyricsStatus.Synced ||
            panel.Result.Document?.Lines[0].Start != 21 || row.Text.Foreground.A != row.TargetAlpha)
            throw new InvalidOperationException($"Delayed lyrics flashed an intermediate layout or color: {pending} → {panel.Result.Status}, alpha {row.Text.Foreground.A}/{row.TargetAlpha}.");
        Console.WriteLine($"LYRICS_DELAYED_REVEAL_OK: {track.Title} revealed once with corrected intro timing and final ink");
    }

    private async Task ProbeLyricsSwitchAsync(SoundCloudTrack track, LyricsFixtureProvider provider)
    {
        // BufferFixturePlayer ignores the file. Generating 12 seconds of PCM
        // here would measure a synchronous file write on every selection.
        _playback.LocalAudioSource = _ => "fixture.wav";
        var lyrics = _playerControls.Lyrics;
        var token = _runtime.Lifetime.Token;
        Application.Current.RenderLoopSettings.TargetFps = 144;
        Window.WindowSize = WindowSize.Resizable(1189, 680);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning && !_playerControls.Expanded.PanelAnimation.IsRunning);
        await Task.Delay(400, token);
        Console.WriteLine($"LYRICS_VIEW size={Window.ClientSize} dpi={Window.DpiScale}");
        // Compare first lookup, switching with a steady background and
        // switching while the previous and current covers blend together.
        for (var pass = 0; pass <= 8; pass++)
        {
            var next = track with { Id = track.Id + pass };
            if (pass > 4)
            {
                var pixels = new byte[256 * 256 * 4];
                for (var i = 0; i < pixels.Length; i += 4)
                {
                    pixels[i] = (byte)(pass * 25); pixels[i + 1] = 100;
                    pixels[i + 2] = (byte)(pass % 2 == 0 ? 205 : 40); pixels[i + 3] = 255;
                }
                _artwork.Loader.LibraryCoverCache[next.Id] = ImageSource.FromBgraPixels(256, 256, pixels);
                next = next with { Title = $"Трек {pass}" };
                provider.Record = provider.Record with { TrackName = next.Title, Id = 9001 + pass };
                provider.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
                provider.Reply.SetResult(provider.Record);
            }
            var frames = new List<(string Stage, double Interval, double Work, double Layout, double Render, double Present)>(256);
            long last = System.Diagnostics.Stopwatch.GetTimestamp();
            void Presented()
            {
                var now = System.Diagnostics.Stopwatch.GetTimestamp();
                var s = Window.LastFramePerformanceStats;
                var stage = lyrics.Result.Status == LyricsStatus.Loading ? "loading" : "reveal";
                frames.Add((stage, System.Diagnostics.Stopwatch.GetElapsedTime(last, now).TotalMilliseconds, s.FrameMs, s.LayoutMs, s.RenderBodyMs, s.PresentMs));
                last = now;
            }
            WindowPresentation.FramePresented(Window) += Presented;
            try
            {
                if (pass == 0) provider.Reply.SetResult(provider.Record);
                else await _playback.PlayAsync(next);
                await WaitForLikedLayoutAsync(() => lyrics.Request == null && !lyrics.Reveal.IsRunning && !lyrics.Skeleton.IsVisible, 8000);
                if (lyrics.Identity?.TrackId != next.Id || lyrics.Result.Status != LyricsStatus.Synced ||
                    lyrics.ActiveLine < 0 || !lyrics.ListView.IsVisible)
                    throw new InvalidOperationException($"Lyrics switch did not finish: {lyrics.Result.Status}, {lyrics.ActiveLine}.");
            }
            finally { WindowPresentation.FramePresented(Window) -= Presented; }
            if (!frames.Any(f => f.Stage == "reveal") || pass > 0 && !frames.Any(f => f.Stage == "loading"))
                throw new InvalidOperationException("Missing frames during lyrics switch.");
            foreach (var group in frames.GroupBy(f => f.Stage))
            {
                var sorted = group.OrderBy(f => f.Interval).ToArray();
                var peak = sorted[^1];
                var index = (int)Math.Ceiling(sorted.Length * .95) - 1;
                var work = sorted.Select(f => f.Work).Order().ToArray();
                Console.WriteLine($"LYRICS_SWITCH pass={pass} stage={group.Key} frames={sorted.Length} " +
                    $"p95={sorted[index].Interval:F2} max={peak.Interval:F2} over10={sorted.Count(f => f.Interval > 10)} " +
                    $"work95={work[index]:F2} workMax={work[^1]:F2} peakWork={peak.Work:F2} " +
                    $"layout={peak.Layout:F2} render={peak.Render:F2} present={peak.Present:F2}");
            }
            await Task.Delay(200, token);
        }
    }

    private void VerifyDirectLyricsReveal()
    {
        if (_playerControls.Expanded.Panel.Content != _playerControls.Expanded.LyricsContent || _playerControls.Expanded.Panel.ContentOpacity != 1)
            throw new InvalidOperationException("Opening hidden lyrics started a content slide.");
        ((IVisualTreeHost)_playerControls.Expanded.Panel).VisitChildren(element =>
        {
            if (element == _playerControls.Expanded.QueueContent) throw new InvalidOperationException("Hidden queue appeared as outgoing lyrics content.");
            return true;
        });
    }

    private async Task VerifyLyricsProgressSeekingAsync(BufferFixturePlayer audio)
    {
        foreach (var playing in new[] { true, false })
        foreach (var target in new[] { 120.5, 21.5, 0, 15 })
        {
            audio.State = audio.State with { Playing = playing };
            var seeks = audio.SeekCount;
            _playback.BeginSeekDrag(); _playerControls.Expanded.Progress.Value = target; _playback.Poll();
            if (audio.SeekCount != seeks || _playerControls.Lyrics.ActiveLine != _playerControls.Lyrics.Result.Document!.ActiveLine(target))
                throw new InvalidOperationException("Expanded slider lost the lyric preview or sought before release.");
            _playback.EndSeekDrag(); await WaitForLikedLayoutAsync(() => !_playback.Seeking);
            _playback.Poll();
            if (audio.SeekCount != seeks + 1 || Math.Abs(audio.State.Position - target) > .001 ||
                _playerControls.Lyrics.ActiveLine != _playerControls.Lyrics.Result.Document.ActiveLine(audio.State.Position))
                throw new InvalidOperationException("Forward/backward expanded seeking lost the audio/lyric timestamp.");
            audio.State = audio.State with { Position = target + 1 }; _playback.Poll();
            if (_playerControls.Lyrics.ActiveLine != _playerControls.Lyrics.Result.Document.ActiveLine(target + 1))
                throw new InvalidOperationException("Lyrics retained a seek offset during subsequent playback.");
        }
        audio.State = audio.State with { Position = 15 }; _playback.Poll();
        Console.WriteLine("LYRICS_SEEK_OK: forward/backward/zero slider drags while playing and paused, preview, one commit and subsequent lyric timing");
    }

    private void VerifyScaledLyricInk(TransformDecorator zoom)
    {
        // The tall right edge of и used to bleed into the left gutter of т.
        // A bold stem in this fixture is wider than one isolated pixel.
        var pixels = CaptureSectionButton(zoom);
        var stride = (int)Math.Ceiling(zoom.ActualWidth * Window.DpiScale) * 4;
        var ink = false;
        for (var x = 7; x < stride - 4; x += 4)
        {
            var streak = 0;
            for (var i = x; i < pixels.Length; i += stride)
            {
                ink |= pixels[i] > 200;
                streak = pixels[i] > 4 && pixels[i - 4] == 0 && pixels[i + 4] == 0 ? streak + 1 : 0;
                if (streak >= 8) throw new InvalidOperationException($"Stray vertical line in active lyric at pixel {x / 4}.");
            }
        }
        if (!ink) throw new InvalidOperationException("The enlarged lyric had no visible text.");
    }

    private async Task VerifyLyricEmphasisAsync()
    {
        var current = _playerControls.Lyrics.Rows.Values.Single(view => view.Row?.Index == 4);
        var next = _playerControls.Lyrics.Rows.Values.Single(view => view.Row?.Index == 5);
        var currentBounds = current.Text.Bounds;
        var nextBounds = next.Text.Bounds;
        var reduced = _playerControls.Expanded.Layout.ReduceMotion;
        _playerControls.Lyrics.PauseFollowing();
        try
        {
            _playerControls.Expanded.Layout.ReduceMotion = false;
            _playerControls.Lyrics.Tick(15, false);
            await WaitForLikedLayoutAsync(() => next.Zoom.Transform.M11 > 1 && next.Zoom.Transform.M11 < LyricsPanelController.ActiveLyricScale.M11 &&
                current.Zoom.Transform.M11 > 1 && current.Zoom.Transform.M11 < LyricsPanelController.ActiveLyricScale.M11);
            await WaitForLikedLayoutAsync(() => next.Zoom.Transform == LyricsPanelController.ActiveLyricScale && current.Zoom.Transform.IsIdentity);
            var painted = next.Text.TranslateRect(new Rect(Point.Zero, nextBounds.Size), Window);
            if (current.Text.Bounds != currentBounds || next.Text.Bounds != nextBounds ||
                painted.Width <= nextBounds.Width || Math.Abs(painted.Center.X - nextBounds.Center.X) > .5 ||
                Math.Abs(painted.Center.Y - nextBounds.Center.Y) > .5 || !_playerControls.Lyrics.Scroll.Bounds.Contains(painted))
                throw new InvalidOperationException($"Active lyric moved or clipped while growing from {nextBounds} to {painted}.");

            _playerControls.Expanded.Layout.ReduceMotion = true;
            _playerControls.Lyrics.Tick(12, false);
            if (current.Zoom.Transform != LyricsPanelController.ActiveLyricScale || !next.Zoom.Transform.IsIdentity)
                throw new InvalidOperationException("Reduced motion should apply the active line's size immediately.");
        }
        finally
        {
            _playerControls.Expanded.Layout.ReduceMotion = reduced;
            _playerControls.Lyrics.ResumeFollowing();
        }
    }

    private async Task VerifyLyricsFollowPixelAlignmentAsync()
    {
        var scroll = _navigation.SmoothScrolls[_playerControls.Lyrics.Scroll];
        var height = _playerControls.Lyrics.Scroll.Height;
        var scale = Window.DpiScale;
        // At this viewport height the 40% anchor falls between device pixels.
        var testHeight = (Math.Floor(_playerControls.Lyrics.Scroll.ActualHeight * scale / 5) * 5 - 1) / scale;
        try
        {
            _playerControls.Lyrics.Scroll.Height = testHeight;
            await WaitForLikedLayoutAsync(() => Math.Abs(_playerControls.Lyrics.Scroll.ActualHeight - testHeight) < .1 / scale && !scroll.IsRunning);
            var offset = LayoutRounding.RoundToPixel(_playerControls.Lyrics.Scroll.VerticalOffset, scale);
            var before = await SampleTargetAsync(offset - .49 / scale);
            var after = await SampleTargetAsync(offset + .49 / scale);
            if (before == null || before != after)
                throw new InvalidOperationException($"Lyric follow retargeted while the rendered row was stationary: {before} → {after}.");
        }
        finally
        {
            _playerControls.Lyrics.Scroll.Height = height;
            scroll.Stop();
            _playerControls.Lyrics.ResumeFollowing();
        }

        async Task<double?> SampleTargetAsync(double offset)
        {
            scroll.Stop();
            _playerControls.Lyrics.Scroll.SetScrollOffsets(0, offset);
            _playerControls.Lyrics.FollowTarget = null;
            double? target = null;
            void Sample() => target ??= _playerControls.Lyrics.FollowTarget;
            Window.FrameRendered += Sample;
            try { await WaitForLoginFrameAsync(); return target; }
            finally { Window.FrameRendered -= Sample; }
        }
    }

    private async Task VerifyLyricsFollowAcrossWrappedLinesAsync(BufferFixturePlayer audio)
    {
        var initial = audio.State;
        var scroll = _navigation.SmoothScrolls[_playerControls.Lyrics.Scroll];
        // The next rows include wrapped text that is measured as it enters the virtualized list.
        // Each line must reach the anchor without another playback update to restart the scroll.
        for (var index = 5; index <= 18; index++)
        {
            audio.State = initial with { Position = index * 3, Playing = true };
            _playback.Poll();
            await WaitForCenterAsync(index);
        }
        audio.State = initial;
        _playback.Poll();
        await WaitForCenterAsync(4);

        async Task WaitForCenterAsync(int index)
        {
            var deadline = Environment.TickCount64 + 1600;
            while (Environment.TickCount64 < deadline)
            {
                var row = _playerControls.Lyrics.Rows.FirstOrDefault(pair => pair.Value.Row?.Index == index).Key;
                if (row != null && !scroll.IsRunning &&
                    Math.Abs(row.Bounds.Center.Y - _playerControls.Lyrics.Scroll.Bounds.Y - _playerControls.Lyrics.Scroll.ActualHeight * .4) < 4)
                    return;
                await Task.Delay(30, _runtime.Lifetime.Token);
            }
            throw new InvalidOperationException($"Lyric {index} stalled before centering at offset {_playerControls.Lyrics.Scroll.VerticalOffset} (target {_playerControls.Lyrics.FollowTarget}).");
        }
    }

    private async Task VerifyLyricsLoadingFadeAsync(string preview)
    {
        await Task.Delay(80, _runtime.Lifetime.Token);
        if (!_playerControls.Lyrics.Reveal.IsRunning || !_playerControls.Lyrics.Skeleton.IsVisible || _playerControls.Lyrics.Content.Strength <= 0 || _playerControls.Lyrics.Content.Strength >= 1 ||
            _playerControls.Lyrics.Skeleton.Strength <= 0 || _playerControls.Lyrics.Skeleton.Strength >= 1 || Math.Abs(_playerControls.Lyrics.Content.Strength + _playerControls.Lyrics.Skeleton.Strength - 1) > .001)
            throw new InvalidOperationException("Skeleton did not crossfade through intermediate opacity to the result.");
        CaptureExpandedPanelPreview(preview);
        await WaitForLikedLayoutAsync(() => !_playerControls.Lyrics.Reveal.IsRunning);
        if (_playerControls.Lyrics.Skeleton.IsVisible || _playerControls.Lyrics.Content.Strength != 1)
            throw new InvalidOperationException("Lyrics result did not finish fading in or retained the skeleton.");
    }

    private sealed class LyricsFixtureProvider : ILyricsProvider
    {
        private readonly int windowThread = Environment.CurrentManagedThreadId;
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public CancellationToken LastToken;
        public TaskCompletionSource<LyricsCandidate[]>? TimingReply;
        public TaskCompletionSource<LyricsCandidate?> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public LyricsCandidate Record = new()
        {
            Id = 9001, TrackName = "Тестовая песня", ArtistName = "Pookie preview", Duration = 3000,
            SyncedLyrics = string.Join('\n', Enumerable.Range(0, 1000).Select(index =>
                $"[{index * 3 / 60:00}:{index * 3 % 60:00}.00]" + (index == 3 ? "" : index == 4 ? "и такой, и такой," : index % 7 == 2 ?
                    "Длинная тестовая строка, которая переносится по ширине области" : $"Тестовая строка {index + 1}")))
        };
        private void RecordCall()
        {
            if (Environment.CurrentManagedThreadId == windowThread)
                throw new InvalidOperationException("Lyrics lookup or timing verification ran on the window thread.");
            Interlocked.Increment(ref calls);
        }

        public Task<LyricsCandidate?> GetAsync(LyricsQuery query, CancellationToken token)
        {
            var task = Reply.Task;
            LastToken = token;
            RecordCall();
            return task;
        }
        public Task<LyricsCandidate[]> SearchAsync(string title, string artist, CancellationToken token)
        {
            var task = TimingReply?.Task.WaitAsync(token) ?? Task.FromResult(new[] { Record });
            RecordCall();
            return task;
        }
    }
}
