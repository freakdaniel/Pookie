using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Lyrics;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyLyricsUiAsync()
    {
        var original = player; var originalService = lyricsService;
        var audio = new BufferFixturePlayer(); var provider = new LyricsFixtureProvider();
        using var service = new LyricsService(provider, Path.Combine(dataPaths.Cache, "FixtureLyrics"));
        timer.Stop(); player = audio; lyricsService = service;
        try
        {
            var track = new SoundCloudTrack { Id = 901, Title = "Тестовая песня", Duration = 3000000, User = new() { Username = "Pookie preview" } };
            var published = IdentifyLyrics(track with { PublisherMetadata = new() { Artist = "Исполнитель", AlbumTitle = "Альбом" } });
            if (published.Artist != "Исполнитель" || published.Album != "Альбом" ||
                IdentifyLyrics(track with { PublisherMetadata = new() { Artist = " " } }).Artist != track.Author ||
                IdentifyLyrics(track with { FullDuration = track.Duration + 3000 }).TimingAvailable)
                throw new InvalidOperationException("Lyrics identity lost publisher metadata or treated a preview as a full recording.");
            ReplaceTracks(new([track], null)); SetQueue(track); await PlayAsync(track);
            if (provider.Calls != 0) throw new InvalidOperationException("Closed lyrics panel fetched the network.");
            var pixels = new byte[256 * 256 * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            { pixels[i] = 35; pixels[i + 1] = 125; pixels[i + 2] = 38; pixels[i + 3] = 255; }
            SetPlayerArtwork(ImageSource.FromBgraPixels(256, 256, pixels), playGeneration);
            SetExpandedPlayer(true); ToggleExpandedPanel(PlayerPanel.Lyrics);
            VerifyDirectLyricsReveal();
            await WaitForLikedLayoutAsync(() => !panelAnimation.IsRunning && lyricsSkeleton.IsVisible);
            CaptureExpandedPanelPreview("lyrics-loading"); provider.Reply.SetResult(provider.Record);
            await WaitForLikedLayoutAsync(() => lyricsResult.Status == LyricsStatus.Synced && lyricsList.ActualHeight > 100 && lyricsRequest == null);
            await VerifyLyricsLoadingFadeAsync("lyrics-transition");
            audio.State = new(12, 3000, false, false, false); Poll(); await Task.Delay(900, lifetime.Token);
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            for (var i = 0; i < 2000; i++) TickLyrics(12, false);
            Console.WriteLine($"LYRICS_STEADY_TICKS: repeats=2000; elapsed_ms={System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F2}; bytes={GC.GetAllocatedBytesForCurrentThread() - allocated}");
            var active = lyricsRows.Single(pair => pair.Value.Row?.Index == 4);
            if (lyricsActiveLine != 4 || Math.Abs(active.Key.Bounds.Y + active.Key.ActualHeight / 2 - lyricsScroll.Bounds.Y - lyricsScroll.ActualHeight * .4) > 4 || active.Value.Text.Foreground.A / 255d < .99)
                throw new InvalidOperationException("Active lyric was not centered/highlighted.");
            if (lyricsRows.Count > 64) throw new InvalidOperationException("Lyrics materialized all 1000 rows instead of virtualizing them.");
            CaptureExpandedPanelPreview("lyrics-synced");
            if (OperatingSystem.IsLinux()) VerifyScaledLyricInk(active.Value.Zoom);
            await VerifyLyricEmphasisAsync();
            await VerifyLyricsFollowPixelAlignmentAsync();
            var restingGap = lyricsRows.Values.Single(view => view.Row?.Index == 3);
            if (LyricsWaveDots.Diameter <= 10 || restingGap.Dots.WaveAmount != 0 ||
                Enumerable.Range(0, 3).Any(index => restingGap.Dots.VerticalOffset(index) != 0) ||
                Math.Abs(restingGap.Dots.Foreground.A / 255d - restingGap.Text.Foreground.A / 255d) > .01)
                throw new InvalidOperationException("Inactive dots were not thicker, aligned and shaded like lyric lines.");
            await Task.Delay(300, lifetime.Token); Poll();
            if (lyricsActiveLine != 4) throw new InvalidOperationException("Paused lyrics advanced with wall time.");
            var lineFrames = new List<double>();
            long previousFrame = 0;
            void SampleLineScroll()
            {
                if (!smoothScrolls[lyricsScroll].IsRunning) { previousFrame = 0; return; }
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
            var next = lyricsRows.First(pair => pair.Value.Row?.Index == 5);
            // A previous native test can leave the OS cursor over this row.
            // Start from its actual resting color before sampling the hover.
            await WaitForLikedLayoutAsync(() => !next.Value.Hovered && next.Value.Text.Foreground.A == (byte)Math.Round(.48 * 255));
            var beforeHover = next.Value.Text.Foreground.A / 255d;
            RouteExpandedPointer(new Point(next.Key.Bounds.X + next.Key.ActualWidth / 2, next.Key.Bounds.Y + next.Key.ActualHeight / 2));
            await Task.Delay(80, lifetime.Token);
            if (next.Value.Text.Foreground.A / 255d <= beforeHover || next.Value.Text.Foreground.A / 255d >= 1)
                throw new InvalidOperationException($"Lyric hover had no intermediate animation: before={beforeHover}, after={next.Value.Text.Foreground.A / 255d}, hovered={next.Value.Hovered}, active={Window.IsActive}, bounds={next.Key.Bounds}.");
            await Task.Delay(220, lifetime.Token);
            if (next.Value.Text.Foreground.A / 255d < .99 || next.Key.Background != Color.Transparent || !next.Value.Zoom.Transform.IsIdentity)
                throw new InvalidOperationException("Lyric hover did not highlight the text transparently.");
            RouteWaveformClick(new Point(next.Key.Bounds.X + next.Key.ActualWidth / 2, next.Key.Bounds.Y + next.Key.ActualHeight / 2));
            await WaitForLikedLayoutAsync(() => audio.SeekCount > 0);
            if (Math.Abs(audio.State.Position - 15) > .001) throw new InvalidOperationException("Clicking a lyric did not seek to its timestamp.");
            RouteExpandedPointer(new Point(1, 1));
            await VerifyLyricsProgressSeekingAsync(audio);

            // The real seven-second timer is reset by another wheel event.
            var wheelPoint = new Point(lyricsScroll.Bounds.X + 40, lyricsScroll.Bounds.Y + 80);
            RouteSearchTestWheel(wheelPoint); await Task.Delay(650, lifetime.Token);
            var offset = lyricsScroll.VerticalOffset;
            audio.State = audio.State with { Position = 90 }; Poll(); await Task.Delay(1800, lifetime.Token);
            if (lyricsFollow || Math.Abs(offset - lyricsScroll.VerticalOffset) > 1)
                throw new InvalidOperationException("Lyric changes took over a manually scrolled viewport.");
            RouteSearchTestWheel(wheelPoint); await Task.Delay(5500, lifetime.Token);
            if (lyricsFollow) throw new InvalidOperationException("Auto-follow timer did not restart after scrolling.");
            await WaitForLikedLayoutAsync(() => lyricsFollow); await Task.Delay(900, lifetime.Token);
            var followed = lyricsRows.Single(pair => pair.Value.Row?.Index == 30).Key;
            if (Math.Abs(followed.Bounds.Y + followed.ActualHeight / 2 - lyricsScroll.Bounds.Y - lyricsScroll.ActualHeight * .4) > 4)
                throw new InvalidOperationException("Timed return did not smoothly center the current line.");

            // Moving within the active line's viewport uses the shorter idle delay.
            var centeredOffset = lyricsScroll.VerticalOffset;
            RouteSearchTestWheel(wheelPoint, 2);
            await Task.Delay(1800, lifetime.Token);
            if (lyricsFollow || centeredOffset - lyricsScroll.VerticalOffset < 30 ||
                !lyricsScroll.Bounds.Contains(followed.Bounds.Center))
                throw new InvalidOperationException("Nearby lyric scrolling did not preserve the active line during the short pause.");
            await WaitForLikedLayoutAsync(() => lyricsFollow, timeoutMs: 1600);
            Console.WriteLine("LYRICS_FOLLOW_DELAY_OK: short return with the active line visible and seven-second return elsewhere");

            audio.State = audio.State with { Position = 9, Playing = true }; Poll();
            await WaitForLikedLayoutAsync(() => lyricsRows.Values.Any(view => view.Row?.Index == 3 && view.Dots.IsVisible));
            await Task.Delay(80, lifetime.Token);
            var startingGap = lyricsRows.Values.Single(view => view.Row?.Index == 3);
            if (startingGap.Dots.WaveAmount <= 0 || startingGap.Dots.WaveAmount >= 1 || startingGap.Dots.Foreground.A / 255d >= 1)
                throw new InvalidOperationException("Wave dots snapped into movement or active color.");
            await Task.Delay(350, lifetime.Token);
            var gap = lyricsRows.Values.Single(view => view.Row?.Index == 3);
            if (!gap.Dots.IsVisible || gap.Text.IsVisible || !gap.Zoom.Transform.IsIdentity)
                throw new InvalidOperationException("Timed gap did not use the unscaled wave dots.");
            var phase = gap.Dots.Phase; await Task.Delay(150, lifetime.Token);
            if (phase == gap.Dots.Phase) throw new InvalidOperationException("Wave dots did not move while playing.");
            audio.State = audio.State with { Playing = false }; Poll();
            phase = gap.Dots.Phase; await Task.Delay(250, lifetime.Token);
            if (phase != gap.Dots.Phase) throw new InvalidOperationException("Wave dots kept moving on pause.");
            await Task.Delay(150, lifetime.Token);
            if (gap.Dots.WaveAmount != 0) throw new InvalidOperationException("Paused dots did not settle into a row.");
            audio.State = audio.State with { Playing = true }; Poll(); await Task.Delay(400, lifetime.Token);
            CaptureExpandedPanelPreview("lyrics-gap");
            audio.State = audio.State with { Position = 12 }; Poll(); await Task.Delay(80, lifetime.Token);
            if (gap.Dots.WaveAmount <= 0 || gap.Dots.WaveAmount >= 1 || gap.Dots.Foreground.A / 255d <= .48 || gap.Dots.Foreground.A / 255d >= 1)
                throw new InvalidOperationException("Completed gap did not smoothly settle or dim.");
            await Task.Delay(350, lifetime.Token);
            if (gap.Dots.WaveAmount != 0 || Math.Abs(gap.Dots.Foreground.A / 255d - .48) > .01)
                throw new InvalidOperationException("Completed gap did not return to an aligned inactive row.");
            CaptureExpandedPanelPreview("lyrics-gap-settled");

            PauseLyricsFollowing(); lyricsList.ScrollIntoView(lyricsItems.DataCount - 2);
            await WaitForLikedLayoutAsync(() => lyricsRows.Values.Any(view => view.Row?.Index == -3 && view.Credit is { ActualWidth: > 0 }));
            var credit = lyricsRows.Values.Single(view => view.Row?.Index == -3).Credit!;
            if (credit.FindVisualChild<TextBlock>() is not TextBlock { Text: "Текст предоставлен" } label ||
                label.Foreground != TextAppearance.Secondary ||
                credit.FindVisualChild<Image>() is not Image { Source: ImageSource { PixelWidth: 200, PixelHeight: 200 } } ||
                !credit.IsVisible || !credit.IsHitTestVisible || !credit.Focusable)
                throw new InvalidOperationException("The LRCLIB credit lost its clickable button or official logo.");
            CaptureExpandedPanelPreview("lyrics-credit");
            var lrclib = lyricsResult;
            ApplyLyrics(new(LyricsStatus.Plain, lrclib.Document! with { Source = LrcRedSearch.Name, Lines = [] }));
            lyricsList.ScrollIntoView(lyricsItems.DataCount - 2);
            await WaitForLikedLayoutAsync(() => lyricsRows.Values.Any(view => view.Row?.Index == -3 &&
                view.CreditProvider == LrcRedSearch.Name && view.Credit is { IsVisible: true, IsHitTestVisible: true, Focusable: true }));
            var fallbackCredit = lyricsRows.Values.Single(view => view.Row?.Index == -3).Credit!;
            if (!lyricsList.IsVisible || lyricsMessage.IsVisible || lyricsActiveLine != -1 ||
                fallbackCredit.FindVisualChild<Image>() != null ||
                VisualTree.Find(fallbackCredit, element => element is TextBlock { Text: LrcRedSearch.Name }) == null)
                throw new InvalidOperationException("Untimed lrc.red lyrics were not shown with their own credit.");
            CaptureExpandedPanelPreview("lyrics-credit-lrc-red");
            ApplyLyrics(lrclib);
            ResumeLyricsFollowing();
            SetExpandedPlayer(false); await WaitForLikedLayoutAsync(() => !expandedAnimation.IsRunning);
            SetExpandedPlayer(true); VerifyDirectLyricsReveal(); await WaitForLikedLayoutAsync(() => !expandedAnimation.IsRunning);
            if (provider.Calls != 1) throw new InvalidOperationException("Reopening lyrics repeated a resolved lookup.");
            ToggleExpandedPanel(PlayerPanel.Lyrics);
            await WaitForLikedLayoutAsync(() => !panelAnimation.IsRunning);
            ToggleExpandedPanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => !panelAnimation.IsRunning);
            ToggleExpandedPanel(PlayerPanel.Queue);
            // Reopen during the closing motion: retained queue content must not slide out.
            ToggleExpandedPanel(PlayerPanel.Lyrics); VerifyDirectLyricsReveal();
            await WaitForLikedLayoutAsync(() => !panelAnimation.IsRunning);
            ToggleExpandedPanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => !panelAnimation.IsRunning && expandedPanel.ContentOpacity == 1);
            ToggleExpandedPanel(PlayerPanel.Lyrics);
            if (panelAnimation.IsRunning || expandedPanel.Transition.Kind != ContentTransitionKind.Slide || expandedPanel.ContentOpacity >= 1)
                throw new InvalidOperationException("Switching two visible panels lost the content transition.");
            await WaitForLikedLayoutAsync(() => !panelAnimation.IsRunning && expandedPanel.ContentOpacity == 1);

            var plain = provider.Record with { SyncedLyrics = null, PlainLyrics = "Первая строка без времени\nВторая строка без времени" };
            ApplyLyrics(new(LyricsStatus.Plain, plain.ToDocument()));
            await Task.Delay(350, lifetime.Token); await WaitForLoginFrameAsync(); CaptureExpandedPanelPreview("lyrics-plain");
            if (lyricsRows.Values.Any(view => view.Row is { Index: >= 0 } && !view.Zoom.Transform.IsIdentity))
                throw new InvalidOperationException("Plain lyrics retained a highlighted row after recycling.");
            if (lyricsRows.Keys.Any(button => button.IsHitTestVisible)) throw new InvalidOperationException("Plain text offered timestamp seeking.");
            foreach (var status in new[] { LyricsStatus.NotFound, LyricsStatus.Instrumental, LyricsStatus.Unavailable })
            {
                ApplyLyrics(new(LyricsStatus.Loading)); await WaitForLoginFrameAsync();
                ApplyLyrics(new(status)); await VerifyLyricsLoadingFadeAsync("lyrics-empty-transition");
                if (!lyricsMessage.IsVisible || lyricsMessage.Text != "Для текущего трека\nотсутствует текст" || lyricsMessage.FontWeight != FontWeight.Bold ||
                    Math.Abs(lyricsMessage.FontSize - lyricsFontSize) > .1)
                    throw new InvalidOperationException("Missing text was not a two-line active-style caption.");
            }
            CaptureExpandedPanelPreview("lyrics-empty");
            ApplyLyrics(new(LyricsStatus.Synced, provider.Record.ToDocument()));
            Window.WindowState = WindowState.Normal;
            Window.WindowSize = WindowSize.Resizable(1000, 680, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => lyricsScroll.ActualWidth < 500 && lyricsFontSize <= 32 && !expandedLayout.IsMeasureDirty);
            await Task.Delay(650, lifetime.Token); CaptureExpandedPanelPreview("lyrics-narrow");
            Window.WindowSize = WindowSize.Resizable(1440, 900, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => lyricsScroll.ActualWidth > 500);

            var spedIdentity = new LyricsIdentity(track.Id, track.Title + " (ꜱᴘᴇᴇᴅ + reverb by DJ Speed)", track.Author, 2500);
            var adjusted = LyricsMatcher.SpedUpDocument(spedIdentity, provider.Record);
            ApplyLyrics(new(LyricsStatus.Synced, adjusted));
            audio.State = audio.State with { Position = 50 }; Poll();
            await WaitForLikedLayoutAsync(() => lyricsActiveLine == 20 && lyricsRows.Values.Any(view => view.Row?.Index == 21));
            await Task.Delay(650, lifetime.Token);
            var spedRow = lyricsRows.First(pair => pair.Value.Row?.Index == 21).Key;
            RouteWaveformClick(new Point(spedRow.Bounds.X + spedRow.ActualWidth / 2, spedRow.Bounds.Y + spedRow.ActualHeight / 2));
            await WaitForLikedLayoutAsync(() => Math.Abs(audio.State.Position - 52.5) < .001);
            CaptureExpandedPanelPreview("lyrics-spedup");
            ApplyLyrics(new(LyricsStatus.Synced, provider.Record.ToDocument()));

            var calls = provider.Calls;
            var track2 = track with { Id = 902, Title = "Новый трек" };
            provider.Record = provider.Record with { TrackName = "Новый трек" };
            provider.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await PlayAsync(track2); await WaitForLikedLayoutAsync(() => provider.Calls == calls + 1);
            var oldReply = provider.Reply;
            provider.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            provider.Record = provider.Record with { TrackName = "Следующий трек" };
            await PlayAsync(track2 with { Id = 903, Title = "Следующий трек" });
            oldReply.SetResult(provider.Record with { TrackName = "Новый трек" });
            await WaitForLikedLayoutAsync(() => provider.Calls == calls + 2); provider.Reply.SetResult(provider.Record);
            await WaitForLikedLayoutAsync(() => lyricsResult.Document?.Title == "Следующий трек");
            if (lyricsIdentity?.TrackId != 903) throw new InvalidOperationException("Late lyric reply replaced the selected track.");
            await VerifyPlainLyricsTrackSwitchAsync(audio, provider, track with { Id = 904, Title = "Трек без таймкодов" });
            Console.WriteLine("LYRICS_UI_OK: direct panel reveal without queue slides, skeleton crossfade to text/missing, larger shaded wave dots with smooth aligned start/finish, 1000 virtualized lines, original/scaled click seeking and highlighting, seven-second return, end credit, responsive layout and stale replies");
        }
        catch (Exception error) { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("LYRICS_UI_FAILED: " + error); }
        finally { player = original; lyricsService = originalService; Window.Close(); }
    }

    private async Task VerifyPlainLyricsTrackSwitchAsync(BufferFixturePlayer audio, LyricsFixtureProvider provider, SoundCloudTrack track)
    {
        var motion = smoothScrolls[lyricsScroll];
        audio.State = audio.State with { Position = 90 };
        Poll();
        await WaitForLikedLayoutAsync(() => lyricsScroll.VerticalOffset > 1500 && !motion.IsRunning);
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
            if (lyricsResult.Status == LyricsStatus.Plain && lyricsContent.Opacity > 0)
                firstPaint.TrySetResult((lyricsScroll.VerticalOffset, lyricsRows.Any(pair =>
                    pair.Value.Row?.Index == 0 && lyricsScroll.Bounds.Contains(pair.Key.Bounds.Center))));
        }
        Window.FrameRendered += Sample;
        try
        {
            await PlayAsync(track);
            var first = await firstPaint.Task.WaitAsync(TimeSpan.FromSeconds(4), lifetime.Token);
            if (first.Offset > 1 || !first.FirstLine || motion.IsRunning)
                throw new InvalidOperationException($"Plain lyrics opened at {first.Offset} with first line visible={first.FirstLine} and scrolling={motion.IsRunning}.");
        }
        finally { Window.FrameRendered -= Sample; }

        await WaitForLikedLayoutAsync(() => !lyricsReveal.IsRunning);
        lyricsScroll.SetScrollOffsets(0, SmoothScroll.Maximum(lyricsScroll));
        await WaitForLoginFrameAsync();
        var before = lyricsScroll.VerticalOffset;
        var point = new Point(lyricsScroll.Bounds.X + 40, lyricsScroll.Bounds.Y + 80);
        RouteSearchTestWheel(point, 3);
        await WaitForLikedLayoutAsync(() => !motion.IsRunning);
        var after = lyricsScroll.VerticalOffset;
        audio.State = audio.State with { Position = 160 };
        Poll();
        await WaitForLoginFrameAsync();
        if (after <= 1 || before - after < 80 || Math.Abs(after - lyricsScroll.VerticalOffset) > 1)
            throw new InvalidOperationException($"Scrolling plain lyrics up did not settle independently of playback: {before} → {after} → {lyricsScroll.VerticalOffset}.");
        Console.WriteLine("LYRICS_PLAIN_SCROLL_OK: first visible line after changing tracks and independent manual upward scrolling");
    }

    private void VerifyDirectLyricsReveal()
    {
        if (expandedPanel.Content != expandedLyricsContent || expandedPanel.ContentOpacity != 1)
            throw new InvalidOperationException("Opening hidden lyrics started a content slide.");
        ((IVisualTreeHost)expandedPanel).VisitChildren(element =>
        {
            if (element == expandedQueueContent) throw new InvalidOperationException("Hidden queue appeared as outgoing lyrics content.");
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
            BeginSeekDrag(); expandedProgress.Value = target; Poll();
            if (audio.SeekCount != seeks || lyricsActiveLine != lyricsResult.Document!.ActiveLine(target))
                throw new InvalidOperationException("Expanded slider lost the lyric preview or sought before release.");
            EndSeekDrag(); await WaitForLikedLayoutAsync(() => !seeking);
            Poll();
            if (audio.SeekCount != seeks + 1 || Math.Abs(audio.State.Position - target) > .001 ||
                lyricsActiveLine != lyricsResult.Document.ActiveLine(audio.State.Position))
                throw new InvalidOperationException("Forward/backward expanded seeking lost the audio/lyric timestamp.");
            audio.State = audio.State with { Position = target + 1 }; Poll();
            if (lyricsActiveLine != lyricsResult.Document.ActiveLine(target + 1))
                throw new InvalidOperationException("Lyrics retained a seek offset during subsequent playback.");
        }
        audio.State = audio.State with { Position = 15 }; Poll();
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
        var current = lyricsRows.Values.Single(view => view.Row?.Index == 4);
        var next = lyricsRows.Values.Single(view => view.Row?.Index == 5);
        var currentBounds = current.Text.Bounds;
        var nextBounds = next.Text.Bounds;
        var reduced = expandedLayout.ReduceMotion;
        PauseLyricsFollowing();
        try
        {
            expandedLayout.ReduceMotion = false;
            TickLyrics(15, false);
            await WaitForLikedLayoutAsync(() => next.Zoom.Transform.M11 > 1 && next.Zoom.Transform.M11 < ActiveLyricScale.M11 &&
                current.Zoom.Transform.M11 > 1 && current.Zoom.Transform.M11 < ActiveLyricScale.M11);
            await WaitForLikedLayoutAsync(() => next.Zoom.Transform == ActiveLyricScale && current.Zoom.Transform.IsIdentity);
            var painted = next.Text.TranslateRect(new Rect(Point.Zero, nextBounds.Size), Window);
            if (current.Text.Bounds != currentBounds || next.Text.Bounds != nextBounds ||
                painted.Width <= nextBounds.Width || Math.Abs(painted.Center.X - nextBounds.Center.X) > .5 ||
                Math.Abs(painted.Center.Y - nextBounds.Center.Y) > .5 || !lyricsScroll.Bounds.Contains(painted))
                throw new InvalidOperationException($"Active lyric moved or clipped while growing from {nextBounds} to {painted}.");

            expandedLayout.ReduceMotion = true;
            TickLyrics(12, false);
            if (current.Zoom.Transform != ActiveLyricScale || !next.Zoom.Transform.IsIdentity)
                throw new InvalidOperationException("Reduced motion should apply the active line's size immediately.");
        }
        finally
        {
            expandedLayout.ReduceMotion = reduced;
            ResumeLyricsFollowing();
        }
    }

    private async Task VerifyLyricsFollowPixelAlignmentAsync()
    {
        var scroll = smoothScrolls[lyricsScroll];
        var height = lyricsScroll.Height;
        var scale = Window.DpiScale;
        // At this viewport height the 40% anchor falls between device pixels.
        var testHeight = (Math.Floor(lyricsScroll.ActualHeight * scale / 5) * 5 - 1) / scale;
        try
        {
            lyricsScroll.Height = testHeight;
            await WaitForLikedLayoutAsync(() => Math.Abs(lyricsScroll.ActualHeight - testHeight) < .1 / scale && !scroll.IsRunning);
            var offset = LayoutRounding.RoundToPixel(lyricsScroll.VerticalOffset, scale);
            var before = await SampleTargetAsync(offset - .49 / scale);
            var after = await SampleTargetAsync(offset + .49 / scale);
            if (before == null || before != after)
                throw new InvalidOperationException($"Lyric follow retargeted while the rendered row was stationary: {before} → {after}.");
        }
        finally
        {
            lyricsScroll.Height = height;
            scroll.Stop();
            ResumeLyricsFollowing();
        }

        async Task<double?> SampleTargetAsync(double offset)
        {
            scroll.Stop();
            lyricsScroll.SetScrollOffsets(0, offset);
            lyricsFollowTarget = null;
            double? target = null;
            void Sample() => target ??= lyricsFollowTarget;
            Window.FrameRendered += Sample;
            try { await WaitForLoginFrameAsync(); return target; }
            finally { Window.FrameRendered -= Sample; }
        }
    }

    private async Task VerifyLyricsFollowAcrossWrappedLinesAsync(BufferFixturePlayer audio)
    {
        var initial = audio.State;
        var scroll = smoothScrolls[lyricsScroll];
        // The next rows include wrapped text that is measured as it enters the virtualized list.
        // Each line must reach the anchor without another playback update to restart the scroll.
        for (var index = 5; index <= 18; index++)
        {
            audio.State = initial with { Position = index * 3, Playing = true };
            Poll();
            await WaitForCenterAsync(index);
        }
        audio.State = initial;
        Poll();
        await WaitForCenterAsync(4);

        async Task WaitForCenterAsync(int index)
        {
            var deadline = Environment.TickCount64 + 1600;
            while (Environment.TickCount64 < deadline)
            {
                var row = lyricsRows.FirstOrDefault(pair => pair.Value.Row?.Index == index).Key;
                if (row != null && !scroll.IsRunning &&
                    Math.Abs(row.Bounds.Center.Y - lyricsScroll.Bounds.Y - lyricsScroll.ActualHeight * .4) < 4)
                    return;
                await Task.Delay(30, lifetime.Token);
            }
            throw new InvalidOperationException($"Lyric {index} stalled before centering at offset {lyricsScroll.VerticalOffset} (target {lyricsFollowTarget}).");
        }
    }

    private async Task VerifyLyricsLoadingFadeAsync(string preview)
    {
        await Task.Delay(80, lifetime.Token);
        if (!lyricsReveal.IsRunning || !lyricsSkeleton.IsVisible || lyricsContent.Opacity <= 0 || lyricsContent.Opacity >= 1 ||
            lyricsSkeleton.Opacity <= 0 || lyricsSkeleton.Opacity >= 1 || Math.Abs(lyricsContent.Opacity + lyricsSkeleton.Opacity - 1) > .001)
            throw new InvalidOperationException("Skeleton did not crossfade through intermediate opacity to the result.");
        CaptureExpandedPanelPreview(preview);
        await WaitForLikedLayoutAsync(() => !lyricsReveal.IsRunning);
        if (lyricsSkeleton.IsVisible || lyricsContent.Opacity != 1)
            throw new InvalidOperationException("Lyrics result did not finish fading in or retained the skeleton.");
    }

    private sealed class LyricsFixtureProvider : ILyricsProvider
    {
        public int Calls;
        public TaskCompletionSource<LyricsCandidate?> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public LyricsCandidate Record = new()
        {
            Id = 9001, TrackName = "Тестовая песня", ArtistName = "Pookie preview", Duration = 3000,
            SyncedLyrics = string.Join('\n', Enumerable.Range(0, 1000).Select(index =>
                $"[{index * 3 / 60:00}:{index * 3 % 60:00}.00]" + (index == 3 ? "" : index == 4 ? "и такой, и такой," : index % 7 == 2 ?
                    "Длинная тестовая строка, которая переносится по ширине области" : $"Тестовая строка {index + 1}")))
        };
        public Task<LyricsCandidate?> GetAsync(LyricsQuery query, CancellationToken token) { Calls++; return Reply.Task; }
        public Task<LyricsCandidate[]> SearchAsync(string title, string artist, CancellationToken token) { Calls++; return Task.FromResult(new[] { Record }); }
    }
}
