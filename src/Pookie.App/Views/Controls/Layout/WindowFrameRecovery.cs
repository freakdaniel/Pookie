using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Pookie.Logging;

namespace Pookie.App;

/// <summary>Restores the Win32 backing frame before drawing, outside the previous Direct2D draw.</summary>
internal sealed class WindowFrameRecovery : IDisposable
{
    private const int Repaint = 1, StaleFrame = 2, DeviceLost = 4;
    private static readonly TimeSpan LongInactivity = TimeSpan.FromMinutes(5);
    private readonly TimeProvider clock;
    private long? deactivatedAt;
    private readonly Window window;
    private readonly IGpuInteropInvalidationSource? source;
    private int pending;

    internal WindowFrameRecovery(Window window, IGpuInteropInvalidationSource? source, TimeProvider clock)
    {
        this.window = window;
        this.clock = clock;
        this.source = source;
        source?.GpuInteropInvalidated += Invalidated;
    }

    internal static bool NeedsRepaint(uint message, nint parameter) => message switch
    {
        0x0018 => parameter != 0,       // WM_SHOWWINDOW
        0x007E => true,                 // WM_DISPLAYCHANGE
        0x0218 => parameter is 7 or 18, // WM_POWERBROADCAST resume
        _ => false
    };

    internal void Deactivated() => deactivatedAt ??= clock.GetTimestamp();

    internal void ObserveExposure()
    {
        // An uncovered window can receive WM_PAINT or mouse input without ever getting focus.
        if (LongInactive) RequestRepaint();
    }

    private bool LongInactive => deactivatedAt is { } start && clock.GetElapsedTime(start) >= LongInactivity;

    internal void RequestRepaint()
    {
        Interlocked.Or(ref pending, LongInactive ? StaleFrame : Repaint);
        deactivatedAt = null;
        window.InvalidateVisual();
    }

    private void Invalidated(object? sender, GpuInteropInvalidatedEventArgs args)
    {
        if (args.Reason != GpuInteropInvalidationReason.DeviceLost) return;
        // EndDraw and Present can report loss while the current context is still in use.
        Interlocked.Or(ref pending, DeviceLost);
        window.InvalidateVisual();
    }

    internal void BeforeRender()
    {
        if (Volatile.Read(ref pending) == 0 || WindowPresentation.IsRendering(window)) return;
        var flags = Interlocked.Exchange(ref pending, 0);
        WindowPresentation.InvalidateFrame(window, recreate: (flags & (StaleFrame | DeviceLost)) != 0);
        if ((flags & DeviceLost) != 0)
            AppLog.For("Pookie.Display").Warning("Окно пересоздаёт контексты после потери графического устройства");
        else if ((flags & StaleFrame) != 0)
            AppLog.For("Pookie.Display").Debug("Окно пересоздаёт контексты после длительного простоя");
    }

    /// <inheritdoc/>
    public void Dispose() => source?.GpuInteropInvalidated -= Invalidated;
}
