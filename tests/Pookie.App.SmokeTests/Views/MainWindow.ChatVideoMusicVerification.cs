using Aprillz.MewUI;
using Pookie.Audio;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatVideoMusicAsync(string messageId)
    {
        await WaitForLikedLayoutAsync(() => _playback.VideoMusicGain == 1);
        var originalPlayer = _playbackState.AudioPlayer; var originalTrack = _playbackState.CurrentTrack; var originalStatus = _playbackState.Controller.Status; var originalPlaying = _playbackState.IsPlaying.Value;
        var originalVolume = _playerControls.Volume.Value;
        var fixture = new VideoMusicFixturePlayer(); _playbackState.AudioPlayer = fixture;
        _playbackState.CurrentTrack = new SoundCloudTrack { Id = 1234567, Title = "Video music fixture", Duration = 12000 };
        _playbackState.Controller.Restore(new(Ready: true, Preparing: false, Paused: false)); _playbackState.IsPlaying.Value = true; _playerControls.Volume.Value = 63;
        _playback.ApplyMusicVolume();
        try
        {
            var opening = _chat.Page.Viewer.ActivateAsync(messageId, 0);
            await WaitForLikedLayoutAsync(() => fixture.Level is > 0 and < 63);
            if (fixture.Paused || _playerControls.Volume.Value != 63) throw new InvalidOperationException("Music paused before fading out or changed the selected volume.");
            await opening;
            if (!fixture.Paused || fixture.Level != 0 || !_playback.VideoMusicPaused) throw new InvalidOperationException("Opening video did not fade/pause music.");
            await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Version > 0 && _chat.Page.Viewer.Surface.Reveal > .999);

            // Actual routed clicks: controls and picture stay open, letterboxing closes.
            Click(new Point(_chat.Page.Viewer.Controls.Bounds.X + 8, _chat.Page.Viewer.Controls.Bounds.Y + 8));
            if (!_chat.Page.Viewer.Open.Value) throw new InvalidOperationException("A video control click closed the viewer.");
            var picture = _chat.Page.Viewer.PictureBounds();
            Click(new Point(picture.X + picture.Width / 2, picture.Y + picture.Height / 2));
            if (!_chat.Page.Viewer.Open.Value) throw new InvalidOperationException("Clicking the video picture closed the viewer.");
            // Mixed photo/video galleries also have arrows at the vertical centre.
            Click(new Point(_chat.Page.Viewer.Image.Bounds.X + 4, picture.Y + 16));
            if (_chat.Page.Viewer.Open.Value) throw new InvalidOperationException("Clicking video letterboxing did not close the viewer.");
            await WaitForLikedLayoutAsync(() => fixture.Level is > 0 and < 63);
            if (fixture.Paused) throw new InvalidOperationException("Music did not resume during the fade in.");
            await _chat.Page.Viewer.Closing;
            await WaitForLikedLayoutAsync(() => fixture.Level == 63);
            if (_playerControls.Volume.Value != 63) throw new InvalidOperationException("Video changed the selected music volume.");

            // A paused track stays paused. Rapid close/reopen reverses the fade safely.
            _playback.SetPlaybackPaused(true);
            await _chat.Page.Viewer.ActivateAsync(messageId, 0);
            Click(new Point(4, 200));
            if (_chat.Page.Viewer.Open.Value) throw new InvalidOperationException("Clicking the outer viewer backdrop did not close it.");
            await _chat.Page.Viewer.Closing; await WaitForLikedLayoutAsync(() => fixture.Level == 63);
            if (!fixture.Paused) throw new InvalidOperationException("Closing video started an initially paused track.");
            _playback.SetPlaybackPaused(false);
            opening = _chat.Page.Viewer.ActivateAsync(messageId, 0);
            await WaitForLikedLayoutAsync(() => fixture.Level is > 0 and < 63);
            _chat.Page.Viewer.Close();
            await _chat.Page.Viewer.ActivateAsync(messageId, 0); await opening;
            if (!fixture.Paused || fixture.Level != 0) throw new InvalidOperationException("Rapid video reopen lost music suspension.");
            await _chat.Page.Viewer.ActivateAsync(messageId, 0);
            if (!fixture.Paused || fixture.Level != 0) throw new InvalidOperationException("Video replacement briefly resumed music.");
            _playerControls.Volume.Value = 41;
            if (fixture.Level != 0) throw new InvalidOperationException("Changing music volume bypassed viewer suspension.");
            // Explicit pause after the automatic pause must revoke automatic resume.
            await _playback.ToggleAsync(); await _playback.ToggleAsync();
            _chat.Page.Viewer.Close(); await _chat.Page.Viewer.Closing; await WaitForLikedLayoutAsync(() => fixture.Level == 41);
            if (!fixture.Paused) throw new InvalidOperationException("Closing video undid an explicit music pause.");
            _playback.SetPlaybackPaused(false); await _chat.Page.Viewer.ActivateAsync(messageId, 0);
            await _playback.HandleMediaCommandAsync(new(Pookie.Media.MediaAction.Pause));
            _chat.Page.Viewer.Close(); await _chat.Page.Viewer.Closing; await WaitForLikedLayoutAsync(() => fixture.Level == 41);
            if (!fixture.Paused) throw new InvalidOperationException("Closing video undid an explicit system media pause.");
        }
        finally
        {
            _chat.Page.Viewer.Close(true); await _chat.Page.Viewer.Closing;
            _playback.VideoMusicFade.Stop(); _playback.VideoMusicFadeCompletion?.TrySetResult(); _playback.VideoMusicGain = 1;
            _playback.VideoMusicGeneration = null; _playback.VideoMusicPaused = false;
            _playbackState.AudioPlayer = originalPlayer; _playbackState.CurrentTrack = originalTrack; _playbackState.Controller.Restore(originalStatus); _playbackState.IsPlaying.Value = originalPlaying; _playerControls.Volume.Value = originalVolume; _playback.ApplyMusicVolume();
        }
        void Click(Point point) { MoveActionPointer(point); PressActionPointer(point, true); PressActionPointer(point, false); }
    }
    private sealed class VideoMusicFixturePlayer : IAudioPlayer
    {
        internal bool Paused; internal double Level;
        public Task PlayAsync(AudioSource source, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SeekAsync(double seconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public AudioState Poll() => new(0, 12, !Paused, false, false);
        public void Pause(bool paused) => Paused = paused;
        public void Volume(double volume) => Level = volume;
        public void Stop() { }
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
