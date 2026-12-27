#if WINDOWS
using System.Diagnostics;
using System.Runtime.InteropServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Platform.Win32;
using Aprillz.MewUI.Rendering.Direct2D;
using Microsoft.Win32.SafeHandles;

namespace Pookie.App.Hosting;

internal sealed partial class WindowCadence : IDisposable
{
    private readonly Window window;
    private readonly SafeWaitHandle timer;
    private long checkedAt, period, vblank, frameStart, presentAt;
    private static readonly long frequency = Stopwatch.Frequency;
    private static readonly long millisecond = frequency / 1000;

    internal WindowCadence(Window window)
    {
        this.window = window;
        timer = CreateWaitableTimerExW(0, 0, 2, 0x00100002); // high resolution, synchronize + modify
        if (!Direct2DGraphicsFactory.PookieCompositorPacing || Environment.GetEnvironmentVariable("POOKIE_NO_CLOCK") == "1") return;
        Win32PlatformHost.PookieSchedule = Schedule;
        Direct2DGraphicsFactory.PookieBeforePresent = Submit;
    }

    private long Schedule(long last, int fps)
    {
        presentAt = 0;
        var regular = frequency / fps;
        var settings = Application.Current.RenderLoopSettings;
        if (!settings.VSyncEnabled || settings.TargetFps != 0 || !window.IsActive) return regular;
        var now = Stopwatch.GetTimestamp();
        if (checkedAt == 0 || now - checkedAt >= frequency)
        {
            checkedAt = now;
            Timing data = new() { Size = 292 };
            period = DwmGetCompositionTimingInfo(0, ref data) == 0 ? data.Period : 0;
            vblank = data.VBlank;
        }

        // DWM may report the primary monitor's cadence. In that case keep
        // the current window's refresh interval and ignore DWM's phase.
        var matches = period > 0 && vblank > 0 && Math.Abs((double)frequency / period - fps) <= 1;
        var step = matches ? period : regular;
        if (now - last > 2 * step || last > now + step) return regular;
        // Correct phase gradually. Never chase a missed refresh with a burst.
        long shift = matches ? (vblank - last) % step : 0;
        if (shift > step / 2) shift -= step;
        if (shift < -step / 2) shift += step;
        var ticks = step + Math.Clamp(shift, -step / 24, step / 24);
        frameStart = last + ticks;
        if (fps >= 90 && !timer.IsInvalid)
            presentAt = frameStart + step - 15 * millisecond / 10;
        return ticks;
    }

    private void Submit(nint hwnd)
    {
        if (hwnd != window.Handle || presentAt == 0) return;
        // Use the pump's remaining budget for the pending swap-chain blit.
        // Leave headroom for the copy and Present. Skip late and input frames.
        var target = presentAt;
        presentAt = 0;
        var now = Stopwatch.GetTimestamp();
        var left = target - now;
        if (now < frameStart || left < millisecond / 3 || left > 6 * millisecond) return;
        var due = -((left - millisecond / 4) * TimeSpan.TicksPerSecond / frequency);
        if (!SetWaitableTimer(timer, in due, 0, 0, 0, 0)) return;
        var handle = timer.DangerousGetHandle();
        _ = MsgWaitForMultipleObjectsEx(1, in handle, (uint)(left / millisecond + 2), 0x1C07, 4);
        GC.KeepAlive(timer);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Win32PlatformHost.PookieSchedule = null!;
        Direct2DGraphicsFactory.PookieBeforePresent = null!;
        timer.Dispose();
    }

    [StructLayout(LayoutKind.Explicit, Size = 292)]
    private struct Timing
    {
        /// <summary>Native timing structure size in bytes</summary>
        [FieldOffset(0)] public int Size;
        /// <summary>Display refresh period in performance counter ticks</summary>
        [FieldOffset(12)] public long Period;
        /// <summary>Vertical blank timestamp in performance counter ticks</summary>
        [FieldOffset(28)] public long VBlank;
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetCompositionTimingInfo(nint hwnd, ref Timing info);

    [LibraryImport("kernel32.dll")]
    private static partial SafeWaitHandle CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWaitableTimer(SafeWaitHandle timer, in long dueTime, int period, nint callback, nint argument, int resume);

    [LibraryImport("user32.dll")]
    private static partial uint MsgWaitForMultipleObjectsEx(uint count, in nint handle, uint timeout, uint wakeMask, uint flags);
}
#endif
