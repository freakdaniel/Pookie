using Pookie.Localization;
using SoundFlow.Abstracts.Devices;
using SoundFlow.Backends.MiniAudio;
using SoundFlow.Backends.MiniAudio.Enums;
using SoundFlow.Components;

namespace Pookie.Audio;

/// <summary>Streams decoded audio through the SoundFlow output device</summary>
public sealed class SoundFlowPlayer : IAudioPlayer
{
    private readonly MiniAudioEngine engine;
    private readonly HttpClient http;
    private readonly Func<Uri, bool> allowed;
    private readonly SemaphoreSlim operations = new(1);
    private readonly Lock stateSync = new();
    private readonly Lock preparationSync = new();
    private readonly List<Task> decoding = [];
    private AudioPlaybackDevice? device;
    private SoundPlayer? player;
    private StreamingProvider? provider;
    private StreamingProvider? preparingProvider;
    private EncodedTrackCache? cache;
    private CancellationTokenSource? pending;
    private AudioSource? source;
    private long generation;
    private float volume = .7f;
    private bool paused;
    private bool endedReported;
    private bool disposed;
    private Task? release;

    /// <summary>Opens the audio engine, optionally using a silent device and a custom media URL policy</summary>
    /// <param name="silent">Whether to use silent playback</param>
    /// <param name="allowedUri">Optional filter for media addresses</param>
    /// <exception cref="InvalidOperationException">No audio output is available</exception>
    public SoundFlowPlayer(bool silent = false, Func<Uri, bool>? allowedUri = null)
    {
        http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };
        allowed = allowedUri ?? (uri => uri.UserInfo.Length == 0 && (uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback)));
        // SoundFlow 1.4.1's Null enum is 0 (native WASAPI); the bundled miniaudio ABI uses 14.
        // Leave normal backend probing to miniaudio; use the correct ABI value for headless checks.
        const MiniAudioBackend nativeNull = (MiniAudioBackend)14;
        engine = new MiniAudioEngine(silent ? [nativeNull] : null);
        if (!silent && engine.ActiveBackend == nativeNull)
        {
            engine.Dispose(); http.Dispose();
            throw new InvalidOperationException(UiText.Get("audio.output.unavailable"));
        }
    }

    /// <inheritdoc/>
    public Task PlayAsync(AudioSource source, CancellationToken cancellationToken = default) => StartAsync(source, 0, false, cancellationToken);

    private Task StartAsync(AudioSource target, double position, bool startPaused, CancellationToken token, bool reuseCache = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var request = Interlocked.Increment(ref generation);
        lock (preparationSync) pending?.Cancel();
        // Native device teardown/setup can wait for audio callbacks. Keep that
        // work off the caller's UI context, including the first synchronous part.
        return Task.Run(() => PrepareAsync(target, position, startPaused, reuseCache, request, token));
    }

    private async Task PrepareAsync(AudioSource target, double position, bool startPaused, bool reuseCache, long request, CancellationToken token)
    {
        await operations.WaitAsync(token).ConfigureAwait(false);
        StreamingProvider? next = null;
        try
        {
            if (request != generation || disposed) throw new OperationCanceledException();
            StopCore(keepCache: reuseCache && target == source);
            CancellationToken operationToken;
            lock (stateSync)
            {
                if (request != generation || disposed) throw new OperationCanceledException();
                source = target;
                if (target.Transport != AudioTransport.File) cache ??= new EncodedTrackCache(http);
                paused = startPaused;
                lock (preparationSync)
                {
                    if (request != generation || disposed) throw new OperationCanceledException();
                    pending = CancellationTokenSource.CreateLinkedTokenSource(token);
                    operationToken = pending.Token;
                }
            }
            lock (stateSync)
            {
                next = new StreamingProvider(http, target, position, allowed, operationToken, cache);
                preparingProvider = next;
            }
            decoding.RemoveAll(task => task.IsCompleted);
            decoding.Add(next.Completion);
            var format = await next.Ready.WaitAsync(operationToken).ConfigureAwait(false);
            operationToken.ThrowIfCancellationRequested();
            AudioPlaybackDevice? nextDevice = null;
            SoundPlayer? nextPlayer = null;
            try
            {
                // Native creation/start may wait on the device. The UI's Poll,
                // Volume and Pause only take the short publication lock below.
                AudioStartup.Device();
                nextDevice = engine.InitializePlaybackDevice(null, format);
                nextPlayer = new SoundPlayer(engine, format, next);
                nextDevice.MasterMixer.AddComponent(nextPlayer);
                nextDevice.Start();
                lock (stateSync)
                {
                    if (request != generation || disposed) throw new OperationCanceledException();
                    provider = next; preparingProvider = null;
                    source = target; endedReported = false;
                    nextPlayer.Volume = volume;
                    if (!paused) nextPlayer.Play();
                    device = nextDevice; player = nextPlayer;
                    nextDevice = null; nextPlayer = null;
                }
            }
            finally
            {
                nextDevice?.Stop();
                if (nextPlayer != null) { nextDevice?.MasterMixer.RemoveComponent(nextPlayer); nextPlayer.Dispose(); }
                nextDevice?.Dispose();
            }
        }
        catch { next?.Dispose(); StopCore(); throw; }
        finally { operations.Release(); }
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">The requested position is not finite</exception>
    public Task SeekAsync(double seconds, CancellationToken cancellationToken = default)
    {
        lock (stateSync)
        {
            if (source == null) return Task.CompletedTask;
            if (!double.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            var duration = provider?.Duration ?? source.Duration;
            var position = Math.Max(0, duration > 0 ? Math.Min(seconds, Math.Max(0, duration - .01)) : seconds);
            return StartAsync(source, position, paused, cancellationToken, reuseCache: true);
        }
    }

    /// <inheritdoc/>
    public void Pause(bool paused)
    {
        lock (stateSync)
        {
            this.paused = paused;
            if (paused) player?.Pause(); else player?.Play();
        }
    }
    /// <inheritdoc/>
    /// <remarks>Finite input is clamped to 0–200 percent</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The supplied percentage is not finite</exception>
    public void Volume(double percent)
    {
        lock (stateSync)
        {
            if (!double.IsFinite(percent)) throw new ArgumentOutOfRangeException(nameof(percent));
            volume = (float)Math.Clamp(percent / 100, 0, 2);
            player?.Volume = volume;
        }
    }
    /// <inheritdoc/>
    public AudioState Poll()
    {
        lock (stateSync)
        {
            // The decoder can fail several seconds ahead of playback. Drain queued PCM first.
            var ended = provider?.Ended == true;
            var notifyEnd = ended && !endedReported;
            if (notifyEnd)
            {
                endedReported = true;
                player?.Pause();
                if (provider?.Error is { } error) throw error;
            }
            return new(provider?.Seconds ?? 0, provider?.Duration ?? 0, provider != null && !paused && !ended && !provider.Buffering,
                provider?.Buffering == true && !paused, notifyEnd)
            {
                BufferedStart = source?.Transport == AudioTransport.File ? 0 : provider?.Seconds ?? 0,
                BufferedEnd = source?.Transport == AudioTransport.File ? provider?.Duration ?? 0 : provider?.BufferedEnd ?? 0,
                NormalizationGainDb = provider?.NormalizationGainDb
            };
        }
    }
    private void CancelPreparation()
    {
        Interlocked.Increment(ref generation);
        lock (preparationSync) pending?.Cancel();
    }
    /// <inheritdoc/>
    public async Task StopAsync()
    {
        CancelPreparation();
        await operations.WaitAsync().ConfigureAwait(false);
        try { await Task.Run(() => StopCore()).ConfigureAwait(false); }
        finally { operations.Release(); }
    }
    /// <inheritdoc/>
    public void Stop()
    {
        CancelPreparation();
        operations.Wait();
        try { StopCore(); }
        finally { operations.Release(); }
    }
    private void StopCore(bool keepCache = false)
    {
        AudioPlaybackDevice? oldDevice; SoundPlayer? oldPlayer;
        StreamingProvider? oldProvider, oldPreparing;
        EncodedTrackCache? oldCache = null;
        lock (stateSync)
        {
            oldDevice = device; oldPlayer = player; oldProvider = provider; oldPreparing = preparingProvider;
            preparingProvider = null; player = null; provider = null; device = null; source = null;
            lock (preparationSync) { pending?.Cancel(); pending?.Dispose(); pending = null; }
            if (!keepCache) { oldCache = cache; cache = null; }
        }
        // operations serializes native ownership. No device wait holds stateSync.
        oldDevice?.Stop(); oldPlayer?.Pause();
        if (oldPlayer != null) oldDevice?.MasterMixer.RemoveComponent(oldPlayer);
        oldPlayer?.Dispose(); oldProvider?.Dispose();
        if (!ReferenceEquals(oldPreparing, oldProvider)) oldPreparing?.Dispose();
        oldDevice?.Dispose();
        if (oldCache != null) { oldCache.Dispose(); decoding.Add(oldCache.Completion); }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (stateSync)
        {
            if (disposed) return;
            disposed = true;
            // Shutdown callers await release; native teardown never blocks UI disposal.
            release = Task.Run(async () => { await StopAsync().ConfigureAwait(false); await ReleaseAsync().ConfigureAwait(false); });
        }
    }
    /// <inheritdoc/>
    public async ValueTask DisposeAsync() { Dispose(); await release!.ConfigureAwait(false); }
    private async Task ReleaseAsync()
    {
        await operations.WaitAsync();
        try { await Task.WhenAll(decoding); engine.Dispose(); http.Dispose(); }
        finally { operations.Release(); }
    }
}
