using Serilog;
using Serilog.Events;
using System.Globalization;
using Serilog.Formatting;
using Serilog.Formatting.Display;

namespace Pookie.Logging;

/// <summary>Independent severity thresholds for each log destination</summary>
/// <param name="ConsoleMinimum">Lowest severity printed to the console, or null to disable it</param>
/// <param name="FileMinimum">Lowest severity written to disk, or null to disable it</param>
public sealed record LoggingOptions(LogEventLevel? ConsoleMinimum = LogEventLevel.Information,
    LogEventLevel? FileMinimum = LogEventLevel.Debug);

// Shared by the application and audio library. Network/account callers log fixed
// actions and safe metadata, never sessions, query URLs, bodies or exception messages.
// Local video diagnostics explicitly retain native loader/decoder failure details.
/// <summary>Process-wide logging for the application</summary>
public static class AppLog
{
    private static readonly Lock gate = new();
    /// <summary>True while the process logger is configured</summary>
    public static bool IsInitialized { get; private set; }
    /// <summary>Resolved log directory, or null before a directory has been selected</summary>
    public static string? DirectoryPath { get; private set; }
    /// <summary>Returns a logger tagged with the supplied source category</summary>
    /// <param name="category">Log category for the event</param>
    /// <returns>Logger scoped to the requested category</returns>
    public static ILogger For(string category) => Log.ForContext("SourceContext", category);

    /// <summary>Configures the process logger once</summary>
    /// <param name="dataRoot">Application data directory</param>
    /// <param name="options">Startup preferences</param>
    public static void Initialize(string dataRoot, LoggingOptions? options = null)
    {
        lock (gate)
        {
            if (IsInitialized) return;
            var invalid = new List<string>();
            options ??= new(ReadLevel("POOKIE_LOG_CONSOLE_LEVEL", LogEventLevel.Information, invalid),
                ReadLevel("POOKIE_LOG_FILE_LEVEL", LogEventLevel.Debug, invalid));
            var configuration = new LoggerConfiguration().MinimumLevel.Verbose()
                .Enrich.WithProperty("ProcessId", Environment.ProcessId);
            if (options.ConsoleMinimum is { } console)
                configuration.WriteTo.Console(restrictedToMinimumLevel: console,
                    outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] [{SourceContext}] {Message:lj}{NewLine}",
                    standardErrorFromLevel: LogEventLevel.Warning, formatProvider: System.Globalization.CultureInfo.CurrentCulture);
            Exception? fileError = null;
            DirectoryPath = Path.GetFullPath(Environment.GetEnvironmentVariable("POOKIE_LOG_DIRECTORY") ?? Path.Combine(dataRoot, "Logs"));
            if (options.FileMinimum is { } file)
            {
                try
                {
                    Directory.CreateDirectory(DirectoryPath);
                    if (!OperatingSystem.IsWindows())
                        File.SetUnixFileMode(DirectoryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    var fileLogger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.File(new ReadableLogFormatter(), Path.Combine(DirectoryPath, "pookie-text-.log"),
                        restrictedToMinimumLevel: file, rollingInterval: RollingInterval.Day,
                        fileSizeLimitBytes: 8 * 1024 * 1024, rollOnFileSizeLimit: true,
                        retainedFileCountLimit: 14, shared: true).CreateLogger();
                    configuration.WriteTo.Sink(new BufferedFileSink(fileLogger), restrictedToMinimumLevel: file);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { fileError = error; }
            }
            Log.Logger = configuration.CreateLogger();
            IsInitialized = true;
            foreach (var setting in invalid)
                For("Pookie.Logging").Warning("Неизвестный уровень в {Setting}; используется значение по умолчанию", setting);
            if (fileError != null) Failure("Pookie.Logging", "Запись журнала в файл недоступна", fileError, LogEventLevel.Warning);
            For("Pookie").Information("Логи: {LogDirectory}; уровень консоли: {ConsoleLevel}",
                DirectoryPath, options.ConsoleMinimum?.ToString() ?? "None");
        }
    }

    /// <summary>Records failure metadata with an optional HTTP status under the supplied action name</summary>
    /// <param name="category">Log category for the event</param>
    /// <param name="action">Operation that failed</param>
    /// <param name="error">Exception raised by the operation</param>
    /// <param name="level">Severity of the failure</param>
    /// <param name="httpStatus">HTTP response status, when available</param>
    public static void Failure(string category, string action, Exception error, LogEventLevel level = LogEventLevel.Error, int? httpStatus = null)
    {
        var root = error.GetBaseException();
        // Native AOT does not retain arbitrary method metadata. Stack strings
        // remain available for diagnostics without reflecting Exception.TargetSite.
        var rootOperation = root.StackTrace?.Split('\n', 2)[0].Trim();
        httpStatus ??= root is HttpRequestException { StatusCode: { } status } ? (int)status : null;
        For(category).ForContext("ErrorType", error.GetType().Name).ForContext("HttpStatus", httpStatus)
            .ForContext("StackTrace", error.StackTrace).ForContext("RootStackTrace", root.StackTrace)
            .Write(level, "{Action}: {ErrorType}; причина {RootErrorType} ({RootOperation}); HTTP {HttpStatus}",
                action, error.GetType().Name, root.GetType().Name, rootOperation, httpStatus);
    }

    /// <summary>Flushes pending log output and releases the process logger</summary>
    public static void Shutdown()
    {
        lock (gate)
        {
            Log.CloseAndFlush();
            IsInitialized = false;
            DirectoryPath = null;
        }
    }

    // A separate filename keeps new text records out of an older process's JSON log.
    // Exception messages are intentionally omitted; Failure supplies safe stacks separately.
    private sealed class ReadableLogFormatter : ITextFormatter
    {
        private readonly MessageTemplateTextFormatter message = new(
            "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz}] [{Level:u3}] [{SourceContext}] [pid={ProcessId}] {Message:lj}{NewLine}",
            CultureInfo.InvariantCulture);

        /// <inheritdoc/>
        public void Format(LogEvent logEvent, TextWriter output)
        {
            message.Format(logEvent, output);
            var stack = Stack("StackTrace");
            var rootStack = Stack("RootStackTrace");
            WriteStack(stack);
            if (rootStack != stack) WriteStack(rootStack);

            string? Stack(string key) => logEvent.Properties.TryGetValue(key, out var value) &&
                value is ScalarValue { Value: string text } ? text : null;
            void WriteStack(string? text)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                foreach (var line in text.Split('\n')) output.WriteLine("    " + line.TrimEnd('\r'));
            }
        }
    }

    private static LogEventLevel? ReadLevel(string name, LogEventLevel fallback, List<string> invalid)
    {
        var value = Environment.GetEnvironmentVariable(name)?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(value)) return fallback;
        switch (value)
        {
            case "TRACE": case "VERBOSE": return LogEventLevel.Verbose;
            case "DEBUG": return LogEventLevel.Debug;
            case "INFO": case "INFORMATION": return LogEventLevel.Information;
            case "WARN": case "WARNING": return LogEventLevel.Warning;
            case "ERROR": return LogEventLevel.Error;
            case "FATAL": case "CRITICAL": return LogEventLevel.Fatal;
            case "NONE": case "OFF": return null;
            default: invalid.Add(name); return fallback;
        }
    }
}
