using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyPlayerLinksAndWaveCommentsAsync(SoundCloudTrack track)
    {
        _playback.PollTimer.Stop();
        var savedTrack = _playbackState.CurrentTrack; var savedTitle = _playerControls.Title.Value; var savedArtist = _playerControls.Artist.Value;
        var savedVisible = _playerControls.PlayerVisible.Value; var savedState = _track.Details.State!; var transport = _runtime.Api.BrowserTransport;
        var savedOffset = _shellControls.ShellScroll.VerticalOffset;
        try
        {
            if (OperatingSystem.IsWindows() && !ProbeSetWindowPos(Window.Handle, -1, 0, 0, 0, 0, 0x53))
                throw new InvalidOperationException("Could not expose the native waveform fixture.");
            Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            _playbackState.CurrentTrack = track; _playerControls.Title.Value = track.Title; _playerControls.Artist.Value = track.Author; _playerControls.PlayerVisible.Value = true;
            await WaitForLikedLayoutAsync(() => _player.PlayerTrackInfo.ActualHeight > 0 && _player.PlayerArtworkButton.ActualHeight == 48 && _shellControls.PlayerChrome.Height == PlayerAppearance.BarHeight);
            if (Math.Abs(_player.PlayerTrackInfo.Bounds.Y + _player.PlayerTrackInfo.ActualHeight / 2 - _player.PlayerArtworkButton.Bounds.Y - 24) > .5 ||
                _player.PlayerTrackTitle.Cursor != CursorType.Hand || _player.PlayerTrackArtist.Cursor != CursorType.Hand)
                throw new InvalidOperationException("Player metadata is not centred on the cover or lost link cursors.");
            var generation = _navigation.NavigationGeneration; var state = _track.Details.State;
            RouteWaveformClick(SettingsCenter(_player.PlayerTrackTitle)); await WaitForLoginFrameAsync();
            if (generation != _navigation.NavigationGeneration || !ReferenceEquals(state, _track.Details.State))
                throw new InvalidOperationException("Clicking the current track reloaded its page/comments.");
            foreach (var label in new[] { _player.PlayerTrackTitle, _player.PlayerTrackArtist })
            {
                MoveActionPointer(new(1, 1)); await WaitForLoginFrameAsync();
                var resting = label.Foreground;
                var colours = new HashSet<Color>(); void Sample() => colours.Add(label.Foreground);
                Window.FrameRendered += Sample;
                MoveActionPointer(SettingsCenter(label));
                await WaitForLikedLayoutAsync(() => label.IsMouseOver && colours.Count > 3);
                MoveActionPointer(new(1, 1));
                await WaitForLikedLayoutAsync(() => !label.IsMouseOver && label.Foreground == resting);
                Window.FrameRendered -= Sample;
            }
            CaptureUiPreview("player-track-links");
            _track.Details.State = savedState with { Comments = new([], null), CommentsLoading = true };
            _track.Details.Comments.Render();
            await WaitForLikedLayoutAsync(() => _track.Details.Comments.Loading.Skeleton.Running && _track.Details.Comments.Loading.Skeleton.ActualHeight > 200);
            if (_track.Details.Comments.Status.IsVisible || _track.Details.Comments.Rows.Opacity != 0)
                throw new InvalidOperationException("Loading comments retained a status label or unmasked rows.");
            CaptureUiPreview("track-comments-loading");
            await WaitForLikedLayoutAsync(() => _track.Details.Waveform.HasSamples && _track.Details.Waveform.RevealProgress == 1);
            var comments = _track.Details.Comments;
            var avatarFrames = new List<(double Opacity, float Scale, float Offset)>();
            var lostWave = false;
            void Avatars()
            {
                if (comments.Markers.FirstOrDefault() is { } marker)
                    avatarFrames.Add((marker.Button.Opacity, marker.Motion.Transform.M11, marker.Motion.Transform.M32));
                lostWave |= !_track.Details.Waveform.HasSamples || _track.Details.Waveform.RevealProgress < 1;
            }
            _track.Details.State = savedState; comments.Render();
            var first = comments.Markers.Single();
            Window.FrameRendered += Avatars;
            try
            {
                await WaitForLikedLayoutAsync(() => first.Button.Opacity == 1 && first.Motion.Transform.IsIdentity && !comments.Loading.Skeleton.IsVisible);
            }
            finally { Window.FrameRendered -= Avatars; }
            if (lostWave || !comments.MarkerLayer.Bounds.Contains(first.Avatar.Bounds) || first.Button.Bounds != first.Avatar.Bounds)
                throw new InvalidOperationException("Comment entrance reset the waveform or clipped the avatar.");
            if (!avatarFrames.Any(f => f.Opacity is > .01 and < .99) || !avatarFrames.Any(f => f.Scale is > .5f and < 1 && f.Offset > 0))
                throw new InvalidOperationException("The loaded avatar did not rise and fade in.");
            var longer = first.Comment with { Id = 88001, Timestamp = 30000, Body = "Длинный комментарий, который занимает несколько строк и меняет размер карточки 🎧" };
            var nearby = first.Comment with { Id = 88002, Timestamp = 18000, Body = "Следующий комментарий рядом по времени" };
            var noAvatar = first.Comment with { Id = 88003, Timestamp = 50000, User = first.Comment.User! with { AvatarUrl = null } };
            _track.Details.State = savedState with { Comments = new([first.Comment, longer, nearby, noAvatar], null) }; comments.Render();
            var second = comments.Markers.Single(m => m.Comment.Id == longer.Id);
            var missing = comments.Markers.Single(m => m.Comment.Id == noAvatar.Id);
            await WaitForLikedLayoutAsync(() => second.Button.Opacity == 1 && second.Motion.Transform.IsIdentity);
            if (!ReferenceEquals(first.Button, comments.Markers[0].Button))
                throw new InvalidOperationException("Appending comments rebuilt existing waveform avatars.");
            if (missing.Button.Opacity != 0 || missing.Button.Focusable || Window.HitTest(missing.Button.Bounds.Center) != _track.Details.Waveform)
                throw new InvalidOperationException("A missing avatar showed a placeholder or intercepted waveform input.");
            var reveals = new List<double>(); var widths = new List<double>();
            var missingGlass = 0; var capturedOpening = false; var capturedClosing = false;
            var previewCard = (GlassCard)_track.Details.Comments.WaveCommentPreview.FindVisualChild<GlassCard>()!;
            var previewText = (StackPanel)_track.Details.Comments.WaveCommentPreview.FindVisualChild<StackPanel>()!;
            var closingFrames = new List<(double Glass, double Text)>();
            void PreviewFrames()
            {
                var preview = _track.Details.Comments.WaveCommentPreview;
                reveals.Add(preview.Reveal);
                widths.Add(preview.CardBounds.Width);
                if (!preview.IsVisible || preview.CardBounds.IsEmpty) return;
                if (!preview.HasGlassBackdrop || preview.Opacity < 1) missingGlass++;
                if (preview.CommentId == null && preview.Reveal is > .01 and < .99)
                {
                    closingFrames.Add((previewCard.Opacity, previewText.Opacity));
                    if (!capturedClosing && preview.Reveal < .65)
                    {
                        capturedClosing = true;
                        CaptureUiPreview("wave-comment-closing");
                    }
                }
                if (!capturedOpening && preview.Reveal is > .3 and < .85)
                {
                    capturedOpening = true;
                    CaptureUiPreview("wave-comment-opening");
                }
            }
            Window.FrameRendered += PreviewFrames;
            MoveActionPointer(SettingsCenter(first.Button));
            await WaitForLikedLayoutAsync(() => _track.Details.Comments.WaveCommentPreview.CommentId == first.Comment.Id && !_track.Details.Comments.WaveCommentPreview.Animating &&
                _track.Details.Comments.WaveCommentPreview.HasGlassBackdrop && _track.Details.Comments.WaveCommentPreview.FindVisualChild<GlassCard>() is GlassCard { PopupBackdropPaintVersion: > 0 });
            var previewAuthor = (TextBlock?)VisualTree.Find(_track.Details.Comments.WaveCommentPreview,
                element => element is TextBlock text && text.Text == first.Comment.User?.Username);
            if (previewAuthor?.Foreground != Color.White || _track.Details.Comments.WaveCommentPreview.IsHitTestVisible ||
                Window.HitTest(_track.Details.Comments.WaveCommentPreview.CardBounds.Center) != _track.Details.Waveform)
                throw new InvalidOperationException("Waveform comment preview lost its white author or began intercepting waveform input.");
            var shortWidth = _track.Details.Comments.WaveCommentPreview.CardBounds.Width;
            CaptureUiPreview("wave-comment-hover");
            MoveActionPointer(SettingsCenter(second.Button));
            await WaitForLikedLayoutAsync(() => _track.Details.Comments.WaveCommentPreview.CommentId == second.Comment.Id && !_track.Details.Comments.WaveCommentPreview.Animating);
            var longWidth = _track.Details.Comments.WaveCommentPreview.CardBounds.Width;
            if (longWidth <= shortWidth || !widths.Any(w => w > shortWidth + .5 && w < longWidth - .5) ||
                !reveals.Any(v => v is > .01 and < .99) || !_track.Details.Comments.WaveformLayer.Bounds.Contains(_track.Details.Comments.WaveCommentPreview.CardBounds))
                throw new InvalidOperationException("Wave comment preview snapped its appearance/size or escaped the waveform.");
            CaptureUiPreview("wave-comment-resized");
            MoveActionPointer(new(1, 1)); Window.FocusManager.ClearFocus();
            await WaitForLikedLayoutAsync(() => previewCard.Opacity is > .05 and < .95);
            var interrupted = (previewCard.Opacity, previewText.Opacity);
            MoveActionPointer(SettingsCenter(second.Button));
            if (interrupted != (previewCard.Opacity, previewText.Opacity))
                throw new InvalidOperationException("Returning to the same marker restarted the fade.");
            await WaitForLikedLayoutAsync(() => _track.Details.Comments.WaveCommentPreview.CommentId == second.Comment.Id && !_track.Details.Comments.WaveCommentPreview.Animating);
            MoveActionPointer(new(1, 1));
            await WaitForLikedLayoutAsync(() => !_track.Details.Comments.WaveCommentPreview.IsVisible);
            if (closingFrames.Count < 2 || !closingFrames.Any(frame => frame.Glass is > .01 and < .5) ||
                closingFrames.Any(frame => Math.Abs(frame.Glass - frame.Text) > .001))
                throw new InvalidOperationException("Wave comment glass did not fade with the text.");
            _track.Details.Comments.AdvancePreview(14.9, true); _track.Details.Comments.AdvancePreview(15.1, true);
            await WaitForLikedLayoutAsync(() => _track.Details.Comments.WaveCommentPreview.CommentId == first.Comment.Id && !_track.Details.Comments.WaveCommentPreview.Animating);
            if (previewCard.Opacity != 1) throw new InvalidOperationException("The next comment inherited the closing opacity.");
            _shellControls.ShellScroll.SetScrollOffsets(0, 12);
            await WaitForLoginFrameAsync();
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            await WaitForLoginFrameAsync();
            _track.Details.Comments.AdvancePreview(16.1, true); _track.Details.Comments.AdvancePreview(17.1, true); _track.Details.Comments.AdvancePreview(18.3, true);
            if (_track.Details.Comments.WaveCommentPreview.CommentId != first.Comment.Id || _track.Details.Comments.AutoComment?.Comment.Id != first.Comment.Id)
                throw new InvalidOperationException("Dense automatic comments interrupted the readable card instead of being skipped.");
            MoveActionPointer(SettingsCenter(first.Button));
            _track.Details.Comments.AdvancePreview(30.05, true);
            if (_track.Details.Comments.WaveCommentPreview.CommentId != first.Comment.Id)
                throw new InvalidOperationException("A timed comment replaced the comment under the pointer.");
            MoveActionPointer(new(1, 1));
            await WaitForLikedLayoutAsync(() => _track.Details.Comments.WaveCommentPreview.CommentId == longer.Id && !_track.Details.Comments.WaveCommentPreview.Animating);
            CaptureUiPreview("wave-comment-playback");
            _track.Details.Comments.ResetPreview();
            _track.Details.Comments.AdvancePreview(75, true);
            if (_track.Details.Comments.WaveCommentPreview.CommentId != null || _track.Details.Comments.WaveCommentPreview.Animating)
                throw new InvalidOperationException("Seeking beyond comments replayed historical comments.");
            Window.FrameRendered -= PreviewFrames;
            if (missingGlass != 0)
                throw new InvalidOperationException($"Wave comment showed an unblurred background for {missingGlass} frames.");
            _runtime.Api.BrowserTransport = new PlayerArtistFixture(track.User!);
            RouteWaveformClick(SettingsCenter(_player.PlayerTrackArtist));
            await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.UserProfile && _profiles.ProfileState?.User.Id == track.User!.Id && !_navigation.NavigationHistory[_pages.NavigationIndex].Pending);
            if (_track.Details.Comments.WaveCommentPreview.IsVisible || _track.Details.Comments.WaveCommentPreview.Animating)
                throw new InvalidOperationException("Wave comment animation survived navigation to the artist.");
            _runtime.Api.BrowserTransport = transport;
            await _navigation.PageCoordinator.MoveAsync(-1);
            Console.WriteLine("PLAYER_WAVE_COMMENTS_OK: centred metadata, animated links and artist navigation, idempotent title clicks, skeletons and loaded avatar entrances, glass from first frame through resizing and scrolling, white authors and seeking passthrough, timed cues with dense-comment skipping and hover priority");
        }
        finally
        {
            if (OperatingSystem.IsWindows()) ProbeSetWindowPos(Window.Handle, -2, 0, 0, 0, 0, 0x13);
            _track.Details.Comments.ResetPreview(); _runtime.Api.BrowserTransport = transport;
            _playbackState.CurrentTrack = savedTrack; _playerControls.Title.Value = savedTitle; _playerControls.Artist.Value = savedArtist; _playerControls.PlayerVisible.Value = savedVisible;
            _track.Details.State = savedState; _track.Details.Comments.Render();
            _shellControls.ShellScroll.SetScrollOffsets(0, savedOffset); MoveActionPointer(new(1, 1)); _playback.PollTimer.Start();
        }
    }

    private sealed class PlayerArtistFixture(SoundCloudUser user) : ISoundCloudBrowserTransport
    {
        public Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default) => Task.FromResult(
            uri.AbsolutePath == "/users/" + user.Id ? JsonSerializer.SerializeToDocument(user, SoundCloudJson.Default.SoundCloudUser) :
            JsonDocument.Parse(uri.AbsolutePath.EndsWith("web-profiles") || uri.AbsolutePath.EndsWith("/ids") ? "[]" : "{\"collection\":[],\"next_href\":null}"));
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
