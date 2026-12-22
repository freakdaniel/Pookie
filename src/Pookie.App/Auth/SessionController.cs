using Pookie.App.Browser;
using Pookie.App.Diagnostics;
using Pookie.App.Storage;
using Pookie.Localization;
using Pookie.Logging;
using Pookie.SoundCloud;
using Serilog.Events;

namespace Pookie.App.Auth;

/// <summary>Owns the active website session, HTTP transport and serialized credential store access.</summary>
internal sealed class SessionController(SoundCloudWebClient api, HttpClient http, CancellationToken lifetime) : IDisposable
{
    private readonly SemaphoreSlim writes = new(1, 1);
    private ISessionVault? vault;
    private SoundCloudHttpTransport? native;
    private volatile bool disposed;
    private Task closing = Task.CompletedTask;
    internal NativeBrowserSession? Browser { get; private set; }
    internal Action<BrowserRequestEvent>? NotificationHandler { get; private set; }
    internal Task Closing => closing;

    internal async Task<WebSession?> LoadAsync(Func<ISessionVault> open)
    {
        await writes.WaitAsync(lifetime);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            vault ??= StartupLog.Run("session.vault-open", open);
            return await StartupLog.RunAsync("session.vault-read", () => Task.Run(vault.Load, lifetime));
        }
        finally { ReleaseVault(); }
    }

    internal async Task<bool> PersistAsync(NativeBrowserSession connected, long? userId, CancellationToken token)
    {
        await writes.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested();
            var account = connected.Account;
            if (disposed || Browser != connected || userId == null || account.VerifiedUserId != userId) return false;
            api.Session = account;
            if (vault == null) return false;
            await Task.Run(() => vault.Save(account), token);
            return true;
        }
        catch (InvalidOperationException error)
        {
            AppLog.Failure("Pookie.Session", "Сессия не сохранена в хранилище", error, LogEventLevel.Warning);
            return false;
        }
        finally { ReleaseVault(); }
    }

    internal async Task ForgetAsync(AppDataPaths paths)
    {
        await BrowserProfile.ClearAsync(paths, lifetime);
        if (disposed || vault == null) return;
        await writes.WaitAsync(lifetime);
        try { await Task.Run(vault.Delete, lifetime); }
        finally { ReleaseVault(); }
    }

    internal static async Task<SoundCloudUser> VerifyLoginAsync(NativeBrowserSession connected, CancellationToken token)
    {
        try
        {
            var profile = await connected.GetMeAsync(token);
            token.ThrowIfCancellationRequested();
            return profile;
        }
        catch { await connected.DisposeAsync(); throw; }
    }

    internal async Task<SoundCloudUser> RestoreProfileAsync(NativeBrowserSession connected, CancellationToken token)
    {
        if (native == null) return await connected.GetMeAsync(token);
        SoundCloudUser user;
        try { user = await api.GetMeAsync(token); }
        catch (SoundCloudException error) when (error.StatusCode == 401 && !error.SessionRejected)
        {
            // The signed-in website can refresh an expired access token.
            return await connected.GetMeAsync(token);
        }
        var account = connected.Account;
        if (user.Id is not (> 0 and <= 9007199254740991) || account.VerifiedUserId is { } expected && expected != user.Id)
            throw new SoundCloudException(UiText.Get("auth.session.restoreUnconfirmed"), 401);
        if (account.VerifiedUserId == null) connected.UpdateAccount(account with { VerifiedUserId = user.Id });
        return user;
    }

    internal void Attach(NativeBrowserSession connected, bool useNativeHttp, Action<Action> dispatch,
        Action<NativeBrowserSession> persist, Action<BrowserRequestEvent> notify)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Browser != null) Disconnect();
        Browser = connected;
        api.Session = connected.Account;

        // Both the native transport and WebView may enqueue a callback before being replaced.
        void Post(Action action)
        {
            if (disposed || Browser != connected) return;
            dispatch(() =>
            {
                if (!disposed && Browser == connected) action();
            });
        }
        if (useNativeHttp)
        {
            native = new(http, () => connected.Account, connected);
            native.Observed += NativeRequestLog.Attempt;
            native.RecoveryObserved += NativeRequestLog.Recovery;
            native.SessionChanged += () => Post(() => persist(connected));
            api.Transport = native;
        }
        else api.Transport = connected;
        NotificationHandler = message =>
        {
            if (message.Kind is "session" or "protection-session") Post(() => persist(connected));
            else if (message.Kind is "blocked" or "checking" or "passed" or "challenge-error")
                Post(() => notify(message));
        };
        connected.Changed += NotificationHandler;
    }

    internal Task Disconnect()
    {
        var previous = Browser;
        Browser = null;
        api.Transport = null;
        api.Session = null;
        if (native != null)
        {
            native.Observed -= NativeRequestLog.Attempt;
            native.RecoveryObserved -= NativeRequestLog.Recovery;
            native.Dispose();
            native = null;
        }
        if (previous == null) return closing;
        previous.Changed -= NotificationHandler;
        NotificationHandler = null;
        previous.Dispose();
        var finished = previous.DisposeAsync().AsTask();
        closing = Task.WhenAll(closing, finished);
        return finished;
    }

    /// <summary>Detaches all callbacks before initiating browser shutdown.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Disconnect();
        // Let the last outstanding native credential operation release its own resources.
        if (writes.Wait(0)) ReleaseVault();
    }

    private void ReleaseVault()
    {
        try
        {
            if (disposed)
            {
                vault?.Dispose();
                vault = null;
            }
        }
        finally { writes.Release(); }
    }
}
