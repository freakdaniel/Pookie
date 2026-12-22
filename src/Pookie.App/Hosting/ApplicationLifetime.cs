using Pookie.App.Diagnostics;
using Pookie.App.Storage;
using Pookie.Logging;
using Serilog.Events;

namespace Pookie.App.Hosting;

/// <summary>Coordinates window teardown, worker cancellation and the final drain of persistent and native resources.</summary>
internal sealed class ApplicationLifetime
{
    private readonly bool isolated;
    private readonly List<string> demoFiles = [];
    private int stopped;
    private Task? finishing;
    internal bool Stopped => Volatile.Read(ref stopped) != 0;
    internal CancellationTokenSource Cancellation { get; } = new();
    internal AppDataPaths Paths { get; }

    internal ApplicationLifetime(bool isolated)
    {
        this.isolated = isolated;
        Paths = new AppDataPaths(isolated ? Path.Combine(Path.GetTempPath(), "pookie-ui-" + Guid.NewGuid().ToString("N")) : null);
    }

    internal void InitializeRuntime()
    {
        StartupLog.Initialize(Paths);
        // Reuse the previous session's JIT profile when opening the first
        // pages. The runtime compiles methods in the background. Isolated
        // previews have no subsequent launch that can reuse this file.
        if (!isolated && System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported &&
            Environment.ProcessorCount > 1)
        {
            System.Runtime.ProfileOptimization.SetProfileRoot(Paths.Cache);
            System.Runtime.ProfileOptimization.StartProfile("Pookie.jitprofile");
        }
        StartupLog.Event("session.profile.web");
        StartupLog.Event(OperatingSystem.IsWindows() ? "platform.browser.webview2-embedded" :
            OperatingSystem.IsLinux() ? "platform.browser.webkit-embedded" : "platform.browser.wkwebview-embedded");
    }

    internal void TrackDemoFile(string path) => demoFiles.Add(path);

    internal static async Task DeferCloseAsync(Func<Task> beforeClose, Action complete)
    {
        try { await beforeClose(); }
        finally { complete(); }
    }

    internal void Stop(Action releaseWindow, Action releaseServices)
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0) return;
        try { releaseWindow(); }
        finally
        {
            try { Cancellation.Cancel(); }
            finally { releaseServices(); }
        }
    }

    internal Task FinishAsync(Action releaseNative, params Func<Task>[] drains) =>
        finishing ??= DrainAsync(releaseNative, drains);

    private async Task DrainAsync(Action releaseNative, Func<Task>[] drains)
    {
        // Start all drains even if one of the factories fails synchronously.
        static Task Begin(Func<Task> drain)
        {
            try { return drain(); }
            catch (Exception error) { return Task.FromException(error); }
        }

        try { await Task.WhenAll(drains.Select(Begin)).ConfigureAwait(false); }
        finally
        {
            releaseNative();
            foreach (var file in demoFiles)
                try { File.Delete(file); }
                catch (IOException error) { AppLog.Failure("Pookie.Storage", "Не удалось удалить временное аудио", error, LogEventLevel.Debug); }
        }
    }

    internal void CleanupIsolatedData()
    {
        if (isolated)
            try { Directory.Delete(Paths.Root, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { AppLog.Failure("Pookie.Storage", "Не удалось удалить временные данные", error, LogEventLevel.Debug); }
    }
}
