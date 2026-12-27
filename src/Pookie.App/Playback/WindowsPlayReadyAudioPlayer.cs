using Pookie.Audio;
using Pookie.Logging;

namespace Pookie.App.Playback;

internal sealed class WindowsPlayReadyAudioPlayer(IAudioPlayer native, HttpClient http, Func<Uri, bool> allowed, string store) : IAudioPlayer
{
    private readonly Lock gate = new();
    private PlayReadyPlayback? active;
    // Keep the first startup failure across track changes for this player's lifetime.
    private int? playReadyFailure;
#if WINDOWS
    private Task? startupProbe;
#endif
    private Task closing = Task.CompletedTask;
    private double volume = 70;
    private bool disposed;
    private long generation;
    internal bool HasProtectedSession { get { lock (gate) return active != null; } }

#if WINDOWS
    internal void BeginProbe(CancellationToken token)
    {
        lock (gate)
        {
            if (disposed || active != null || playReadyFailure != null || native is not WindowsAudioPlayer) return;
            startupProbe ??= ProbeAsync(token);
        }
    }

    private async Task ProbeAsync(CancellationToken token)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            var stop = timeout.Token;
            await Task.Run(() => PlayReadyMediaEngine.Probe(store, stop), stop).WaitAsync(stop).ConfigureAwait(false);
            AppLog.For("Pookie.Audio.PlayReady").Debug("Проверка PlayReady при запуске прошла успешно");
        }
        catch (Exception error)
        {
            lock (gate)
            {
                if (disposed || token.IsCancellationRequested || active != null || playReadyFailure != null) return;
                playReadyFailure = error.HResult;
            }
            AppLog.For("Pookie.Audio.PlayReady").Information(
                "Проверка PlayReady при запуске не прошла ({Type}, 0x{HResult:X8}), используем WebView2",
                error.GetType().Name, error.HResult);
        }
    }
#endif

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">The audio source has invalid playback parameters</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested</exception>
    /// <exception cref="ObjectDisposedException">The instance has been disposed</exception>
    public async Task PlayAsync(AudioSource source, CancellationToken cancellationToken = default)
    {
        long selection;
        Task pending;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            selection = ++generation;
            pending = StopCoreAsync();
        }
        await pending.ConfigureAwait(false);
        void CheckSelection()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (disposed || selection != generation) throw new OperationCanceledException();
        }

        if (source.Transport != AudioTransport.WidevineHls)
        {
            Task start;
            lock (gate)
            {
                CheckSelection();
                start = native.PlayAsync(source, cancellationToken);
            }
            await start.ConfigureAwait(false);
            return;
        }
        if (!double.IsFinite(source.NormalizationGainDb) || source.NormalizationGainDb is < -24 or > 6)
            throw new ArgumentOutOfRangeException(nameof(source));

#if WINDOWS
        Task? probe;
        lock (gate) { CheckSelection(); probe = startupProbe; }
        if (probe != null) await probe.WaitAsync(cancellationToken).ConfigureAwait(false);
#endif
        int? failure;
        lock (gate) { CheckSelection(); failure = playReadyFailure; }

        async Task StartPlayReadyAsync(bool withEffect)
        {
            PlayReadyPlayback playback;
            lock (gate)
            {
                CheckSelection();
                active = playback = new(http, source, allowed, store, volume, withEffect);
            }
            try { await playback.Ready.WaitAsync(TimeSpan.FromSeconds(90), cancellationToken).ConfigureAwait(false); }
            catch
            {
                lock (gate) if (active == playback) CloseActive();
                await playback.Completion.ConfigureAwait(false);
                throw;
            }
        }

        const int noInterface = unchecked((int)0x80004002);
        var browser = native as WindowsAudioPlayer;
        if (failure is null)
        {
            try { await StartPlayReadyAsync(withEffect: true).ConfigureAwait(false); return; }
            catch (Exception error) when (error is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                failure = error.HResult;
                if (browser is null && failure != noInterface) throw;
                if (browser != null)
                {
                    lock (gate)
                    {
                        CheckSelection();
                        playReadyFailure = failure;
                    }
                    AppLog.For("Pookie.Audio.PlayReady").Information(
                        "PlayReady не запустил трек ({Type}, 0x{HResult:X8}), используем WebView2 до перезапуска", error.GetType().Name, error.HResult);
                }
            }
        }
        else AppLog.For("Pookie.Audio.PlayReady").Debug("Пропускаем PlayReady после предыдущего отказа, запускаем WebView2");

        if (browser != null)
        {
            Task fallback;
            lock (gate)
            {
                CheckSelection();
                fallback = browser.StartBrowserAsync(source, cancellationToken);
            }
            try { await fallback.ConfigureAwait(false); return; }
            catch (Exception browserError) when (failure == noInterface &&
                browserError is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                lock (gate) CheckSelection();
                AppLog.Failure("Pookie.Audio.PlayReady", "WebView2 не запустил трек", browserError, Serilog.Events.LogEventLevel.Warning);
            }
        }
        // Some protected paths require IMFActivate for the optional volume effect.
        AppLog.For("Pookie.Audio.PlayReady").Debug("NATIVE_MF_RETRY_WITHOUT_EFFECT 0x{HResult:X8}", failure);
        await StartPlayReadyAsync(withEffect: false).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">The requested position is not finite</exception>
    public Task SeekAsync(double seconds, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        lock (gate) return active?.SeekAsync(seconds, cancellationToken) ?? native.SeekAsync(seconds, cancellationToken);
    }

    /// <inheritdoc/>
    public void Pause(bool paused)
    {
        lock (gate)
        {
            if (active is { } playback) playback.Pause(paused);
            else native.Pause(paused);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">The supplied percentage is not finite</exception>
    public void Volume(double percent)
    {
        if (!double.IsFinite(percent)) throw new ArgumentOutOfRangeException(nameof(percent));
        lock (gate)
        {
            volume = Math.Clamp(percent, 0, 200);
            native.Volume(volume);
            active?.Volume(volume);
        }
    }

    /// <inheritdoc/>
    public AudioState Poll()
    {
        lock (gate) return active?.Poll() ?? native.Poll();
    }

    /// <inheritdoc/>
    public void Stop()
    {
        lock (gate)
        {
            generation++;
            CloseActive();
            native.Stop();
        }
    }

    /// <inheritdoc/>
    public Task StopAsync()
    {
        lock (gate) { generation++; return StopCoreAsync(); }
    }

    private Task StopCoreAsync()
    {
        CloseActive();
        return Task.WhenAll(native.StopAsync(), closing);
    }

    private void CloseActive()
    {
        if (active is not { } playback) return;
        active = null;
        var shutdown = playback.DisposeAsync().AsTask();
        closing = closing.IsCompletedSuccessfully ? shutdown : Task.WhenAll(closing, shutdown);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            CloseActive();
            native.Dispose();
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        Dispose();
        await closing.ConfigureAwait(false);
        await native.DisposeAsync().ConfigureAwait(false);
    }
}
