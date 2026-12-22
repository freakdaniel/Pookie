using Pookie.App.Auth;
using Pookie.App.Browser;
using Pookie.App.Hosting;
using Pookie.App.Playback;
using Pookie.App.Storage;
using Pookie.Audio;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    internal static async Task VerifyProtectedAudioAsync(string[] urls, bool direct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("This check uses Media Foundation.");
        if (!urls.All(SoundCloudWebClient.IsSoundCloudUrl)) throw new ArgumentException("Expected SoundCloud track URLs.");
        using var vault = SessionVault.Open(new AppDataPaths());
        var account = vault.Load() ?? throw new InvalidOperationException("No saved SoundCloud session for the playback check.");
        Task? verification = null;
        await AppHost.RunAsync(new()
        {
            RequireSignIn = direct, SkipSessionRestore = !direct, SilentAudio = true,
            DiscordPresence = false, SystemMediaSession = false, IsolatedData = true
        }, window =>
        {
            if (direct)
            {
                using var isolatedVault = SessionVault.Open(window._runtime.DataPaths);
                isolatedVault.Save(account);
            }
            window.Window.Loaded += () => verification = window.VerifyProtectedAudioAsync(urls, account, direct);
        });
        await (verification ?? throw new InvalidOperationException("The playback check did not start."));
    }

    private async Task VerifyProtectedAudioAsync(string[] urls, WebSession account, bool direct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_runtime.Lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            NativeBrowserSession connected;
            EmbeddedWebWorker worker;
            if (direct)
            {
                while (_startupView.Splash.IsVisible) await WaitForLoginFrameAsync().WaitAsync(timeout.Token);
                if (!_identity.SignedIn.Value || _runtime.Api.Transport is not SoundCloudHttpTransport || _identity.BrowserSession is not { Embedded: { } embedded })
                    throw new InvalidOperationException("Pookie did not restore the saved account through native HTTP.");
                connected = _identity.BrowserSession;
                worker = embedded;
                if (worker.DiagnosticInstance != "uninitialized")
                    throw new InvalidOperationException("WebView2 started while restoring the saved session.");
            }
            else
            {
                var profile = Path.Combine(_runtime.DataPaths.Browser, "ProtectedAudioProbe");
                connected = new(account, profilePath: profile);
                worker = new(Window, account, profilePath: profile);
                connected.UseEmbedded(worker);
                _account.AttachBrowser(connected, useNativeHttp: false);
                _identity.SignedIn.Value = true;
            }
            var browserAudioEvents = 0;
            string? stage = null;
            connected.Changed += message =>
            {
                if (message.Audio is not { } audio) return;
                Interlocked.Increment(ref browserAudioEvents);
                if (audio.Stage != stage || audio.Error != null)
                    Console.WriteLine($"WEBVIEW_AUDIO: stage={audio.Stage} error={audio.Error} media={audio.MediaError} license={audio.LicenseHttpStatus}");
                stage = audio.Stage;
            };
            _options.Preferences = _options.Preferences with { SendPlaybackHistory = false };
            var audioPlayer = _playbackState.AudioPlayer as WindowsPlayReadyAudioPlayer ?? throw new InvalidOperationException("Pookie is not using its native Windows player.");
            audioPlayer.Volume(0);
            var uiThread = Environment.CurrentManagedThreadId;
            foreach (var url in urls)
            {
                var track = await _runtime.Api.ResolveAsync(url, timeout.Token);
                if (!direct && browserAudioEvents == 0)
                {
#if WINDOWS
                    if (worker.View.WebViewWasShown) throw new InvalidOperationException("WebView2 was shown while resolving the track.");
#endif
                    await worker.ResetAsync(); // Start playback with a cold API worker.
                }
                var previousEvents = Volatile.Read(ref browserAudioEvents);
                _queue.SetQueue(track);
                await _playback.PlayAsync(track).WaitAsync(timeout.Token);
                await WaitForStateAsync(state => state is { Playing: true, Position: >= .5 });
                var playReady = audioPlayer.HasProtectedSession;
                if (!playReady && Volatile.Read(ref browserAudioEvents) == previousEvents)
                    throw new InvalidOperationException("No protected player became active.");

                audioPlayer.Pause(true);
                await WaitForStateAsync(state => !state.Playing && !state.Buffering);
                var target = audioPlayer.Poll().Duration * .7;
                await audioPlayer.SeekAsync(target, timeout.Token);
                await WaitForStateAsync(state => !state.Playing && Math.Abs(state.Position - target) <= 1);
                audioPlayer.Pause(false);
                await WaitForStateAsync(state => state.Playing && state.Position >= target + .3 && state.BufferedEnd > state.Position);
                await audioPlayer.SeekAsync(5, timeout.Token);
                await WaitForStateAsync(state => state.Playing && state.Position is > 5.2 and < 8);
                if (playReady && previousEvents == 0 && Volatile.Read(ref browserAudioEvents) != 0)
                    throw new InvalidOperationException("The browser handled audio during native playback.");
                if (direct && playReady && previousEvents == 0)
                {
                    if (worker.DiagnosticInstance != "uninitialized")
                        throw new InvalidOperationException("WebView2 started during protected playback.");
                }
#if WINDOWS
                else if (worker.View.WebViewWasShown) throw new InvalidOperationException("WebView2 was shown during protected playback.");
#endif
                var backend = playReady ? "NATIVE_PLAYREADY" : "WEBVIEW_FALLBACK";
                Console.WriteLine($"{backend}_UI_OK: track {track.Id}; process {Environment.ProcessId}, UI thread {uiThread}; buffering, paused forward seek and backward seek");
            }
            await audioPlayer.StopAsync();
            if (audioPlayer.HasProtectedSession || audioPlayer.Poll().Playing)
                throw new InvalidOperationException("PlayReady did not stop.");

            async Task WaitForStateAsync(Func<AudioState, bool> condition)
            {
                using var samples = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
                while (!condition(audioPlayer.Poll()))
                {
                    if (!_playbackState.AudioReady && !_playbackState.AudioPreparing) throw new InvalidOperationException("Protected playback stopped during verification.");
                    await samples.WaitForNextTickAsync(timeout.Token);
                }
            }
        }
        finally { Window.Close(); }
    }
}
