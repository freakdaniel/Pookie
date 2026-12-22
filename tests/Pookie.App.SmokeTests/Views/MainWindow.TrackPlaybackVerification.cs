using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyTrackPlaybackVisibilityAsync()
    {
        var original = player;
        var fixture = new BufferFixturePlayer();
        timer.Stop(); player = fixture;
        try
        {
            await VerifyTrackAvatarBudgetAsync();
            var track = trackDetails.State!.Track;
            await VerifyTrackPreviewDurationAsync(track, fixture);
            trackDetails.State = trackDetails.State with { Comments = new(Enumerable.Range(0, 500).Select(i => new SoundCloudComment
            {
                Id = 10000 + i, User = new() { Username = "Слушатель " + i },
                Body = string.Concat(Enumerable.Repeat("Длинный комментарий с переносами строк. ", 1 + i % 8))
            }).ToArray(), null), CommentsLoading = false };
            trackDetails.Comments.Render();
            SetQueue(track); await PlayAsync(track);
            await WaitForLikedLayoutAsync(() => shellPageScroll.IsReady && trackDetails.TrackTimelineInViewport());
            fixture.State = new(15, track.DurationSeconds, true, false, false) { BufferedEnd = track.DurationSeconds };
            Poll();
            try { await WaitForLikedLayoutAsync(() => shellPageScroll.IsReady && trackDetails.TrackTimelineInViewport() && trackDetails.PositionLabel.Text == "0:15"); }
            catch (InvalidOperationException error)
            {
                throw new InvalidOperationException($"Playback hero did not settle: ready={shellPageScroll.IsReady}, visible={trackDetails.TrackTimelineInViewport()}, text={trackDetails.PositionLabel.Text}, model={likedPlaybackPosition}, footer={currentTime.Value}, current={current?.Id}, track={track.Id}, audio={audioReady}, seek={seeking}/{seekDragging}/{pendingSeek}, wave={trackDetails.Waveform.Bounds}, scroll={trackDetails.Scroll.Bounds}, shell={shellScroll.Bounds}, offset={shellScroll.VerticalOffset}.", error);
            }
            var text = trackDetails.PositionLabel.Text;
            var waveform = trackDetails.Waveform.Progress;
            shellScroll.SetScrollOffsets(0, SmoothScroll.Maximum(shellScroll) / 2);
            await WaitForLikedLayoutAsync(() => shellPageScroll.IsReady && !trackDetails.TrackTimelineInViewport() && !trackDetails.TimelineVisible);
            for (var seconds = 30; seconds <= 75; seconds += 15)
            {
                fixture.State = fixture.State with { Position = seconds };
                Poll(); await WaitForLoginFrameAsync();
                if (likedPlaybackPosition != seconds || currentTime.Value != TrackText.FormatTime(seconds) ||
                    trackDetails.PositionLabel.Text != text || trackDetails.Waveform.Progress != waveform)
                    throw new InvalidOperationException("Hidden hero changed its UI or stopped updating the playback model/footer.");
            }
            shellScroll.SetScrollOffsets(0, 0);
            await WaitForLikedLayoutAsync(() => trackDetails.TrackTimelineInViewport() && trackDetails.PositionLabel.Text == "1:15" &&
                Math.Abs(trackDetails.Waveform.Progress - 75 / track.DurationSeconds) < .0001);

            fullPlayer.SetOpen(true);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Animation.IsRunning && !workspace.IsVisible && !trackDetails.TimelineVisible);
            fixture.State = fixture.State with { Position = 90, Playing = false };
            Poll(); await WaitForLoginFrameAsync();
            if (trackDetails.PositionLabel.Text != "1:15") throw new InvalidOperationException("The hidden page updated behind the expanded player.");
            fullPlayer.SetOpen(false);
            await WaitForLikedLayoutAsync(() => !fullPlayer.Animation.IsRunning && workspace.IsVisible && trackDetails.PositionLabel.Text == "1:30");

            shellScroll.SetScrollOffsets(0, SmoothScroll.Maximum(shellScroll) / 2);
            await WaitForLikedLayoutAsync(() => !trackDetails.TrackTimelineInViewport());
            var other = track with { Id = 990001, Title = "Другой играющий трек" };
            SetQueue(other); await PlayAsync(other);
            fixture.State = fixture.State with { Position = 30, Playing = true };
            Poll(); shellScroll.SetScrollOffsets(0, 0);
            await WaitForLikedLayoutAsync(() => trackDetails.TrackTimelineInViewport() && trackDetails.PositionLabel.Text == "0:00" && trackDetails.Waveform.Progress == 0);
            if (trackDetails.Comments.CommentCount != 500) throw new InvalidOperationException("Playback visibility discarded comments.");
            // Move off the controls so hover tooltips cannot animate during the idle sample.
            MoveActionPointer(new Aprillz.MewUI.Point(2, 2));
            Window.FocusManager.ClearFocus();
            var readyArtwork = await artworkLoader.GetLibraryArtworkAsync(other);
            await WaitForLikedLayoutAsync(() => shellPageScroll.IsReady && !timeline.Animating && !playerBackdrop.Running &&
                !trackDetails.Waveform.IsAnimating && !tooltipLayer.Running && !tooltipLayer.Preparing && !libraryHoverSuspended &&
                ReferenceEquals(artwork.Source, readyArtwork));
            var idleFrames = 0;
            void IdleFrame() => idleFrames++;
            Window.FrameRendered += IdleFrame;
            try
            {
                // A timer bounds the measurement window after readiness was observed.
                var interval = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var sampleTimer = new System.Threading.Timer(_ => interval.TrySetResult(), null,
                    TimeSpan.FromMilliseconds(400), Timeout.InfiniteTimeSpan);
                await interval.Task.WaitAsync(lifetime.Token);
                if (idleFrames > 3) throw new InvalidOperationException($"Settled page kept requesting frames while idle: {idleFrames} in 400ms.");
            }
            finally { Window.FrameRendered -= IdleFrame; }
            Console.WriteLine("TRACK_PLAYBACK_VISIBILITY_OK: 500 comments, hidden UI stays stable while model/footer advance; scroll/expanded-player reentry, pause and track-switch catchup");
            Console.WriteLine($"TRACK_LAYOUT_IDLE_OK: settled page rendered {idleFrames} frames in 400ms with the poll timer stopped");
        }
        catch (Exception error)
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var extent = typeof(ShellPageScroll).GetField("extent", flags)!.GetValue(shellPageScroll);
            var calculated = typeof(ShellPageScroll).GetMethod("ContentExtent", flags)!.Invoke(shellPageScroll, []);
            throw new InvalidOperationException($"Playback visibility snapshot: ready={shellPageScroll.IsReady}, dirty={shellPageScroll.IsMeasureDirty}/{shellPageScroll.IsArrangeDirty}, extent={extent}/{calculated}, visible={trackDetails.TrackTimelineInViewport()}, cached={trackDetails.TimelineVisible}, workspace={workspace.IsVisible}, text={trackDetails.PositionLabel.Text}, model={likedPlaybackPosition}, audio={audioReady}, wave={trackDetails.Waveform.Bounds}, scroll={trackDetails.Scroll.Bounds}, shell={shellScroll.Bounds}, offset={shellScroll.VerticalOffset}.", error);
        }
        finally { timer.Stop(); player = original; }
    }

    private async Task VerifyTrackPreviewDurationAsync(SoundCloudTrack track, BufferFixturePlayer fixture)
    {
        var original = trackDetails.State!;
        var preview = track with { Duration = 30000, FullDuration = 97000, Policy = "SNIP" };
        var comment = new SoundCloudComment { Id = 990101, Timestamp = 45000, Body = "После превью" };
        current = null; playbackController.Fail();
        trackDetails.State = original with { Track = preview, Comments = new([comment], null) };
        trackDetails.RenderTrackDetailHeader(); trackDetails.Comments.Render();
        if (trackDetails.DurationLabel.Text != "1:37" || TrackCommentsController.ValidTime(comment, preview) != 45000 ||
            trackDetails.Comments.Markers.Count != 1 || Math.Abs(trackDetails.Comments.Markers[0].Fraction - 45d / 97) > .0001)
            throw new InvalidOperationException("Preview metadata truncated the full track timeline or its comment markers.");

        // Some primary responses omit full_duration entirely. Playback must
        // supply it, including when primary metadata arrives after playback.
        preview = preview with { FullDuration = 0 };
        trackDetails.State = trackDetails.State with { Track = preview };
        trackDetails.RenderTrackDetailHeader(); trackDetails.Comments.Render();
        var full = track with { Duration = 97000, FullDuration = 0 };
        SetQueue(full); await PlayAsync(full);
        await WaitForLikedLayoutAsync(() => trackDetails.TrackTimelineInViewport());
        fixture.State = new(34, 97, true, false, false);
        Poll();
        await WaitForLikedLayoutAsync(() => !timeline.Animating && trackDetails.PositionLabel.Text == "0:34");
        if (trackDetails.DurationLabel.Text != "1:37" || totalTime.Value != "1:37" || trackDetails.PositionLabel.Text != "0:34" ||
            Math.Abs(trackDetails.Waveform.Progress - 34d / 97) > .0001 || trackDetails.Comments.Markers.Count != 1 ||
            trackDetails.Comments.CurrentTimestamp(trackDetails.State.Track) != 34000)
            throw new InvalidOperationException("Resolved playback left the track card, waveform or comment timestamp at the preview duration.");
        trackDetails.State = trackDetails.State with { Track = preview };
        trackDetails.RenderTrackDetailHeader(); trackDetails.Comments.Render();
        if (trackDetails.DurationLabel.Text != "1:37" || trackDetails.Comments.Markers.Count != 1)
            throw new InvalidOperationException("Late preview metadata overwrote the resolved full duration.");
        trackDetails.State = trackDetails.State with { Track = preview with { Id = 990102 } };
        trackDetails.RenderTrackDetailHeader();
        if (trackDetails.DurationLabel.Text != "0:30")
            throw new InvalidOperationException("Playback duration leaked into another track's card.");
        trackDetails.State = original;
        trackDetails.RenderTrackDetailHeader(); trackDetails.Comments.Render();
        Console.WriteLine("TRACK_PREVIEW_DURATION_OK: full_duration, resolved playback, late preview metadata, waveform and comment timestamps");
    }

    private async Task VerifyTrackAvatarBudgetAsync()
    {
        const string url = "https://i1.sndcdn.com/track-avatar-budget-large.jpg";
        await imageDiskCache.WriteAsync(url, ArtworkFixtureBitmap(100), lifetime.Token);
        await imageDiskCache.WriteAsync(ArtworkLoader.ToLargeArtworkUrl(url)!.AbsoluteUri, ArtworkFixtureBitmap(500), lifetime.Token);
        var cover = await artworkLoader.SharedArtworkAsync(url);
        var avatar = await artworkLoader.TrackAvatarAsync(url);
        var side = Math.Clamp((int)Math.Ceiling(44 * Window.DpiScale / 32) * 32, 64, 256);
        var expected = side;
        if (cover is not { PixelWidth: 500, PixelHeight: 500 } || avatar == null ||
            avatar.PixelWidth != expected || avatar.PixelHeight != expected || ReferenceEquals(cover, avatar) ||
            !ReferenceEquals(avatar, await artworkLoader.TrackAvatarAsync(url)))
            throw new InvalidOperationException("Comment avatars shared oversized cover pixels, exceeded their DPI budget or lost request deduplication.");
        var highDpi = await artworkLoader.FetchTrackAvatarAsync(url, 160);
        if (highDpi is not { PixelWidth: 160, PixelHeight: 160 })
            throw new InvalidOperationException("High-DPI avatars retained an undersized API thumbnail instead of decoding the required size.");
        Console.WriteLine($"TRACK_AVATAR_BUDGET_OK: cover=500x500, avatar={expected}x{expected}, retained RGBA bytes per avatar {ArtworkLoader.ArtworkBytes(cover)}->{ArtworkLoader.ArtworkBytes(avatar)}; separate caches and shared repeated avatar");
    }
}
