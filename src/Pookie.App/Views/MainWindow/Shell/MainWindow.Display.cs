using Aprillz.MewUI;
using Pookie.App.Platform;
using Pookie.Logging;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly DebouncedAction displayRefresh;
    private MonitorPixels monitorPixels;
    private DisplayMetrics? lastDisplay;
    private int displayGeneration;

    // Always use the current target DPI, including during a cross-monitor move.
    // Output mode discovery is asynchronous and never feeds back into layout.
    private DisplayMetrics Display => new(Window.ClientSize, Window.DpiScale, monitorPixels);

    private void ObserveDisplayChange(NativeMessageEventArgs args)
    {
        // Moving between two equally scaled monitors need not raise DpiChanged.
#if !POOKIE_LINUX && !POOKIE_MACOS
        if (args is Win32NativeMessageEventArgs { Msg: 0x0003 or 0x007E }) // WM_MOVE / WM_DISPLAYCHANGE
            displayRefresh.Schedule();
#endif
#if !POOKIE_WINDOWS && !POOKIE_MACOS
        if (args is X11NativeMessageEventArgs { EventType: 22 }) // ConfigureNotify
            displayRefresh.Schedule();
#endif
    }

    private async Task RefreshDisplayAsync()
    {
        if (disposed || Window.Handle == 0) return;
        var generation = ++displayGeneration;
        try
        {
            var monitor = await MonitorPixels.ReadAsync(Window);
            if (disposed || generation != displayGeneration) return;
            monitorPixels = monitor;
            var metrics = Display;
            if (metrics == lastDisplay) return;
            lastDisplay = metrics;
            AppLog.For("Pookie.Display").Information("Параметры экрана {Display}", metrics.ToString());
        }
        catch (Exception error)
        {
            AppLog.Failure("Pookie.Display", "Не удалось получить параметры экрана", error, Serilog.Events.LogEventLevel.Debug);
        }
    }
}
