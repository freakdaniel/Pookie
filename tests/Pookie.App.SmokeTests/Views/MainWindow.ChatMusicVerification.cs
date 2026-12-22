using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Audio;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatMusicCardsAsync()
    {
        var trackBubble = _chat.Page.Messages.Rows.Single(row => row.Body.Text == "Послушай");
        var playlistBubble = _chat.Page.Messages.Rows.Single(row => row.Message?.Body == "https://soundcloud.com/fixture/sets/list");
        var track = (ChatMusicView)trackBubble.Attachments.Children[0];
        var playlist = (ChatMusicView)playlistBubble.Attachments.Children[0];
        await WaitForLikedLayoutAsync(() => track.Row.Waveform.HasSamples && playlist.Row.Waveform.HasSamples && track.ActualWidth > 400);
        await WaitForLikedLayoutAsync(() => trackBubble.MusicBackdrop.Source != null && playlistBubble.MusicBackdrop.Source != null);
        await WaitForLikedLayoutAsync(() => track.Loading.Reveal > .999 && playlist.Loading.Reveal > .999 && trackBubble.MusicBackdrop.Opacity > .999);
        if (trackBubble.Bubble.ActualWidth > 585 + 1 / Window.DpiScale ||
            Math.Abs(track.Row.Cover.ActualWidth - 160) > 1 / Window.DpiScale || track.Row.Waveform.ActualWidth > 381 + 1 / Window.DpiScale)
            throw new InvalidOperationException("A chat track did not shorten its waveform while retaining the full cover.");
        foreach (var bubble in new[] { trackBubble, playlistBubble })
        {
            var cover = ((ChatMusicView)bubble.Attachments.Children[0]).Row.Cover.Bounds;
            var left = cover.X - bubble.Bubble.Bounds.X;
            var top = cover.Y - bubble.Bubble.Bounds.Y;
            var bottom = (bubble.Body.IsVisible ? bubble.Content.MusicCaptionTop : bubble.Bubble.Bounds.Bottom) - cover.Bottom;
            if (Math.Abs(left - 12) > 1 || Math.Abs(top - left) > 1 || Math.Abs(bottom - left) > 1)
                throw new InvalidOperationException($"Music card padding is not symmetric: {left}, {top}, {bottom}.");
        }
        foreach (var view in new[] { track, playlist })
        {
            var row = view.Row;
            if (Math.Abs(row.Cover.ActualWidth - row.Cover.ActualHeight) > 1 || row.Waveform.ActualWidth < 180 ||
                row.Waveform.Bounds.X < row.Cover.Bounds.Right || row.Waveform.Bounds.Y < row.Title.Bounds.Bottom ||
                !view.Bounds.Contains(row.PlayButton.Bounds) || !view.Bounds.Contains(row.Waveform.Bounds) ||
                Math.Abs(view.ActualHeight - TrackRowLayout.EmbeddedHeight) > 1)
                throw new InvalidOperationException("Chat music lost the shared horizontal library row, waveform or contained controls.");
        }
        if (track.Row.Title.Text != "Fixture track" || !playlist.Row.Author.Text.Contains("Плейлист · 2 трека") || playlist.Row.Title.Text != "Fixture playlist")
            throw new InvalidOperationException("Chat music rows lost track/playlist identity or the playlist count.");
        var glassActions = 0;
        var actionsBottom = 0d;
        // Count the row's material actions, independently of the current
        // liked/reposted variant; selection changes tint, not available actions.
        VisualTree.Visit(track.Row.Root, child => { if (child is MaterialTrackButton { IsVisible: true } button) { glassActions++; actionsBottom = Math.Max(actionsBottom, button.Bounds.Bottom); } });
        if (Math.Abs(track.Row.PlayButton.Bounds.Y - track.Row.Cover.Bounds.Y) > 1 ||
            Math.Abs(actionsBottom - track.Row.Cover.Bounds.Bottom) > 1 || track.Row.Waveform.ActualHeight > 57)
            throw new InvalidOperationException("Music controls no longer align with the top/bottom of the artwork or the embedded waveform is too tall.");
        // The embedded row exposes Play, Like, Repost, Share and Add to playlist.
        if (glassActions != 5 || trackBubble.Bubble.Background != ShellAppearance.Raised || playlistBubble.Bubble.Background != ShellAppearance.Raised ||
            trackBubble.Content.CaptionBackground != ChatBubbleRow.ChatOutgoingColor || playlistBubble.Content.CaptionBackground != Color.Transparent ||
            trackBubble.Footer.Bounds.Bottom > trackBubble.Body.Bounds.Bottom + 1.1 ||
            playlistBubble.Footer.Bounds.Bottom > playlistBubble.Attachments.Bounds.Bottom ||
            playlistBubble.Content.ActualHeight > TrackRowLayout.EmbeddedHeight + 1)
            throw new InvalidOperationException("Music messages lost their artwork backdrop, glass actions or inline delivery footer.");
        // Narrow conversations retain the waveform and four actions without overflow.
        var narrow = new ChatBubbleRow(_chat.Page.BubbleBindings); narrow.Bind(trackBubble.Message!);
        var narrowView = (ChatMusicView)narrow.Attachments.Children[0];
        // Captions add an outside margin. Allocate the measured total height,
        // as the conversation does, rather than taking that margin out of the row.
        narrowView.Measure(new Size(360, double.PositiveInfinity));
        narrowView.Arrange(new Rect(0, 0, 360, narrowView.DesiredSize.Height));
        if (narrowView.Row.Waveform.ActualWidth < 180 || narrowView.Row.Waveform.Bounds.Right > 361)
            throw new InvalidOperationException("A narrow chat clipped the embedded waveform row.");
        VisualTree.Visit(narrowView.Row.Root, child =>
        {
            var pixel = 1 / Window.DpiScale;
            var bounds = new Rect(narrowView.Bounds.X - pixel, narrowView.Bounds.Y - pixel, narrowView.ActualWidth + 2 * pixel, narrowView.ActualHeight + 2 * pixel);
            if (child is Button { IsVisible: true, StyleName: TrackButtons.Glass } action && !bounds.Contains(action.Bounds))
                throw new InvalidOperationException($"A narrow chat clipped the track's share or other glass actions: action={action.Bounds}, view={narrowView.Bounds}.");
        });
        var removed = narrowView.Row.Root; narrow.Clear();
        if (_chat.Page.Music.Rows.TryGetValue(removed, out _)) throw new InvalidOperationException("A recycled chat row retained its music playback binding.");
        narrow.Bind(trackBubble.Message! with { Body = "Plain text" });
        if (narrow.MusicBackdrop.Source != null || !ReferenceEquals(narrow.Bubble.Child, narrow.Content) || narrow.Bubble.MaxWidth != 520)
            throw new InvalidOperationException("A recycled music message retained its background or layout on a text message.");
        narrow.Clear(); narrow.Bind(playlistBubble.Message!);
        narrow.Bubble.Measure(new Size(384, 300)); narrow.Bubble.Arrange(new Rect(0, 0, 384, narrow.Bubble.DesiredSize.Height));
        if (narrow.Footer.Bounds.Bottom > narrow.Attachments.Bounds.Bottom + 1 || narrow.Bubble.ActualHeight > TrackRowLayout.EmbeddedHeight + 25)
            throw new InvalidOperationException("A narrow playlist message put delivery time on a separate row.");
        narrow.Clear();

        var viewer = (ScrollViewer)_chat.Page.Messages.Control.FindVisualChild<ScrollViewer>()!;
        var originalOffset = viewer.VerticalOffset; var wasAtBottom = _chat.Page.Scroll.AtBottom();
        viewer.SetScrollOffsets(0, Math.Max(0, viewer.VerticalOffset + trackBubble.Bubble.Bounds.Y - _chat.Page.Messages.Control.Bounds.Y - 8));
        await WaitForLoginFrameAsync(); CaptureUiPreview("chats-music-waveform");
        var originalPlayer = _playbackState.AudioPlayer; var originalTrack = _playbackState.CurrentTrack; var originalStatus = _playbackState.Controller.Status; var originalPlaying = _playbackState.IsPlaying.Value;
        var originalMaximum = _playerControls.Progress.Maximum; var originalProgress = _playerControls.Progress.Value;
        var originalQueue = _queue.State.Snapshot;
        var fixture = new ChatMusicFixturePlayer(); _playbackState.AudioPlayer = fixture;
        try
        {
            _playbackState.CurrentTrack = track.Item!.Track; _playbackState.Controller.Restore(new(Ready: true, Preparing: false, Paused: false)); _playbackState.IsPlaying.Value = true;
            _playerControls.Progress.Maximum = 120;
            var sourceVersion = _queue.State.SourceVersion;
            _likes.RefreshLikedPlayback();
            await WaitForLikedLayoutAsync(() => track.Row.ShowsPause);
            var button = track.Row.PlayButton;
            var point = new Point(button.Bounds.X + button.Bounds.Width / 2, button.Bounds.Y + button.Bounds.Height / 2);
            MoveActionPointer(point); PressActionPointer(point, true); PressActionPointer(point, false);
            await WaitForLikedLayoutAsync(() => _playbackState.Paused && fixture.Paused && !track.Row.ShowsPause);
            if (!_playbackState.Paused || !fixture.Paused || track.Row.ShowsPause || _queue.State.SourceVersion != sourceVersion || _navigation.CurrentPage.Value != Page.Chats)
                throw new InvalidOperationException("Chat row restarted the current track, navigated away, or failed to pause it.");
            PressActionPointer(point, true); PressActionPointer(point, false);
            await WaitForLikedLayoutAsync(() => !_playbackState.Paused && !fixture.Paused && track.Row.ShowsPause);
            if (_playbackState.Paused || fixture.Paused || !track.Row.ShowsPause) throw new InvalidOperationException("Chat row failed to resume the current track.");
            var wave = track.Row.Waveform.Bounds;
            point = new Point(wave.X + wave.Width * .6, wave.Y + 10);
            MoveActionPointer(point); PressActionPointer(point, true); PressActionPointer(point, false);
            await WaitForLikedLayoutAsync(() => Math.Abs(fixture.Position - 72) < 1);
            if (_queue.State.SourceVersion != sourceVersion || Math.Abs(track.Row.Waveform.Progress - .6) > .02)
                throw new InvalidOperationException("Chat waveform seek replaced the queue or lost the current position.");
            CaptureUiPreview("chats-music-waveform-playing");
            if (originalQueue.Context == null)
            {
                var next = track.Item.Track! with { Id = 103, Title = "Next playlist track", WaveformUrl = "https://wave.sndcdn.com/chat-next-fixture.json" };
                _rows.WaveformRequests[next.WaveformUrl] = Task.FromResult<float[]?>([.1f, .8f, .4f, .7f]);
                _queue.State.StartContext(new(playlist.Item!.Key, playlist.Item.Title, "Плейлист"), [track.Item.Track!, next], 1);
                _playbackState.CurrentTrack = next; _rows.RefreshLikedRows(30);
                await WaitForLikedLayoutAsync(() => playlist.Row.Track?.Id == 103 && playlist.Row.Waveform.HasSamples);
                if (playlist.Row.Title.Text != "Fixture playlist" || !playlist.Row.ShowsPause || track.Row.ShowsPause || Math.Abs(playlist.Row.Waveform.Progress - .25) > .01)
                    throw new InvalidOperationException("Playlist row lost its identity, active-track waveform or progress after advancing.");
            }
        }
        finally
        {
            _playback.CancelSeek(); _playbackState.AudioPlayer = originalPlayer; _playbackState.CurrentTrack = originalTrack; _playbackState.Controller.Restore(originalStatus); _playbackState.IsPlaying.Value = originalPlaying;
            if (originalQueue.Context == null) _queue.State.Clear();
            _playerControls.Timeline.Updating = true; _playerControls.Progress.Maximum = originalMaximum; _playerControls.Progress.Value = originalProgress; _playerControls.Timeline.Updating = false;
            _rows.RefreshLikedRows(0); _likes.RefreshLikedPlayback();
            if (wasAtBottom) _chat.Page.Scroll.RequestBottom(); else viewer.SetScrollOffsets(0, originalOffset);
        }
    }

    private sealed class ChatMusicFixturePlayer : IAudioPlayer
    {
        internal bool Paused; internal double Position;
        public Task PlayAsync(AudioSource source, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SeekAsync(double seconds, CancellationToken cancellationToken = default) { Position = seconds; return Task.CompletedTask; }
        public AudioState Poll() => new(Position, 120, !Paused, false, false);
        public void Pause(bool paused) => Paused = paused;
        public void Volume(double volume) { }
        public void Stop() { }
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
