using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Pookie.Audio;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyBufferUiAsync()
    {
        var original = _playbackState.AudioPlayer;
        var fixture = new BufferFixturePlayer();
        _playback.PollTimer.Stop();
        _playbackState.AudioPlayer = fixture;
        try
        {
            await _playback.PlayAsync(_likesState.Tracks[0]);
            fixture.State = new(30, 120, true, false, false) { BufferedEnd = 90 };
            _playback.Poll();
            await WaitForLikedLayoutAsync(() => _playerControls.Progress.ActualWidth > 100 && _shellControls.PlayerChrome.Opacity == 1 && _shellControls.PlayerChrome.Height == PlayerAppearance.BarHeight);
            if (_playerControls.Timeline.Buffer.IsHitTestVisible || _playerControls.Timeline.Buffer.Bounds != _playerControls.Progress.Bounds || _playerControls.Timeline.Buffer.EndFraction != .75 || _playerControls.Progress.Value != 30)
                throw new InvalidOperationException("The buffer did not align behind the interactive progress slider.");
            var colors = SampleTimelineColors();
            if (!(colors[0] > colors[1] + 25 && colors[1] > colors[2] + 25))
                throw new InvalidOperationException($"Played, buffered and empty rail are not distinct: {string.Join(',', colors)}");
            CaptureUiPreview("player-buffered");
            await VerifyTimelineAnimationAsync(fixture);
            _playback.BeginSeekDrag();
            _playerControls.Progress.Value = 80;
            _playback.Poll();
            if (_playerControls.Progress.Value != 80) throw new InvalidOperationException("Buffer polling overwrote a seek preview.");
            _playback.EndSeekDrag();
            if (_playerControls.Timeline.Buffer.EndFraction != .5 || !_playerControls.Timeline.Buffer.IsVisible)
                throw new InvalidOperationException("Seek cleared or hid the already drawn buffer.");
            await WaitForLikedLayoutAsync(() => !_playback.Seeking);
            _playback.Poll();
            await WaitForLikedLayoutAsync(() => !_playerControls.Timeline.Buffer.Animating);
            if (_playerControls.Timeline.Buffer.EndFraction != 100d / 120)
                throw new InvalidOperationException("Seek retained the old buffer endpoint.");
            _playerControls.Timeline.Updating = true;
            try
            {
                _playerControls.Progress.Value = 0;
                var afterSeek = SampleTimelineColors();
                if (Math.Abs(afterSeek[0] - afterSeek[1]) > 1 || afterSeek[1] < afterSeek[2] + 25)
                    throw new InvalidOperationException("Buffered rail did not extend continuously from the beginning after seeking.");
            }
            finally { _playerControls.Progress.Value = fixture.State.Position; _playerControls.Timeline.Updating = false; }
            fixture.State = fixture.State with { Buffering = true, BufferedStart = 0, BufferedEnd = 0 };
            _playback.Poll();
            if (!_playerControls.Timeline.Buffer.IsVisible || !_playerControls.Progress.IsVisible || _playerControls.Timeline.Loading.IsVisible || _playerControls.Timeline.Buffer.EndFraction != 100d / 120)
                throw new InvalidOperationException("A seek/underrun replaced or cleared the progress layers.");
            _playback.BeginSeekDrag();
            _playerControls.Progress.Value = 40;
            _playback.EndSeekDrag();
            await WaitForLikedLayoutAsync(() => !_playback.Seeking);
            if (fixture.State.Position != 40) throw new InvalidOperationException("The visible slider could not seek while waiting for audio.");
            fixture.State = fixture.State with { Buffering = false, BufferedStart = 0, BufferedEnd = 0 };
            _playback.Poll();
            await WaitForLikedLayoutAsync(() => !_playerControls.Timeline.Buffer.Animating);
            if (!_playerControls.Timeline.Buffer.IsVisible || !_playerControls.Progress.IsVisible || _playerControls.Timeline.Buffer.EndFraction != 0)
                throw new InvalidOperationException("Empty buffer did not restore the normal progress rail.");
            fixture.State = fixture.State with { BufferedEnd = 100 };
            _playback.Poll();
            await _playback.PlayAsync(_likesState.Tracks[1]);
            if (_playerControls.Timeline.Buffer.EndFraction != 0) throw new InvalidOperationException("Track switch retained the previous buffer.");
            Console.WriteLine("BUFFER_UI_OK: distinct rail layers; smooth progress, buffer growth/shrink, no seek feedback, preserved buffer during seek/underrun, empty buffer and track reset");
        }
        catch (Exception error) { Environment.ExitCode = 1; Console.Error.WriteLine("BUFFER_UI_FAILED: " + error); }
        finally { _playbackState.AudioPlayer = original; Window.Close(); }
    }

    private async Task VerifyTimelineAnimationAsync(BufferFixturePlayer fixture)
    {
        var frames = new List<(double Progress, double Buffer)>();
        void RecordFrame() => frames.Add((_playerControls.Progress.Value, _playerControls.Timeline.Buffer.EndFraction));
        Window.FrameRendered += RecordFrame;
        try
        {
            fixture.State = fixture.State with { Position = 36, BufferedEnd = 110 };
            _playback.Poll();
            if (_playerControls.Progress.Value != 30 || _playerControls.Timeline.Buffer.EndFraction != .75)
                throw new InvalidOperationException("A new playback sample jumped directly to its target.");
            await WaitForLikedLayoutAsync(() => !_playerControls.Timeline.Animating && !_playerControls.Timeline.Buffer.Animating);
            if (frames.Count(frame => frame.Progress is > 30 and < 36) < 3 ||
                frames.Count(frame => frame.Buffer is > .75 and < (110d / 120)) < 3 ||
                Math.Abs(_playerControls.Progress.Value - 36) > .000001 || Math.Abs(_playerControls.Timeline.Buffer.EndFraction - 110d / 120) > .000001 ||
                _playback.PendingSeek != null || _playback.Seeking || fixture.SeekCount != 0)
                throw new InvalidOperationException("Timeline smoothing missed intermediate rendered frames or generated a seek.");
            frames.Clear();
            fixture.State = fixture.State with { BufferedEnd = 60 };
            _playback.Poll();
            await WaitForLikedLayoutAsync(() => !_playerControls.Timeline.Buffer.Animating);
            if (frames.Count(frame => frame.Buffer > .5 && frame.Buffer < 110d / 120) < 3)
                throw new InvalidOperationException("Buffer contraction jumped instead of animating.");
            // Pointer input interrupts an in-flight playback animation immediately.
            fixture.State = fixture.State with { Position = 42 };
            _playback.Poll();
            _playback.BeginSeekDrag();
            _playerControls.Progress.Value = 50;
            await WaitForLoginFrameAsync();
            await WaitForLoginFrameAsync();
            if (_playerControls.Timeline.Animating || _playerControls.Progress.Value != 50)
                throw new InvalidOperationException("Playback animation moved the pointer's seek preview.");
            _playback.EndSeekDrag();
            await WaitForLikedLayoutAsync(() => !_playback.Seeking);
        }
        finally { Window.FrameRendered -= RecordFrame; }
    }

    private byte[] SampleTimelineColors()
    {
        var scale = Window.DpiScale;
        using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(
            (int)Math.Ceiling(Window.ClientSize.Width * scale), (int)Math.Ceiling(Window.ClientSize.Height * scale), scale));
        using var context = Window.GraphicsFactory.CreateContext(surface);
        context.BeginFrame(surface);
        Window.Content!.Render(context);
        context.EndFrame();
        var cpu = (ICpuPixelSurface)surface;
        var pixels = cpu.GetReadOnlyPixelSpan();
        var colors = new byte[3];
        var fractions = new[] { .125, .5, .875 };
        for (var i = 0; i < colors.Length; i++)
        {
            var x = (int)((_playerControls.Progress.Bounds.X + 7 + (_playerControls.Progress.Bounds.Width - 14) * fractions[i]) * scale);
            var y = (int)((_playerControls.Progress.Bounds.Y + _playerControls.Progress.Bounds.Height / 2) * scale);
            colors[i] = pixels[y * cpu.StrideBytes + x * 4 + 2];
        }
        return colors;
    }

    private sealed class BufferFixturePlayer : IAudioPlayer
    {
        public AudioState State = new(0, 0, false, false, false);
        public int SeekCount, PlayCount;
        public AudioState Poll() => State;
        public Task PlayAsync(AudioSource source, CancellationToken cancellationToken = default)
        { PlayCount++; State = new(0, source.Duration, true, false, false); return Task.CompletedTask; }
        public Task SeekAsync(double seconds, CancellationToken cancellationToken = default)
        { SeekCount++; State = State with { Position = seconds, BufferedStart = seconds, BufferedEnd = Math.Min(State.Duration, seconds + 20) }; return Task.CompletedTask; }
        public void Pause(bool paused) => State = State with { Playing = !paused };
        public void Stop() => State = new(0, 0, false, false, false);
        public void Volume(double percent) { }
        public void Dispose() => Stop();
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
