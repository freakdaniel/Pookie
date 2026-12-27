using Pookie.Localization;
using Pookie.App.Browser;
using Pookie.Audio;
using Pookie.SoundCloud;

namespace Pookie.App.Playback;

// SoundFlow handles ordinary audio. The WebView owns the fallback EME session.
internal sealed class WindowsAudioPlayer(IAudioPlayer native, Func<IBrowserAudioSession?> session) : IAudioPlayer
{
    private readonly Lock sync = new();
    private IBrowserAudioSession? browser;
    private string? playbackId;
    private AudioState state = new(0, 0, false, false, false);
    private Exception? error;
    private bool endedReported;
    private bool disposed;
    private double volume = 70;
    private CancellationTokenSource? preparing;
    private readonly List<Task> controls = [];
    private Task stopping = Task.CompletedTask;

    /// <inheritdoc/>
    /// <exception cref="ObjectDisposedException">The instance has been disposed</exception>
    public async Task PlayAsync(AudioSource source, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (source.Transport != AudioTransport.WidevineHls)
        {
            ClearBrowser();
            await native.PlayAsync(source, cancellationToken);
            return;
        }
        await StopAsync();
        await StartBrowserAsync(source, cancellationToken);
    }

    // The PlayReady caller has already stopped both players. Register this
    // start synchronously so a newer Stop can cancel it before the first await.
    internal async Task StartBrowserAsync(AudioSource source, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        var connected = session() ?? throw new InvalidOperationException(UiText.Get("drm.playback.signInRequired"));
        var id = Guid.NewGuid().ToString("N");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        lock (sync)
        {
            preparing = timeout;
            browser = connected; playbackId = id; error = null; endedReported = false;
            state = new(0, source.Duration, false, true, false);
            connected.Changed += Received;
        }
        try
        {
            await connected.SendAudioAsync(new("start", id, source.Location, source.LicenseAuthToken, Volume: volume,
                NormalizationGainDb: source.NormalizationGainDb, PageUrl: source.BrowserPage), timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            lock (sync)
            {
                if (playbackId != id) throw new OperationCanceledException();
                if (error != null) throw error;
            }
        }
        catch (Exception startupError)
        {
            Exception? failure;
            bool timedOut;
            lock (sync)
            {
                timedOut = playbackId == id && timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested;
                failure = playbackId == id ? error : null;
                if (playbackId == id) ClearBrowser();
            }
            if (failure != null) throw failure;
            if (timedOut && startupError is OperationCanceledException) throw new TimeoutException(UiText.Get("drm.stream.loadFailed"), startupError);
            throw;
        }
        finally { lock (sync) if (preparing == timeout) preparing = null; }
    }

    private void Received(BrowserRequestEvent message)
    {
        lock (sync)
        {
            if (playbackId == null) return;
            if (message.Kind == "audio-closed")
                error = new InvalidOperationException(UiText.Get("playback.browser.closed"));
            else if (message.Kind == "audio-state" && message.RequestId == playbackId && message.Audio is { } audio && audio.IsValid())
            {
                state = new(audio.Position, audio.Duration, audio.Playing, audio.Buffering, audio.Ended)
                    { BufferedStart = audio.BufferedStart, BufferedEnd = audio.BufferedEnd,
                      NormalizationGainDb = audio.NormalizationGainDb };
                if (audio.Error != null) error = PlaybackError(audio.Error);
            }
        }
    }

    private static InvalidOperationException PlaybackError(string code) => new(code switch
    {
        "license" or "expired" => UiText.Get("drm.browser.licenseEnded"),
        "unsupported" => UiText.Get("drm.widevine.browserInitFailed"),
        "network" => UiText.Get("drm.stream.loadFailed"),
        "autoplay" => UiText.Get("browser.windows.audioDenied"),
        "playlist" => UiText.Get("drm.playlist.unsupported"),
        _ => UiText.Get("audio.browser.decodeFailed")
    });

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">The requested position is not finite</exception>
    public Task SeekAsync(double seconds, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        lock (sync)
            return playbackId is { } id && browser is { } connected
                ? SendAsync(connected, new("seek", id, Position: Math.Clamp(seconds, 0, Math.Max(0, state.Duration - .01))), cancellationToken)
                : native.SeekAsync(seconds, cancellationToken);
    }

    /// <inheritdoc/>
    public void Pause(bool paused)
    {
        lock (sync)
        {
            if (playbackId is { } id && browser is { } connected)
            {
                if (paused) state = state with { Playing = false, Buffering = false };
                Queue(connected, new("pause", id, Paused: paused));
            }
            else native.Pause(paused);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">The supplied percentage is not finite</exception>
    public void Volume(double percent)
    {
        if (!double.IsFinite(percent)) throw new ArgumentOutOfRangeException(nameof(percent));
        lock (sync)
        {
            volume = Math.Clamp(percent, 0, 200);
            native.Volume(volume);
            if (playbackId is { } id && browser is { } connected) Queue(connected, new("volume", id, Volume: volume));
        }
    }

    /// <inheritdoc/>
    public AudioState Poll()
    {
        lock (sync)
        {
            if (playbackId == null) return native.Poll();
            if (error != null) throw error;
            var ended = state.Ended && !endedReported;
            endedReported |= state.Ended;
            return state with { Ended = ended };
        }
    }

    /// <inheritdoc/>
    public void Stop()
    {
        ClearBrowser();
        native.Stop();
    }
    /// <inheritdoc/>
    public Task StopAsync()
    {
        ClearBrowser();
        lock (sync) return Task.WhenAll(native.StopAsync(), stopping);
    }

    private void ClearBrowser()
    {
        lock (sync)
        {
            // Cancel can resume StartBrowserAsync inline. Detach first so a
            // track change never looks like a timeout or queues a second stop.
            var pending = preparing;
            preparing = null;
            var connected = browser;
            var id = playbackId;
            browser = null; playbackId = null; error = null; endedReported = false;
            state = new(0, 0, false, false, false);
            connected?.Changed -= Received;
            pending?.Cancel();
            if (connected != null && id != null) stopping = Queue(connected, new("stop", id));
        }
    }

    private Task Queue(IBrowserAudioSession connected, BrowserAudioCommand command)
    {
        controls.RemoveAll(task => task.IsCompleted);
        var task = SendControlAsync(connected, command);
        controls.Add(task);
        return task;
    }

    private async Task SendControlAsync(IBrowserAudioSession connected, BrowserAudioCommand command)
    {
        try { await SendAsync(connected, command, CancellationToken.None); }
        catch (Exception failure)
        {
            lock (sync) if (playbackId == command.PlaybackId) error = failure;
        }
    }

    private static async Task SendAsync(IBrowserAudioSession connected, BrowserAudioCommand command, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await connected.SendAudioAsync(command, timeout.Token);
    }

    /// <inheritdoc/>
    public void Dispose() { if (disposed) return; disposed = true; Stop(); native.Dispose(); }
    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        Dispose();
        Task[] pending; lock (sync) pending = controls.ToArray();
        await Task.WhenAll(pending).ConfigureAwait(false);
        await native.DisposeAsync().ConfigureAwait(false);
    }
}
