using System.Text.Json;
using Aprillz.MewUI;
using Pookie.App.Auth;
using Pookie.App.Browser;
using Pookie.App.Diagnostics;
using Pookie.App.Storage;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App.Hosting;

internal sealed record StartupBindings(Func<Task>? PrepareRuntime, Func<Task> HideSplashAsync, Func<Task> DemoAsync,
    Func<Task> RejectSessionAsync, Func<Task> LoginAsync, Func<bool> SignedIn, Func<bool> HasUser,
    Action RefreshSocial, Action Initialized, Action Resume, Func<WebSession, NativeBrowserSession> CreateBrowser,
    Action<NativeBrowserSession> Attach, Action<NativeBrowserSession> Persist, Action<SoundCloudUser> SetProfile,
    Action<string> LoginError, ObservableValue<string> Status, ObservableValue<string> AudioStatus);

/// <summary>Orders runtime preparation, session restoration, splash dismissal and optional sign-in.</summary>
internal sealed class ApplicationStartup(AppRunOptions options, AppDataPaths dataPaths, SoundCloudWebClient api,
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
        catch (SoundCloudException error) when (error.SessionRejected)
        {
            await ui.RejectSessionAsync();
        }
        finally
        {
            await StartupLog.RunAsync("startup.splash-hide", ui.HideSplashAsync);
            StartupLog.Event("startup.screen-ready");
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
                saved = await sessions.LoadAsync(() => SessionVault.Open(dataPaths));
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
                    var restoredProfile = await StartupLog.RunAsync("session.profile-verify", () => sessions.RestoreProfileAsync(connected, token));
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
}
