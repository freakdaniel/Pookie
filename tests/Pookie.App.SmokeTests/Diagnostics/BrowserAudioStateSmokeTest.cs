using Pookie.App.Playback;
using Pookie.App.Browser;
using Pookie.Audio;
using Pookie.SoundCloud;

namespace Pookie.App.Diagnostics;

internal static class BrowserAudioStateSmokeTest
{
    public static async Task RunAsync()
    {
        var native = new FakeNative();
        var browser = new FakeBrowser();
        await using var player = new WindowsAudioPlayer(native, () => browser);
        var source = new AudioSource("https://media.sndcdn.com/track.m3u8", AudioTransport.WidevineHls, 120)
            { LicenseAuthToken = "fixture-authorization", NormalizationGainDb = -10 };
        player.Volume(0);
        await player.PlayAsync(source);
        var first = browser.Commands.Last(c => c.Action == "start");
        Require(native.Played == null && first.Volume == 0, "Protected audio must use browser EME with configured volume.");
        Require(first.NormalizationGainDb == -10, "The waveform correction must be supplied before protected playback starts.");
        browser.State(first.PlaybackId, new(3, 120, true, false, false)
            { BufferedStart = 0, BufferedEnd = 45, NormalizationGainDb = -10 });
        Require(player.Poll().Playing && player.Poll().Position == 3, "Browser state must reach the player.");
        Require(player.Poll().BufferedEnd == 45, "The real browser buffer must reach the player.");
        Require(player.Poll().NormalizationGainDb == -10, "The fixed browser correction must reach diagnostics.");
        browser.State(first.PlaybackId, new(3, 120, true, false, false) { BufferedEnd = 121 });
        Require(player.Poll().BufferedEnd == 45, "Invalid buffer events must not alter playback.");
        await player.SeekAsync(35);
        Require(browser.Commands.Last().Action == "seek" && browser.Commands.Last().Position == 35, "Seek must target the current browser session.");
        player.Pause(true);
        Require(!player.Poll().Playing && browser.Commands.Last().Paused, "Pause must stop the displayed playing state immediately.");
        browser.State(first.PlaybackId, new(120, 120, false, false, true));
        Require(player.Poll().Ended && !player.Poll().Ended, "Track end must be delivered once.");
        await player.PlayAsync(source);
        var second = browser.Commands.Last(c => c.Action == "start");
        browser.State(first.PlaybackId, new(100, 120, true, false, true));
        Require(player.Poll().Position == 0 && !player.Poll().Ended && player.Poll().BufferedEnd == 0, "Old-track events must not alter a new track or its buffer.");
        browser.State(second.PlaybackId, new(2, 120, true, false, false));
        browser.Closed();
        var failed = false;
        try { player.Poll(); } catch (InvalidOperationException) { failed = true; }
        Require(failed, "A closed WebView must become a playback error.");
        browser.HoldStart = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = player.PlayAsync(source);
        var pendingId = browser.Commands.Last(c => c.Action == "start").PlaybackId;
        var local = new AudioSource("fixture.wav", AudioTransport.File);
        await player.PlayAsync(local);
        var cancelled = false;
        try { await pending; } catch (OperationCanceledException) { cancelled = true; }
        Require(cancelled && native.Played == local, "Switching to ordinary audio must cancel pending browser startup.");
        Require(browser.Commands.Count(c => c.Action == "stop" && c.PlaybackId == pendingId) == 1, "Cancelled startup must stop its browser element exactly once.");
        player.Stop();
        Require(!player.Poll().Playing, "Stop must clear playback state.");
        if (OperatingSystem.IsWindows()) await VerifyFallbackAsync(source, local);
        Console.WriteLine("BROWSER_AUDIO_STATE_SMOKE_OK: routing, volume, seek, pause, one-shot end, stale events, closed worker and cancelled startup; no website or CDM");
    }

    private static async Task VerifyFallbackAsync(AudioSource source, AudioSource local)
    {
        var native = new FakeNative();
        var browser = new FakeBrowser();
        var handler = new RefusedStream();
        using var http = new HttpClient(handler);
        await using var player = new WindowsPlayReadyAudioPlayer(new WindowsAudioPlayer(native, () => browser),
            http, SoundCloudWebClient.IsMediaUri, "");
        player.Volume(175);
        await player.PlayAsync(source);
        var command = browser.Commands.Single();
        Require(handler.Attempts == 1 && command.Action == "start" && command.Source == source.Location &&
            command.Authorization == source.LicenseAuthToken && command.NormalizationGainDb == -10 && command.Volume == 175,
            "PlayReady must fail first, then WebView must receive the same stream and gain.");
        browser.State(command.PlaybackId, new(5, 120, true, false, false));
        Require(player.Poll().Playing && !player.HasProtectedSession, "WebView should own playback after native failure.");
        await player.PlayAsync(local);
        Require(native.Played == local && browser.Commands.Last().Action == "stop", "Ordinary playback must stop fallback audio.");
        await player.StopAsync();
        var next = source with { Location = "https://media.sndcdn.com/next.m3u8", LicenseAuthToken = "next-token" };
        await player.PlayAsync(next);
        var nextCommand = browser.Commands.Last();
        Require(handler.Attempts == 1 && nextCommand.Action == "start" && nextCommand.Source == next.Location &&
            nextCommand.Authorization == next.LicenseAuthToken && nextCommand.PlaybackId != command.PlaybackId,
            "The next protected track must go straight to WebView even after ordinary playback and stop.");
        await player.StopAsync();

        var freshBrowser = new FakeBrowser();
        await using var restarted = new WindowsPlayReadyAudioPlayer(new WindowsAudioPlayer(new FakeNative(), () => freshBrowser),
            http, SoundCloudWebClient.IsMediaUri, "");
        handler.Block = true;
        using var cancellation = new CancellationTokenSource();
        var loading = restarted.PlayAsync(source, cancellation.Token);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        try { await loading; throw new InvalidOperationException("Cancelled PlayReady startup completed."); }
        catch (OperationCanceledException) { }
        Require(handler.Attempts == 2 && freshBrowser.Commands.Count == 0,
            "A fresh player must try PlayReady again. Cancelling that start must not start WebView.");
        handler.Block = false;
        await restarted.PlayAsync(next);
        Require(handler.Attempts == 3 && freshBrowser.Commands.Single().Action == "start",
            "Cancelling a native start must leave PlayReady enabled for the next track.");
    }

    private sealed class RefusedStream : HttpMessageHandler
    {
        internal int Attempts;
        internal bool Block;
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Attempts++;
            if (Block)
            {
                Started.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
            return new(System.Net.HttpStatusCode.Forbidden);
        }
    }

    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

    private sealed class FakeBrowser : IBrowserAudioSession
    {
        public event Action<BrowserRequestEvent>? Changed;
        public readonly List<BrowserAudioCommand> Commands = [];
        public TaskCompletionSource? HoldStart;
        public async Task<BrowserRequestEvent> SendAudioAsync(BrowserAudioCommand command, CancellationToken token = default)
        {
            Commands.Add(command);
            if (command.Action == "start" && HoldStart != null) await HoldStart.Task.WaitAsync(token);
            return new("complete", Status: 200);
        }
        public void State(string id, BrowserAudioState state) => Changed?.Invoke(new("audio-state", id, 200, Audio: state));
        public void Closed() => Changed?.Invoke(new("audio-closed"));
    }

    private sealed class FakeNative : IAudioPlayer
    {
        public AudioSource? Played;
        public Task PlayAsync(AudioSource source, CancellationToken cancellationToken = default) { Played = source; return Task.CompletedTask; }
        public Task SeekAsync(double seconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public AudioState Poll() => new(0, Played?.Duration ?? 0, Played != null, false, false);
        public void Stop() => Played = null;
        public void Pause(bool paused) => _ = paused;
        public void Volume(double percent) => _ = percent;
        public void Dispose() => Stop();
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
