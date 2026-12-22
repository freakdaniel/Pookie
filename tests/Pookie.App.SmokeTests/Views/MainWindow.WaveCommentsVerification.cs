using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyPlayerLinksAndWaveCommentsAsync(SoundCloudTrack track)
    {
        timer.Stop();
        var savedTrack = current; var savedTitle = title.Value; var savedArtist = artist.Value;
        var savedVisible = playerVisible.Value; var savedState = trackDetails.State!; var transport = api.BrowserTransport;
        var savedOffset = shellScroll.VerticalOffset;
        try
        {
            if (OperatingSystem.IsWindows() && !ProbeSetWindowPos(Window.Handle, -1, 0, 0, 0, 0, 0x53))
                throw new InvalidOperationException("Could not expose the native waveform fixture.");
            Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            shellScroll.SetScrollOffsets(0, 0);
            current = track; title.Value = track.Title; artist.Value = track.Author; playerVisible.Value = true;
            await WaitForLikedLayoutAsync(() => playerTrackInfo.ActualHeight > 0 && playerArtworkButton.ActualHeight == 48 && playerChrome.Height == PlayerBarHeight);
            if (Math.Abs(playerTrackInfo.Bounds.Y + playerTrackInfo.ActualHeight / 2 - playerArtworkButton.Bounds.Y - 24) > .5 ||
                playerTrackTitle.Cursor != CursorType.Hand || playerTrackArtist.Cursor != CursorType.Hand)
                throw new InvalidOperationException("Player metadata is not centred on the cover or lost link cursors.");
            var generation = navigationGeneration; var state = trackDetails.State;
            RouteWaveformClick(SettingsCenter(playerTrackTitle)); await WaitForLoginFrameAsync();
            if (generation != navigationGeneration || !ReferenceEquals(state, trackDetails.State))
                throw new InvalidOperationException("Clicking the current track reloaded its page/comments.");
            foreach (var label in new[] { playerTrackTitle, playerTrackArtist })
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
            trackDetails.State = savedState with { Comments = new([], null), CommentsLoading = true };
            trackDetails.Comments.Render();
            await WaitForLikedLayoutAsync(() => trackDetails.Comments.Loading.Skeleton.Running && trackDetails.Comments.Loading.Skeleton.ActualHeight > 200);
            if (trackDetails.Comments.Status.IsVisible || trackDetails.Comments.Rows.Opacity != 0)
                throw new InvalidOperationException("Loading comments retained a status label or unmasked rows.");
            CaptureUiPreview("track-comments-loading");
            await WaitForLikedLayoutAsync(() => trackDetails.Waveform.HasSamples && trackDetails.Waveform.RevealProgress == 1);
            var avatarFrames = new List<double>();
            var lostWave = false;
            void Avatars()
            {
                avatarFrames.Add(trackDetails.Comments.MarkerLayer.Reveal);
                lostWave |= !trackDetails.Waveform.HasSamples || trackDetails.Waveform.RevealProgress < 1;
            }
            Window.FrameRendered += Avatars;
            trackDetails.State = savedState; trackDetails.Comments.Render();
            await WaitForLikedLayoutAsync(() => trackDetails.Comments.MarkerLayer.Reveal > .999 && !trackDetails.Comments.Loading.Skeleton.IsVisible);
            Window.FrameRendered -= Avatars;
            if (lostWave || trackDetails.Comments.MarkerLayer.Bounds.Height > 25)
                throw new InvalidOperationException("Comment entrance reset the waveform or composited over the full wave.");
            if (!avatarFrames.Any(v => v is > .01 and < .99)) throw new InvalidOperationException("Comment markers appeared without an entrance fade.");
            var first = trackDetails.Comments.Markers.Single();
            var longer = first.Comment with { Id = 88001, Timestamp = 30000, Body = "Длинный комментарий, который занимает несколько строк и меняет размер карточки 🎧" };
            var nearby = first.Comment with { Id = 88002, Timestamp = 18000, Body = "Следующий комментарий рядом по времени" };
            trackDetails.State = savedState with { Comments = new([first.Comment, longer, nearby], null) }; trackDetails.Comments.Render();
            await WaitForLoginFrameAsync();
            if (!ReferenceEquals(first.Button, trackDetails.Comments.Markers[0].Button))
                throw new InvalidOperationException("Appending comments rebuilt existing waveform avatars.");
            var second = trackDetails.Comments.Markers.Single(m => m.Comment.Id == longer.Id);
            var reveals = new List<double>(); var widths = new List<double>();
            var missingGlass = 0; var capturedOpening = false; var capturedClosing = false;
            var previewCard = (GlassCard)trackDetails.Comments.WaveCommentPreview.FindVisualChild<GlassCard>()!;
            var previewText = (StackPanel)trackDetails.Comments.WaveCommentPreview.FindVisualChild<StackPanel>()!;
            var closingFrames = new List<(double Glass, double Text)>();
            void PreviewFrames()
            {
                var preview = trackDetails.Comments.WaveCommentPreview;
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
            await WaitForLikedLayoutAsync(() => trackDetails.Comments.WaveCommentPreview.CommentId == first.Comment.Id && !trackDetails.Comments.WaveCommentPreview.Animating &&
                trackDetails.Comments.WaveCommentPreview.HasGlassBackdrop && trackDetails.Comments.WaveCommentPreview.FindVisualChild<GlassCard>() is GlassCard { PopupBackdropPaintVersion: > 0 });
            var previewAuthor = (TextBlock?)VisualTree.Find(trackDetails.Comments.WaveCommentPreview,
                element => element is TextBlock text && text.Text == first.Comment.User?.Username);
            if (previewAuthor?.Foreground != Color.White || trackDetails.Comments.WaveCommentPreview.IsHitTestVisible ||
                Window.HitTest(trackDetails.Comments.WaveCommentPreview.CardBounds.Center) != trackDetails.Waveform)
                throw new InvalidOperationException("Waveform comment preview lost its white author or began intercepting waveform input.");
            var shortWidth = trackDetails.Comments.WaveCommentPreview.CardBounds.Width;
            CaptureUiPreview("wave-comment-hover");
            MoveActionPointer(SettingsCenter(second.Button));
            await WaitForLikedLayoutAsync(() => trackDetails.Comments.WaveCommentPreview.CommentId == second.Comment.Id && !trackDetails.Comments.WaveCommentPreview.Animating);
            var longWidth = trackDetails.Comments.WaveCommentPreview.CardBounds.Width;
            if (longWidth <= shortWidth || !widths.Any(w => w > shortWidth + .5 && w < longWidth - .5) ||
                !reveals.Any(v => v is > .01 and < .99) || !trackDetails.Comments.WaveformLayer.Bounds.Contains(trackDetails.Comments.WaveCommentPreview.CardBounds))
                throw new InvalidOperationException("Wave comment preview snapped its appearance/size or escaped the waveform.");
            CaptureUiPreview("wave-comment-resized");
            MoveActionPointer(new(1, 1)); Window.FocusManager.ClearFocus();
            await WaitForLikedLayoutAsync(() => previewCard.Opacity is > .05 and < .95);
            var interrupted = (previewCard.Opacity, previewText.Opacity);
            MoveActionPointer(SettingsCenter(second.Button));
            if (interrupted != (previewCard.Opacity, previewText.Opacity))
                throw new InvalidOperationException("Returning to the same marker restarted the fade.");
            await WaitForLikedLayoutAsync(() => trackDetails.Comments.WaveCommentPreview.CommentId == second.Comment.Id && !trackDetails.Comments.WaveCommentPreview.Animating);
            MoveActionPointer(new(1, 1));
            await WaitForLikedLayoutAsync(() => !trackDetails.Comments.WaveCommentPreview.IsVisible);
            if (closingFrames.Count < 2 || !closingFrames.Any(frame => frame.Glass is > .01 and < .5) ||
                closingFrames.Any(frame => Math.Abs(frame.Glass - frame.Text) > .001))
                throw new InvalidOperationException("Wave comment glass did not fade with the text.");
            trackDetails.Comments.AdvancePreview(14.9, true); trackDetails.Comments.AdvancePreview(15.1, true);
            await WaitForLikedLayoutAsync(() => trackDetails.Comments.WaveCommentPreview.CommentId == first.Comment.Id && !trackDetails.Comments.WaveCommentPreview.Animating);
            if (previewCard.Opacity != 1) throw new InvalidOperationException("The next comment inherited the closing opacity.");
            shellScroll.SetScrollOffsets(0, 12);
            await WaitForLoginFrameAsync();
            shellScroll.SetScrollOffsets(0, 0);
            await WaitForLoginFrameAsync();
            trackDetails.Comments.AdvancePreview(16.1, true); trackDetails.Comments.AdvancePreview(17.1, true); trackDetails.Comments.AdvancePreview(18.3, true);
            if (trackDetails.Comments.WaveCommentPreview.CommentId != first.Comment.Id || trackDetails.Comments.AutoComment?.Comment.Id != first.Comment.Id)
                throw new InvalidOperationException("Dense automatic comments interrupted the readable card instead of being skipped.");
            MoveActionPointer(SettingsCenter(first.Button));
            trackDetails.Comments.AdvancePreview(30.05, true);
            if (trackDetails.Comments.WaveCommentPreview.CommentId != first.Comment.Id)
                throw new InvalidOperationException("A timed comment replaced the comment under the pointer.");
            MoveActionPointer(new(1, 1));
            await WaitForLikedLayoutAsync(() => trackDetails.Comments.WaveCommentPreview.CommentId == longer.Id && !trackDetails.Comments.WaveCommentPreview.Animating);
            CaptureUiPreview("wave-comment-playback");
            trackDetails.Comments.ResetPreview();
            trackDetails.Comments.AdvancePreview(75, true);
            if (trackDetails.Comments.WaveCommentPreview.CommentId != null || trackDetails.Comments.WaveCommentPreview.Animating)
                throw new InvalidOperationException("Seeking beyond comments replayed historical comments.");
            Window.FrameRendered -= PreviewFrames;
            if (missingGlass != 0)
                throw new InvalidOperationException($"Wave comment showed an unblurred background for {missingGlass} frames.");
            api.BrowserTransport = new PlayerArtistFixture(track.User!);
            RouteWaveformClick(SettingsCenter(playerTrackArtist));
            await WaitForLikedLayoutAsync(() => page.Value == Page.UserProfile && userProfileState?.User.Id == track.User!.Id && !navigationHistory[navigationIndex].Pending);
            if (trackDetails.Comments.WaveCommentPreview.IsVisible || trackDetails.Comments.WaveCommentPreview.Animating)
                throw new InvalidOperationException("Wave comment animation survived navigation to the artist.");
            api.BrowserTransport = transport;
            await pageCoordinator.MoveAsync(-1);
            Console.WriteLine("PLAYER_WAVE_COMMENTS_OK: centred metadata, animated links and artist navigation, idempotent title clicks, skeletons/avatar fades, glass from first frame through resizing and scrolling, white authors and seeking passthrough, timed cues with dense-comment skipping and hover priority");
        }
        finally
        {
            if (OperatingSystem.IsWindows()) ProbeSetWindowPos(Window.Handle, -2, 0, 0, 0, 0, 0x13);
            trackDetails.Comments.ResetPreview(); api.BrowserTransport = transport;
            current = savedTrack; title.Value = savedTitle; artist.Value = savedArtist; playerVisible.Value = savedVisible;
            trackDetails.State = savedState; trackDetails.Comments.Render();
            shellScroll.SetScrollOffsets(0, savedOffset); MoveActionPointer(new(1, 1)); timer.Start();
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
