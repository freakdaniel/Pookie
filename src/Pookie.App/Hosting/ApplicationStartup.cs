using System.Text.Json;
using Aprillz.MewUI;
using Pookie.App.Auth;
using Pookie.App.Browser;
using Pookie.App.Diagnostics;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App.Hosting;

internal sealed record StartupBindings(Func<Task>? PrepareRuntime, Func<Task> HideSplashAsync, Func<Task> DemoAsync,
    Func<Task> RejectSessionAsync, Func<Task> LoginAsync, Func<bool> SignedIn, Func<bool> HasUser,
    Action RefreshSocial, Action Initialized, Action Resume, Func<WebSession, NativeBrowserSession> CreateBrowser,
    Action<NativeBrowserSession> Attach, Action<NativeBrowserSession> Persist, Action<SoundCloudUser> SetProfile,
    Action<string> LoginError, Func<TimeSpan, Task> WaitForConnectionRetryAsync,
    ObservableValue<string> Status, ObservableValue<string> AudioStatus);

/// <summary>Orders runtime preparation, session restoration, splash dismissal and optional sign-in.</summary>
internal sealed class ApplicationStartup(AppRunOptions options, Func<ISessionVault> openVault, SoundCloudWebClient api,
    SessionController sessions, StartupBindings ui, CancellationToken token)
{
    internal async Task StartAsync()
    {
        if (ui.PrepareRuntime != null)
        {
            try { await ui.PrepareRuntime(); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        }
        if (token.IsCancellationRequested) return;
        try { await StartupLog.RunAsync("startup.initialize", InitializeAsync); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (SoundCloudException error) when (error.SessionRejected)
        {
            await ui.RejectSessionAsync();
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                await StartupLog.RunAsync("startup.splash-hide", ui.HideSplashAsync);
                StartupLog.Event("startup.screen-ready");
            }
        }
        if (token.IsCancellationRequested) return;
        if (ui.SignedIn()) ui.RefreshSocial();
        ui.Initialized();
        if (options.SignInImmediately && !ui.SignedIn()) await ui.LoginAsync();
    }

    private async Task InitializeAsync()
    {
        ui.Status.Value = UiText.Get("auth.required.continue");
        if (options.SkipSessionRestore) { StartupLog.Event("session.restore-skipped"); return; }
        if (options.Preview)
        {
            await ui.DemoAsync();
            return;
        }
        try
        {
            WebSession? saved = null;
            try
            {
                saved = await sessions.LoadAsync(openVault);
            }
            catch (InvalidOperationException) { StartupLog.Event("session.restore-unavailable"); }

            StartupLog.Event(saved == null ? "session.not-found" : "session.found");
            if (saved != null)
            {
                api.Session = saved;
                var connected = ui.CreateBrowser(saved);
                try
                {
                    ui.Attach(connected);
                    var restoredProfile = await RestoreWhenConnectedAsync(connected);
                    token.ThrowIfCancellationRequested();
                    api.Session = connected.Account;
                    ui.SetProfile(restoredProfile);
                    ui.Persist(connected);
                }
                catch (SoundCloudException error)
                {
                    await sessions.Disconnect();
                    ui.Status.Value = error.StatusCode switch
                    {
                        401 => UiText.Get("auth.session.restoreSignInRequired"),
                        403 or 429 => UiText.Get("auth.access.restricted"),
                        _ => UiText.Get("auth.session.verifyFailed")
                    };
                    ui.LoginError(ui.Status.Value);
                }
            }
        }
        catch (Exception error) when (error is InvalidOperationException or JsonException)
        {
            StartupLog.Event("session.restore-unavailable");
            ui.AudioStatus.Value += UiText.Get("auth.session.memoryOnlySuffix");
        }
        if (!token.IsCancellationRequested && ui.HasUser()) ui.Resume();
    }

    private async Task<SoundCloudUser> RestoreWhenConnectedAsync(NativeBrowserSession connected)
    {
        // The authenticated /me request checks the actual SoundCloud route, including the user's proxy.
        // Retrying only this read preserves the attached browser and any session refresh in progress.
        var delaySeconds = 5;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return await StartupLog.RunAsync("session.profile-verify", () => sessions.RestoreProfileAsync(connected, token));
            }
            catch (Exception error) when (!token.IsCancellationRequested && IsTemporaryFailure(error))
            {
                await ui.WaitForConnectionRetryAsync(TimeSpan.FromSeconds(delaySeconds));
                delaySeconds = Math.Min(30, delaySeconds * 2);
            }
        }
    }

    private static bool IsTemporaryFailure(Exception error) => error switch
    {
        HttpRequestException http => http.StatusCode == null || IsTemporaryStatus((int)http.StatusCode),
        SoundCloudException service => !service.SessionRejected && !service.RequiresBrowserVerification &&
            service.ChallengeKind == null && IsTemporaryStatus(service.StatusCode),
        OperationCanceledException or TimeoutException or IOException or System.Net.Sockets.SocketException => true,
        _ => false
    };

    private static bool IsTemporaryStatus(int status) => status is 0 or 408 or >= 500 and < 600;
}
