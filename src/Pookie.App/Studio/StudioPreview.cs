using Aprillz.MewUI;
using Pookie.Audio;
using SoundFlow.Codecs.FFMpeg;
using SoundFlow.Structs;

namespace Pookie.App;

// A separate local transport keeps the draft out of listening history, queue and presence.
internal sealed class StudioPreview : IDisposable
{
    private readonly WindowRuntime runtime;
    private readonly PlaybackSessionState state;
    private readonly PlaybackCoordinator playback;
    private readonly PlayerControls controls;
    private readonly DispatcherTimer timer = new(TimeSpan.FromMilliseconds(100));
    private SoundFlowPlayer? player;
    private int generation;
    private bool preparing;
    internal Action? Progress, Failed;
    internal StudioTrack? Current { get; private set; }
    internal double Position { get; private set; }
    internal double Fraction { get; private set; }
    internal bool Playing { get; private set; }

    internal StudioPreview(WindowRuntime runtime, PlaybackSessionState state, PlaybackCoordinator playback, PlayerControls controls)
    {
        this.runtime = runtime;
        this.state = state;
        this.playback = playback;
        this.controls = controls;
        timer.Tick += Tick;
    }

    internal void Toggle(StudioTrack track, double? fraction = null)
    {
        if (preparing && Current == track) return;
        runtime.Run(() => PlayAsync(track, fraction));
    }

    private async Task PlayAsync(StudioTrack track, double? fraction)
    {
        var request = ++generation;
        try
        {
            if (state.IsPlaying.Value) playback.SetPlaybackPaused(true);
            if (player != null && Current == track && fraction == null)
            {
                Playing = !Playing;
                if (Playing) player.Volume(controls.Volume.Value);
                player.Pause(!Playing);
                if (Playing) timer.Start();
                else timer.Stop();
                Progress?.Invoke();
                return;
            }

            preparing = true;
            var changed = Current != track;
            if (changed) Position = Fraction = 0;
            Current = track;
            if (player == null)
            {
                var created = await Task.Run(() => new SoundFlowPlayer(silent: runtime.IsolatedRun && state.AudioPlayer == null));
                if (generation != request || runtime.IsDisposed) { created.Dispose(); return; }
                player = created;
            }
            var local = player;
            local.Volume(controls.Volume.Value);
            if (changed) await local.PlayAsync(new(track.File.Path, AudioTransport.File, track.File.Duration?.TotalSeconds ?? 0), runtime.Lifetime.Token);
            if (generation != request) return;
            if (fraction.HasValue && track.File.Duration is { } duration)
                await local.SeekAsync(fraction.Value * duration.TotalSeconds, runtime.Lifetime.Token);
            if (generation != request) return;
            if (state.IsPlaying.Value) { Stop(); return; }
            local.Pause(false);
            Playing = true;
            preparing = false;
            timer.Start();
            Tick();
        }
        catch (Exception) { if (request == generation) Fail(); }
    }

    private void Tick()
    {
        if (player == null || preparing) return;
        if (state.IsPlaying.Value || runtime.IsDisposed) { Stop(); return; }
        try
        {
            player.Volume(controls.Volume.Value);
            var position = player.Poll();
            if (position.Ended) { Stop(); return; }
            Position = position.Position;
            Fraction = position.Duration > 0 ? Math.Clamp(Position / position.Duration, 0, 1) : 0;
            Progress?.Invoke();
        }
        catch (Exception) { Fail(); }
    }

    private void Fail()
    {
        Stop();
        if (!runtime.IsDisposed) Failed?.Invoke();
    }

    internal void Stop()
    {
        generation++;
        timer.Stop();
        player?.Dispose();
        player = null;
        Current = null;
        Position = Fraction = 0;
        preparing = Playing = false;
        Progress?.Invoke();
    }

    /// <summary>Releases resources used for upload previews</summary>
    public void Dispose()
    {
        Progress = Failed = null;
        Stop();
        timer.Dispose();
    }

    // Decode only the open editor's waveform and keep a fixed-size RMS envelope.
    internal static float[] ReadWaveform(StudioAudioFile file, CancellationToken token)
    {
        using var stream = File.OpenRead(file.Path);
        using var decoder = new FFmpegCodecFactory().TryCreateDecoder(stream, out var format, AudioFormat.DvdHq)
            ?? throw new InvalidDataException();
        var length = file.Duration?.TotalSeconds * format.SampleRate * format.Channels ?? decoder.Length;
        if (length <= 0) return [];
        const int bars = 1200;
        var samples = new float[bars];
        var pcm = new float[8192];
        var step = Math.Max(1L, (long)Math.Ceiling(length / bars));
        long position = 0;
        var peak = 0f;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var count = decoder.Decode(pcm);
            if (count <= 0) break;
            for (var i = 0; i < count;)
            {
                var bar = (int)Math.Min(bars - 1, position / step);
                var take = (int)Math.Min(count - i, step - position % step);
                var energy = 0f;
                foreach (var sample in pcm.AsSpan(i, take)) energy += sample * sample;
                samples[bar] += energy;
                peak = Math.Max(peak, samples[bar]);
                position += take;
                i += take;
            }
        }
        if (peak > 0)
            for (var i = 0; i < bars; i++) samples[i] = MathF.Sqrt(samples[i] / peak);
        return samples;
    }
}
