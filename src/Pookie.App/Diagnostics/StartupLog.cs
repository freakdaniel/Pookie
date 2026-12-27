using System.Diagnostics;
using Pookie.App.Storage;
using Pookie.Logging;
using Pookie.SoundCloud;
using Serilog.Events;

namespace Pookie.App.Diagnostics;

internal static class StartupLog
{
    private sealed record Entry(string Stage, string State, long Elapsed, LogEventLevel Level = LogEventLevel.Debug,
        long? Duration = null, string? ErrorType = null, int? HttpStatus = null,
        string? ChallengeType = null, bool? Interactive = null);
    private static readonly long started = Stopwatch.GetTimestamp();
    private static readonly Lock gate = new();
    private static readonly List<Entry> earlyEvents = [];
    /// <summary>Enables startup diagnostics under the supplied application paths</summary>
    /// <param name="paths">Storage locations for this installation</param>
    public static void Initialize(AppDataPaths paths)
    {
        AppLog.Initialize(paths.Root);
        lock (gate)
        {
            foreach (var entry in earlyEvents) Emit(entry);
            earlyEvents.Clear();
        }
    }

    /// <summary>Records a named startup milestone</summary>
    /// <param name="stage">Startup phase recorded in the log</param>
    public static void Event(string stage)
    {
        var level = stage is "session.restore-unavailable" or "browser.site.blocked" or "browser.site.challenge-error"
            ? LogEventLevel.Warning : LogEventLevel.Debug;
        Write(new(stage, "event", ElapsedMilliseconds(started), level));
        if (stage == "startup.screen-ready")
            AppLog.For("Pookie").Information("Приложение готово; запуск занял {StartupDurationMs} мс", ElapsedMilliseconds(started));
    }

    /// <summary>Measures the synchronous operation under the supplied startup stage</summary>
    /// <typeparam name="T">Result type of the measured operation</typeparam>
    /// <param name="stage">Startup phase recorded in the log</param>
    /// <param name="operation">Work to execute and measure</param>
    /// <returns>Result produced by the measured operation</returns>
    public static T Run<T>(string stage, Func<T> operation)
    {
        var at = Begin(stage);
        try { var result = operation(); End(stage, at); return result; }
        catch (Exception error) { Fail(stage, at, error); throw; }
    }

    /// <summary>Measures the asynchronous operation under the supplied startup stage</summary>
    /// <typeparam name="T">Result type of the measured operation</typeparam>
    /// <param name="stage">Startup phase recorded in the log</param>
    /// <param name="operation">Work to execute and measure</param>
    /// <returns>Result produced by the measured operation</returns>
    public static async Task<T> RunAsync<T>(string stage, Func<Task<T>> operation)
    {
        var at = Begin(stage);
        try { var result = await operation().ConfigureAwait(false); End(stage, at); return result; }
        catch (Exception error) { Fail(stage, at, error); throw; }
    }

    /// <summary>Measures the asynchronous operation under the supplied startup stage</summary>
    /// <param name="stage">Startup phase recorded in the log</param>
    /// <param name="operation">Work to execute and measure</param>
    /// <returns>A task that completes with the measured operation</returns>
    public static async Task RunAsync(string stage, Func<Task> operation)
    {
        var at = Begin(stage);
        try { await operation().ConfigureAwait(false); End(stage, at); }
        catch (Exception error) { Fail(stage, at, error); throw; }
    }

    /// <summary>Reports the browser verification stage without including request data</summary>
    /// <param name="message">Browser challenge diagnostic</param>
    public static void BrowserChallenge(BrowserRequestEvent message)
    {
        if (message.Kind is not ("checking" or "blocked" or "passed" or "challenge-error")) return;
        var type = message.ChallengeType is "device_check" or "device_check_invisible_mode" or "block" or "hard_block"
            ? message.ChallengeType : "unknown";
        Write(new("browser.site." + message.Kind, "event", ElapsedMilliseconds(started),
            message.Kind is "blocked" or "challenge-error" ? LogEventLevel.Warning : LogEventLevel.Debug,
            ChallengeType: type, Interactive: message.Kind is "checking" or "blocked" ? message.Interactive : null));
    }

    private static long Begin(string stage) { Write(new(stage, "start", ElapsedMilliseconds(started))); return Stopwatch.GetTimestamp(); }
    private static void End(string stage, long at) => Write(new(stage, "end", ElapsedMilliseconds(started), Duration: ElapsedMilliseconds(at)));
    private static void Fail(string stage, long at, Exception error) => Write(new(stage,
        error is OperationCanceledException ? "cancelled" : "error", ElapsedMilliseconds(started),
        error is OperationCanceledException or SoundCloudException { StatusCode: 401 or 404 } ? LogEventLevel.Debug : LogEventLevel.Warning,
        Duration: ElapsedMilliseconds(at), ErrorType: error.GetType().Name, HttpStatus: (error as SoundCloudException)?.StatusCode));
    private static long ElapsedMilliseconds(long at) => (long)Stopwatch.GetElapsedTime(at).TotalMilliseconds;

    private static void Write(Entry entry)
    {
        lock (gate)
        {
            if (!AppLog.IsInitialized) { if (earlyEvents.Count < 256) earlyEvents.Add(entry); return; }
            Emit(entry);
        }
    }

    private static void Emit(Entry entry) => AppLog.For("Pookie.Startup").Write(entry.Level,
        "stage={Stage} state={State} elapsed_ms={ElapsedMs} duration_ms={DurationMs} error_type={ErrorType} http_status={HttpStatus} challenge_type={ChallengeType} interactive={Interactive}",
        entry.Stage, entry.State, entry.Elapsed, entry.Duration, entry.ErrorType, entry.HttpStatus, entry.ChallengeType, entry.Interactive);
}
