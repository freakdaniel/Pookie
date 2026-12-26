using Pookie.App.Browser;
using Pookie.App.Hosting;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    // Browser probes need the same native parent, UI thread and dispatcher as normal sign-in.
    internal static async Task RunBrowserProbeAsync(Func<MainWindow, Task> probe)
    {
        Task? running = null;
        await AppHost.RunAsync(new()
        {
            RequireWidevineSetup = false, Preview = true, RequireSignIn = true, SkipSessionRestore = true,
            IsolatedData = true, SilentAudio = true, AudioEnabled = false, DiscordPresence = false, SystemMediaSession = false
        }, host => host.Window.Loaded += () => running = RunAsync(host));
        if (running?.IsCompleted != true) throw new InvalidOperationException("The browser probe window closed early.");
        await running;

        async Task RunAsync(MainWindow host)
        {
            try
            {
                using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                while (host._startupView.Splash.IsVisible) await host.WaitForLoginFrameAsync().WaitAsync(startup.Token);
                await probe(host);
            }
            finally { host.Window.Close(); }
        }
    }

    internal NativeBrowserSession CreateLiveProbeSession(WebSession account, string? profilePath = null)
    {
        var session = new NativeBrowserSession(Window, account, profilePath: profilePath);
        // Live probes can encounter an interactive website check. Present it through
        // the normal modal in the isolated host, without writing the user's vault.
        _account.AttachBrowser(session, useNativeHttp: false);
        return session;
    }

    internal async Task<WebSession> ProbeLoginAsync(CancellationToken token, string? fixture = null, string? profile = null, bool openPopup = false)
    {
        using var login = CancellationTokenSource.CreateLinkedTokenSource(token, _runtime.Lifetime.Token);
        _account.LoginRequest = login;
        try
        {
            var pending = _account.AuthorizeEmbeddedAsync(login.Token, fixture, profile);
            if (openPopup) await _account.EmbeddedLogin!.OpenFixturePopupForVerificationAsync(login.Token);
            return (WebSession)await pending;
        }
        finally { _account.LoginRequest = null; }
    }

    internal async Task<WebSession?> ProbeRestoreAsync(CancellationToken token, string? fixture = null, string? profile = null)
    {
        profile ??= BrowserProfile.DefaultPath();
        if (!Directory.Exists(profile)) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var view = new EmbeddedLoginView(profile, fixture);
        try
        {
            await view.PrepareAsync(Window, new(0, 0, 900, 700), timeout.Token);
            return (WebSession)await view.Completion.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        finally { await view.StopAsync(); }
    }
}
