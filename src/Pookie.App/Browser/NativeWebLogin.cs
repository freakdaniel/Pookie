using Pookie.Localization;
using Pookie.App.Diagnostics;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Pookie.SoundCloud;
using Pookie.Logging;

namespace Pookie.App.Browser;

internal static class NativeWebLogin
{
    /// <summary>Opens the login flow and waits for a verified website session.</summary>
    public static async Task<WebSession> ConnectAsync(CancellationToken token, string? fixtureUri = null, string? profilePath = null, bool resetSession = false)
    {
        token.ThrowIfCancellationRequested();
        using var profile = BrowserProfile.Open(fixtureUri, profilePath);
        if (resetSession) await profile.ResetAsync(token);
        return await RunProcessAsync(profile.Path, fixtureUri, hidden: false, token);
    }

    /// <summary>Attempts to reuse a saved browser session without a fresh interactive login.</summary>
    public static async Task<WebSession?> TryRestoreAsync(CancellationToken token, string? fixtureUri = null, string? profilePath = null)
    {
        var path = profilePath ?? BrowserProfile.DefaultPath();
        if (!Directory.Exists(path)) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var profile = BrowserProfile.Open(fixtureUri, path);
            return await RunProcessAsync(profile.Path, fixtureUri, hidden: true, timeout.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static async Task<WebSession> RunProcessAsync(string profilePath, string? fixtureUri, bool hidden, CancellationToken token)
    {
        using var pipe = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException(UiText.Get("startup.executableMissing")))
        { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileNameWithoutExtension(start.FileName) == "dotnet")
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, typeof(NativeWebLogin).Assembly.GetName().Name + ".dll"));
        start.ArgumentList.Add("--web-login");
        start.ArgumentList.Add(pipe.GetClientHandleAsString());
        start.ArgumentList.Add("--login-profile");
        start.ArgumentList.Add(profilePath);
        if (fixtureUri != null) { start.ArgumentList.Add("--login-fixture"); start.ArgumentList.Add(fixtureUri); }
        if (hidden) start.ArgumentList.Add("--restore-session");
        StartupLog.EnsureInitialized();
        AppLog.ConfigureChild(start);
        using var child = Process.Start(start) ?? throw new InvalidOperationException(UiText.Get("auth.window.startFailed"));
        pipe.DisposeLocalCopyOfClientHandle();
        // Drain browser-engine diagnostics without exposing login headers/cookies in application logs.
        var stdout = DrainAsync(child.StandardOutput, fixtureUri != null);
        var stderr = DrainAsync(child.StandardError, fixtureUri != null);
        try
        {
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
            var buffer = new char[10001];
            var count = 0;
            while (count < buffer.Length)
            {
                var read = await reader.ReadAsync(buffer.AsMemory(count, buffer.Length - count), token);
                if (read == 0) break;
                count += read;
            }
            token.ThrowIfCancellationRequested();
            if (count == 0)
            {
                await child.WaitForExitAsync(token);
                if (fixtureUri != null) Console.Error.WriteLine($"LOGIN_CHILD_EXIT: {child.ExitCode}");
                throw new InvalidOperationException(child.ExitCode == 2
                    ? UiText.Get("auth.window.runtimeMissing")
                    : child.ExitCode == 3 ? UiText.Get("auth.session.handoffFailed")
                    : child.ExitCode == 1 ? UiText.Get("auth.window.canceled")
                    : UiText.Get("auth.window.crashed"));
            }
            if (count == buffer.Length) throw new InvalidOperationException(UiText.Get("auth.window.invalidResponse"));
            var session = JsonSerializer.Deserialize(new string(buffer, 0, count), SoundCloudJson.Default.WebSession);
            if (session == null || !session.IsValid()) throw new InvalidOperationException(UiText.Get("auth.window.invalidResponse"));
            return session;
        }
        finally
        {
            if (!child.HasExited && !token.IsCancellationRequested)
                try { await child.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(3), token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (TimeoutException) { StartupLog.Event("browser.login-exit-timeout"); }
            if (!child.HasExited) child.Kill(entireProcessTree: true);
            // Reap the child even if login was cancelled.
            await child.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(stdout, stderr);
        }
    }

    /// <summary>Runs login in a child browser host for the specified profile.</summary>
    public static int RunChild(string handle, string profilePath, string? fixtureUri, bool hidden = false)
    {
        AppLog.Initialize(Pookie.App.Storage.AppDataPaths.DefaultRoot(), worker: true);
        try
        {
            using var pipe = new AnonymousPipeClientStream(PipeDirection.Out, handle);
            void Connected(WebSession session)
            {
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true);
                writer.Write(JsonSerializer.Serialize(session, SoundCloudJson.Default.WebSession));
            }
#if POOKIE_NATIVE_AOT
            if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Native AOT uses the in-window browser; standalone InfiniFrame diagnostic workers require the managed build.");
            var connected = WebKitLoginWindow.Run(Connected, profilePath, fixtureUri, hidden);
#else
            var useWebKit = OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("POOKIE_LOGIN_ENGINE") != "infiniframe";
            var connected = useWebKit ? WebKitLoginWindow.Run(Connected, profilePath, fixtureUri, hidden) : InfiniFrameLoginWindow.Run(Connected, profilePath, fixtureUri, hidden);
#endif
            return connected ? 0 : 1;
        }
#if !POOKIE_NATIVE_AOT
        catch (InfiniFrameLoginWindow.BridgeException error)
        {
            AppLog.Failure("Pookie.Login", "Ошибка обмена с окном входа", error);
            return 3;
        }
#endif
        catch (Exception error)
        {
            AppLog.Failure("Pookie.Login", "Не удалось открыть окно входа", error);
            return 2;
        }
    }

    private static async Task DrainAsync(StreamReader reader, bool fixtureDiagnostics)
    {
        var buffer = new char[2048];
        int count;
        while ((count = await reader.ReadAsync(buffer)) != 0)
        {
            if (fixtureDiagnostics) Console.Error.Write(new string(buffer, 0, count));
        }
    }
}
