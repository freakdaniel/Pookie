using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyTrackPlaybackVisibilityAsync()
    {
        var original = _playbackState.AudioPlayer;
        var fixture = new BufferFixturePlayer();
        _playback.PollTimer.Stop(); _playbackState.AudioPlayer = fixture;
        try
        {
            await VerifyTrackAvatarBudgetAsync();
            var track = _track.Details.State!.Track;
            await VerifyTrackPreviewDurationAsync(track, fixture);
            _track.Details.State = _track.Details.State with { Comments = new(Enumerable.Range(0, 500).Select(i => new SoundCloudComment
            {
                Id = 10000 + i, User = new() { Username = "Слушатель " + i },
                Body = string.Concat(Enumerable.Repeat("Длинный комментарий с переносами строк. ", 1 + i % 8))
            }).ToArray(), null), CommentsLoading = false };
            _track.Details.Comments.Render();
            _queue.SetQueue(track); await _playback.PlayAsync(track);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _track.Details.TrackTimelineInViewport());
            fixture.State = new(15, track.DurationSeconds, true, false, false) { BufferedEnd = track.DurationSeconds };
            _playback.Poll();
            try { await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _track.Details.TrackTimelineInViewport() && _track.Details.PositionLabel.Text == "0:15"); }
            catch (InvalidOperationException error)
            {
                throw new InvalidOperationException($"Playback hero did not settle: ready={_shellControls.ShellPageScroll.IsReady}, visible={_track.Details.TrackTimelineInViewport()}, text={_track.Details.PositionLabel.Text}, model={_rowState.LikedPlaybackPosition}, footer={_playerControls.CurrentTime.Value}, current={_playbackState.CurrentTrack?.Id}, track={track.Id}, audio={_playbackState.AudioReady}, seek={_playback.Seeking}/{_playback.SeekDragging}/{_playback.PendingSeek}, wave={_track.Details.Waveform.Bounds}, scroll={_track.Details.Scroll.Bounds}, shell={_shellControls.ShellScroll.Bounds}, offset={_shellControls.ShellScroll.VerticalOffset}.", error);
            }
            var text = _track.Details.PositionLabel.Text;
            var waveform = _track.Details.Waveform.Progress;
            _shellControls.ShellScroll.SetScrollOffsets(0, SmoothScroll.Maximum(_shellControls.ShellScroll) / 2);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && !_track.Details.TrackTimelineInViewport() && !_track.Details.TimelineVisible);
            for (var seconds = 30; seconds <= 75; seconds += 15)
            {
                fixture.State = fixture.State with { Position = seconds };
                _playback.Poll(); await WaitForLoginFrameAsync();
                if (_rowState.LikedPlaybackPosition != seconds || _playerControls.CurrentTime.Value != TrackText.FormatTime(seconds) ||
                    _track.Details.PositionLabel.Text != text || _track.Details.Waveform.Progress != waveform)
                    throw new InvalidOperationException("Hidden hero changed its UI or stopped updating the playback model/footer.");
            }
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            await WaitForLikedLayoutAsync(() => _track.Details.TrackTimelineInViewport() && _track.Details.PositionLabel.Text == "1:15" &&
                Math.Abs(_track.Details.Waveform.Progress - 75 / track.DurationSeconds) < .0001);

            _playerControls.Expanded.SetOpen(true);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning && !_identity.Workspace.IsVisible && !_track.Details.TimelineVisible);
            fixture.State = fixture.State with { Position = 90, Playing = false };
            _playback.Poll(); await WaitForLoginFrameAsync();
            if (_track.Details.PositionLabel.Text != "1:15") throw new InvalidOperationException("The hidden page updated behind the expanded player.");
            _playerControls.Expanded.SetOpen(false);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning && _identity.Workspace.IsVisible && _track.Details.PositionLabel.Text == "1:30");

            _shellControls.ShellScroll.SetScrollOffsets(0, SmoothScroll.Maximum(_shellControls.ShellScroll) / 2);
            await WaitForLikedLayoutAsync(() => !_track.Details.TrackTimelineInViewport());
            var other = track with { Id = 990001, Title = "Другой играющий трек" };
            _queue.SetQueue(other); await _playback.PlayAsync(other);
            fixture.State = fixture.State with { Position = 30, Playing = true };
            _playback.Poll(); _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            await WaitForLikedLayoutAsync(() => _track.Details.TrackTimelineInViewport() && _track.Details.PositionLabel.Text == "0:00" && _track.Details.Waveform.Progress == 0);
            if (_track.Details.Comments.CommentCount != 500) throw new InvalidOperationException("Playback visibility discarded comments.");
            // Move off the controls so hover tooltips cannot animate during the idle sample.
            MoveActionPointer(new Aprillz.MewUI.Point(2, 2));
            Window.FocusManager.ClearFocus();
            var readyArtwork = await _artwork.Loader.GetLibraryArtworkAsync(other);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && !_playerControls.Timeline.Animating && !_playerControls.Backdrop.Running &&
                !_track.Details.Waveform.IsAnimating && !_shellControls.TooltipLayer.Running && !_shellControls.TooltipLayer.Preparing && !_collectionView.LibraryHoverSuspended &&
                ReferenceEquals(_playerControls.Artwork.Source, readyArtwork));
            var idleFrames = 0;
            void IdleFrame() => idleFrames++;
            Window.FrameRendered += IdleFrame;
            try
            {
                // A timer bounds the measurement window after readiness was observed.
                var interval = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var sampleTimer = new System.Threading.Timer(_ => interval.TrySetResult(), null,
                    TimeSpan.FromMilliseconds(400), Timeout.InfiniteTimeSpan);
                await interval.Task.WaitAsync(_runtime.Lifetime.Token);
                if (idleFrames > 3) throw new InvalidOperationException($"Settled page kept requesting frames while idle: {idleFrames} in 400ms.");
            }
            finally { Window.FrameRendered -= IdleFrame; }
            Console.WriteLine("TRACK_PLAYBACK_VISIBILITY_OK: 500 comments, hidden UI stays stable while model/footer advance; scroll/expanded-player reentry, pause and track-switch catchup");
            Console.WriteLine($"TRACK_LAYOUT_IDLE_OK: settled page rendered {idleFrames} frames in 400ms with the poll timer stopped");
        }
        catch (Exception error)
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var extent = typeof(ShellPageScroll).GetField("extent", flags)!.GetValue(_shellControls.ShellPageScroll);
            var calculated = typeof(ShellPageScroll).GetMethod("ContentExtent", flags)!.Invoke(_shellControls.ShellPageScroll, []);
            throw new InvalidOperationException($"Playback visibility snapshot: ready={_shellControls.ShellPageScroll.IsReady}, dirty={_shellControls.ShellPageScroll.IsMeasureDirty}/{_shellControls.ShellPageScroll.IsArrangeDirty}, extent={extent}/{calculated}, visible={_track.Details.TrackTimelineInViewport()}, cached={_track.Details.TimelineVisible}, workspace={_identity.Workspace.IsVisible}, text={_track.Details.PositionLabel.Text}, model={_rowState.LikedPlaybackPosition}, audio={_playbackState.AudioReady}, wave={_track.Details.Waveform.Bounds}, scroll={_track.Details.Scroll.Bounds}, shell={_shellControls.ShellScroll.Bounds}, offset={_shellControls.ShellScroll.VerticalOffset}.", error);
        }
        finally { _playback.PollTimer.Stop(); _playbackState.AudioPlayer = original; }
    }

    private async Task VerifyTrackPreviewDurationAsync(SoundCloudTrack track, BufferFixturePlayer fixture)
    {
        var original = _track.Details.State!;
        var preview = track with { Duration = 30000, FullDuration = 97000, Policy = "SNIP" };
        var comment = new SoundCloudComment { Id = 990101, Timestamp = 45000, Body = "После превью" };
        _playbackState.CurrentTrack = null; _playbackState.Controller.Fail();
        _track.Details.State = original with { Track = preview, Comments = new([comment], null) };
        _track.Details.RenderTrackDetailHeader(); _track.Details.Comments.Render();
        if (_track.Details.DurationLabel.Text != "1:37" || TrackCommentsController.ValidTime(comment, preview) != 45000 ||
            _track.Details.Comments.Markers.Count != 1 || Math.Abs(_track.Details.Comments.Markers[0].Fraction - 45d / 97) > .0001)
            throw new InvalidOperationException("Preview metadata truncated the full track timeline or its comment markers.");

        // Some primary responses omit full_duration entirely. Playback must
        // supply it, including when primary metadata arrives after playback.
        preview = preview with { FullDuration = 0 };
        _track.Details.State = _track.Details.State with { Track = preview };
        _track.Details.RenderTrackDetailHeader(); _track.Details.Comments.Render();
        var full = track with { Duration = 97000, FullDuration = 0 };
        _queue.SetQueue(full); await _playback.PlayAsync(full);
        await WaitForLikedLayoutAsync(() => _track.Details.TrackTimelineInViewport());
        fixture.State = new(34, 97, true, false, false);
        _playback.Poll();
        await WaitForLikedLayoutAsync(() => !_playerControls.Timeline.Animating && _track.Details.PositionLabel.Text == "0:34");
        if (_track.Details.DurationLabel.Text != "1:37" || _playerControls.TotalTime.Value != "1:37" || _track.Details.PositionLabel.Text != "0:34" ||
            Math.Abs(_track.Details.Waveform.Progress - 34d / 97) > .0001 || _track.Details.Comments.Markers.Count != 1 ||
            _track.Details.Comments.CurrentTimestamp(_track.Details.State.Track) != 34000)
            throw new InvalidOperationException("Resolved playback left the track card, waveform or comment timestamp at the preview duration.");
        _track.Details.State = _track.Details.State with { Track = preview };
        _track.Details.RenderTrackDetailHeader(); _track.Details.Comments.Render();
        if (_track.Details.DurationLabel.Text != "1:37" || _track.Details.Comments.Markers.Count != 1)
            throw new InvalidOperationException("Late preview metadata overwrote the resolved full duration.");
        _track.Details.State = _track.Details.State with { Track = preview with { Id = 990102 } };
        _track.Details.RenderTrackDetailHeader();
        if (_track.Details.DurationLabel.Text != "0:30")
            throw new InvalidOperationException("Playback duration leaked into another track's card.");
        _track.Details.State = original;
        _track.Details.RenderTrackDetailHeader(); _track.Details.Comments.Render();
        Console.WriteLine("TRACK_PREVIEW_DURATION_OK: full_duration, resolved playback, late preview metadata, waveform and comment timestamps");
    }

    private async Task VerifyTrackAvatarBudgetAsync()
    {
        const string url = "https://i1.sndcdn.com/track-avatar-budget-large.jpg";
        await _runtime.ImageDiskCache.WriteAsync(url, ArtworkFixtureBitmap(100), _runtime.Lifetime.Token);
        await _runtime.ImageDiskCache.WriteAsync(ArtworkLoader.ToLargeArtworkUrl(url)!.AbsoluteUri, ArtworkFixtureBitmap(500), _runtime.Lifetime.Token);
        var cover = await _artwork.Loader.SharedArtworkAsync(url);
        var avatar = await _artwork.Loader.TrackAvatarAsync(url);
        var side = Math.Clamp((int)Math.Ceiling(44 * Window.DpiScale / 32) * 32, 64, 256);
        var expected = side;
        if (cover is not { PixelWidth: 500, PixelHeight: 500 } || avatar == null ||
            avatar.PixelWidth != expected || avatar.PixelHeight != expected || ReferenceEquals(cover, avatar) ||
            !ReferenceEquals(avatar, await _artwork.Loader.TrackAvatarAsync(url)))
            throw new InvalidOperationException("Comment avatars shared oversized cover pixels, exceeded their DPI budget or lost request deduplication.");
        var highDpi = await _artwork.Loader.FetchTrackAvatarAsync(url, 160);
        if (highDpi is not { PixelWidth: 160, PixelHeight: 160 })
            throw new InvalidOperationException("High-DPI avatars retained an undersized API thumbnail instead of decoding the required size.");
        Console.WriteLine($"TRACK_AVATAR_BUDGET_OK: cover=500x500, avatar={expected}x{expected}, retained RGBA bytes per avatar {ArtworkLoader.ArtworkBytes(cover)}->{ArtworkLoader.ArtworkBytes(avatar)}; separate caches and shared repeated avatar");
    }
}
