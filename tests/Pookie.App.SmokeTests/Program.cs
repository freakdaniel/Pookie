using Pookie.App.Hosting;
using Pookie.App.Browser;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App;
using Pookie.App.Diagnostics;
using Pookie.Logging;
using Aprillz.MewUI.Diagnostics;
using System.Diagnostics.Tracing;
using System.Text.Json;

internal static class Program
{
    // Optional EventPipe correlation for CPU, JIT, allocation and GC traces.
    // The full timing series remains available without a tracing session.
    [EventSource(Name = "Pookie-FrameProbe")]
    private sealed class FrameProbe : EventSource
    {
        internal static readonly FrameProbe Log = new();
        [Event(1)] public void Rendered(long frame) => WriteEvent(1, frame);
        [Event(2)] public void Presented(long frame) => WriteEvent(2, frame);
    }

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Contains("--language-ui-smoke-test")) SystemLanguage.Initialize();
        else
        {
            // Existing UI fixtures assert Russian labels and regional formats.
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
            SystemLanguage.Initialize("ru-RU");
        }
        if (Environment.GetEnvironmentVariable("POOKIE_SCROLL_PROFILE") == "1" ||
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("POOKIE_PERF_CAPTURE")))
        {
            AppContext.SetSwitch("Aprillz.MewUI.DevTools.Enabled", true);
            var profilerType = typeof(Window).Assembly.GetType("Aprillz.MewUI.Diagnostics.PerformanceProfiler", throwOnError: true)!;
            var profiler = profilerType.GetProperty("Instance")!.GetValue(null)!;
            profilerType.GetProperty("IsEnabled")!.SetValue(profiler, true);
        }
        if (BrowserChildHost.TryRun(args, out var childExitCode)) { Environment.ExitCode = childExitCode; return; }
        RunAsync(args).GetAwaiter().GetResult();
    }

    private static async Task RunAsync(string[] args)
    {
        var capture = Environment.GetEnvironmentVariable("POOKIE_PERF_CAPTURE");
        // Avoid allocating successively larger profiling arrays in the middle
        // of a scroll. No buffers are reserved in ordinary smoke runs.
        var capacity = string.IsNullOrWhiteSpace(capture) ? 0 : 8192;
        var frames = new List<FramePerformanceStats>(capacity);
        var presentations = new List<(long Timestamp, long Entered, long PauseStart, long PauseEnd)>(capacity);
#if WINDOWS
        var submissions = new List<(long Ready, long Submitted)>(capacity);
#endif
        var resources = new List<(long Header, long Emoji, long Icons)>(capacity);
        long lastFrame = -1;
        try
        {
            if (OperatingSystem.IsLinux() && args is ["--linux-display-info"])
            {
                var monitor = await Pookie.App.Platform.LinuxDisplay.ReadAsync(new Rect(0, 0, 1, 1));
                Console.WriteLine($"DISPLAY_INFO desktop_px={monitor.Desktop} output_px={monitor.Output}");
                return;
            }
            if (args.Contains("--chat-video-smoke-test")) { await ChatVideoSmokeTest.RunAsync(); return; }
            if (args.Length == 2 && args[0] == "--session-vault-child")
            { SessionVaultSmokeTest.RunChild(args[1]); return; }
            if (await DiagnosticsRunner.TryRunAsync(args)) return;
            var searchLinksUi = args.Contains("--search-links-ui-smoke-test");
            var livePlaylistUi = args is ["--playlist-page-live-ui-probe", _];
            var chromeUi = args.Contains("--tooltips-ui-smoke-test") || args.Contains("--chrome-ui-smoke-test") || args.Contains("--expanded-glass-ui-smoke-test") ||
                args.Contains("--track-description-ui-smoke-test") || args.Contains("--track-playback-ui-smoke-test") || args.Contains("--waveform-ui-smoke-test");
            var liveUi = livePlaylistUi || args.Contains("--playlist-editor-live-ui-probe") || args.Contains("--track-page-live-ui-probe") || args.Contains("--chat-video-live-ui-probe");
            if (!searchLinksUi && !chromeUi && !liveUi && !args.Contains("--mixes-ui-smoke-test") && !args.Any(arg => arg is "--language-ui-smoke-test" or "--playback-memory-ui-smoke-test" or "--feed-ui-smoke-test" or "--user-profile-ui-smoke-test" or "--settings-ui-smoke-test" or "--chat-media-ui-smoke-test" or "--queue-continuation-ui-smoke-test" or "--menus-ui-smoke-test" or "--chat-music-ui-smoke-test" or "--chat-drawer-ui-smoke-test" or "--chat-navigation-ui-smoke-test" or "--chat-emoji-ui-smoke-test" or "--chats-ui-smoke-test" or "--memory-ui-smoke-test" or "--ui-smoke-test" or "--login-ui-smoke-test" or "--smoke-test" or "--browser-shutdown-smoke-test" or "--media-ui-smoke-test" or "--buffer-ui-smoke-test" or "--expanded-ui-smoke-test" or "--lyrics-ui-smoke-test" or "--artwork-ui-smoke-test" or "--scrolling-ui-smoke-test" or "--track-page-ui-smoke-test" or "--likes-filter-ui-smoke-test" or "--likes-edits-ui-smoke-test" or "--playlist-dialog-ui-smoke-test" or "--share-ui-smoke-test" or "--collections-ui-smoke-test" or "--comments-ui-smoke-test" or "--home-ui-smoke-test"))
                throw new ArgumentException("Укажи --ui-smoke-test, --login-ui-smoke-test или другую проверку из README.md этого проекта.");
            var loginUi = args.Contains("--login-ui-smoke-test");
            var likesEditsUi = args.Contains("--mixes-ui-smoke-test") || args.Contains("--likes-filter-ui-smoke-test") || args.Contains("--playback-memory-ui-smoke-test") || args.Contains("--feed-ui-smoke-test") || args.Contains("--user-profile-ui-smoke-test") || args.Contains("--settings-ui-smoke-test") || args.Contains("--chat-media-ui-smoke-test") || args.Contains("--queue-continuation-ui-smoke-test") || args.Contains("--chat-music-ui-smoke-test") || args.Contains("--chat-drawer-ui-smoke-test") || args.Contains("--chat-navigation-ui-smoke-test") || args.Contains("--chat-emoji-ui-smoke-test") || args.Contains("--chats-ui-smoke-test") || args.Contains("--likes-edits-ui-smoke-test") || args.Contains("--collections-ui-smoke-test") || args.Contains("--playlist-dialog-ui-smoke-test") || args.Contains("--share-ui-smoke-test") || args.Contains("--comments-ui-smoke-test") || args.Contains("--home-ui-smoke-test");
            var options = AppRunOptions.FromArgs(args) with
            {
                RequireWidevineSetup = false,
                Preview = !searchLinksUi && !liveUi && !likesEditsUi, RequireSignIn = loginUi, SkipSessionRestore = searchLinksUi || loginUi || liveUi || likesEditsUi,
                SilentAudio = true, DiscordPresence = false, SystemMediaSession = args.Contains("--media-ui-smoke-test"), IsolatedData = true
            };
            Exception? dispatcherFailure = null;
            Application.DispatcherUnhandledException += e => { dispatcherFailure ??= e.Exception; Console.Error.WriteLine(e.Exception); };
            MainWindow? testedWindow = null;
            await AppHost.RunAsync(options, window =>
            {
                if (Environment.GetEnvironmentVariable("POOKIE_PROBE_POSITION") is { Length: > 0 } position)
                {
                    if (position.Split(',') is not [var x, var y] || !int.TryParse(x, out var left) || !int.TryParse(y, out var top))
                        throw new ArgumentException("Expected POOKIE_PROBE_POSITION=x,y in desktop DIPs.");
                    window.Window.StartManualPosition(left, top);
                }
                testedWindow = window; window.ConfigureVerification(args);
                if (!string.IsNullOrWhiteSpace(capture))
                {
                    // This is the outer window frame. FrameMs alone excludes
                    // layout work already done and the last swap-chain copy.
                    long entered = 0, pauseStart = 0;
                    var hold = WindowPresentation.HoldFrame(window.Window);
                    WindowPresentation.HoldFrame(window.Window) = () =>
                    {
                        if (hold?.Invoke() == true) return true;
                        entered = System.Diagnostics.Stopwatch.GetTimestamp();
                        pauseStart = GC.GetTotalPauseDuration().Ticks;
                        return false;
                    };
                    if (FrameProbe.Log.IsEnabled())
                        window.Window.FrameRendered += () => FrameProbe.Log.Rendered(window.Window.LastFramePerformanceStats.FrameIndex);
#if WINDOWS
                    long ready = 0, submitted = 0;
                    if (Aprillz.MewUI.Platform.Win32.Win32PlatformHost.PookieSchedule is { } interval)
                    {
                        var recorded = false;
                        Aprillz.MewUI.Platform.Win32.Win32PlatformHost.PookieSchedule = (last, fps) =>
                        {
                            if (!recorded && window.Window.IsActive)
                            {
                                recorded = true;
                                Console.WriteLine($"PROBE_DISPLAY refresh={fps} dpi={window.Window.DpiScale * 96:F0}");
                            }
                            return interval(last, fps);
                        };
                    }
                    var schedule = Aprillz.MewUI.Rendering.Direct2D.Direct2DGraphicsFactory.PookieBeforePresent;
                    Aprillz.MewUI.Rendering.Direct2D.Direct2DGraphicsFactory.PookieBeforePresent = hwnd =>
                    {
                        if (hwnd != window.Window.Handle) { schedule?.Invoke(hwnd); return; }
                        ready = System.Diagnostics.Stopwatch.GetTimestamp();
                        schedule?.Invoke(hwnd);
                        submitted = System.Diagnostics.Stopwatch.GetTimestamp();
                    };
#endif
                    // This callback follows native presentation. Keep timestamps
                    // separate from RenderFrameCore timings and include the final
                    // completed frame even when no further paint is requested.
                    WindowPresentation.FramePresented(window.Window) += () =>
                    {
                        var now = System.Diagnostics.Stopwatch.GetTimestamp();
                        var frame = window.Window.LastFramePerformanceStats;
                        if (frame.IsEmpty || frame.FrameIndex == lastFrame) return;
                        if (FrameProbe.Log.IsEnabled()) FrameProbe.Log.Presented(frame.FrameIndex);
                        lastFrame = frame.FrameIndex;
                        frames.Add(frame);
                        presentations.Add((now, entered, pauseStart, GC.GetTotalPauseDuration().Ticks));
#if WINDOWS
                        submissions.Add((ready, submitted));
                        ready = submitted = 0;
#endif
                        var versions = window.CaptureVersions;
                        resources.Add((versions.Header, versions.Emoji, Icons.RasterBuildCount));
                    };
                }
            });
            if (dispatcherFailure is { } uiError) throw new InvalidOperationException("Unhandled UI exception during verification.", uiError);
            if (testedWindow?.VerificationFailure is { } verificationError) throw new InvalidOperationException("UI verification failed.", verificationError);
            if (args.Contains("--browser-shutdown-smoke-test"))
                await testedWindow!.VerifyBrowserShutdownAsync();
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Environment.ExitCode = 1;
        }
        finally
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(capture))
                {
                    File.WriteAllText(capture, JsonSerializer.Serialize(frames));
                    var first = presentations.Count == 0 ? 0 : presentations[0].Timestamp;
                    var times = presentations.Select((sample, i) => new
                    {
                        frames[i].FrameIndex,
                        HeaderVersion = resources[i].Header,
                        EmojiVersion = resources[i].Emoji,
                        IconBuilds = resources[i].Icons,
#if WINDOWS
                        SwapReadyMs = submissions[i].Ready == 0 ? (double?)null :
                            System.Diagnostics.Stopwatch.GetElapsedTime(first, submissions[i].Ready).TotalMilliseconds,
                        SwapSubmitMs = submissions[i].Submitted == 0 ? (double?)null :
                            System.Diagnostics.Stopwatch.GetElapsedTime(first, submissions[i].Submitted).TotalMilliseconds,
#endif
                        EnteredMs = System.Diagnostics.Stopwatch.GetElapsedTime(first, sample.Entered).TotalMilliseconds,
                        GcPauseMs = TimeSpan.FromTicks(sample.PauseEnd - sample.PauseStart).TotalMilliseconds,
                        PriorGcPauseMs = i == 0 ? 0 : TimeSpan.FromTicks(sample.PauseStart - presentations[i - 1].PauseEnd).TotalMilliseconds,
                        TimestampMs = System.Diagnostics.Stopwatch.GetElapsedTime(first, sample.Timestamp).TotalMilliseconds
                    });
                    File.WriteAllText(Path.ChangeExtension(capture, ".timeline.json"), JsonSerializer.Serialize(times));
                }
            }
            finally { AppLog.Shutdown(); }
        }
    }
}
