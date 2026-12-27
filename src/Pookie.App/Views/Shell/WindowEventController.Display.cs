using System.Runtime.CompilerServices;
using Aprillz.MewUI;
using Pookie.App.Platform;
using Pookie.Logging;
using Aprillz.MewUI.Rendering;
#if WINDOWS
using System.Runtime.InteropServices;
#endif

namespace Pookie.App;

internal sealed partial class WindowEventController
{
    private WindowFrameRecovery? frameRecovery;

    private void AttachFrameRecovery() =>
        frameRecovery ??= new(Window, Window.GraphicsFactory as IGpuInteropInvalidationSource, TimeProvider.System);

    private bool HoldOrPrepareFrame()
    {
        if (parts.Track.HoldTrackResizeFrame()) return true;
        frameRecovery?.BeforeRender();
        return false;
    }

    private readonly DebouncedAction displayRefresh;
    private MonitorPixels monitorPixels;
    private DisplayMetrics? lastDisplay;
    private int displayGeneration;

    // Always use the current target DPI, including during a cross-monitor move.
    // Output mode discovery is asynchronous and never feeds back into layout.
    internal DisplayMetrics Display => new(Window.ClientSize, Window.DpiScale, monitorPixels);

    private void ObserveDisplayChange(NativeMessageEventArgs args)
    {
        // Moving between two equally scaled monitors need not raise DpiChanged.
#if !POOKIE_LINUX && !POOKIE_MACOS
        if (args is Win32NativeMessageEventArgs win)
        {
            if (win.Msg is 0x0003 or 0x007E) displayRefresh.Schedule(); // WM_MOVE / WM_DISPLAYCHANGE
            if (win.Msg is 0x000F or 0x0200) frameRecovery?.ObserveExposure(); // WM_PAINT / WM_MOUSEMOVE
            else if (WindowFrameRecovery.NeedsRepaint(win.Msg, win.WParam)) frameRecovery?.RequestRepaint();
        }
#endif
#if !POOKIE_WINDOWS && !POOKIE_MACOS
        if (args is X11NativeMessageEventArgs { EventType: 22 }) // ConfigureNotify
            displayRefresh.Schedule();
#endif
    }

#if !POOKIE_WINDOWS && !POOKIE_MACOS
    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "PookieOutputRefreshHz")]
    private static extern ref int OutputRefreshHz(Aprillz.MewUI.Platform.Linux.X11.X11PlatformHost? host);
#endif

    private async Task RefreshDisplayAsync()
    {
        if (ui.Disposed() || Window.Handle == 0) return;
        var generation = ++displayGeneration;
        try
        {
            var monitor = await MonitorPixels.ReadAsync(Window);
            if (ui.Disposed() || generation != displayGeneration) return;
#if !POOKIE_WINDOWS && !POOKIE_MACOS
            // An offscreen window or a temporary Mutter lookup failure must
            // not reset a known rate to XWayland's virtual screen rate.
            if (OperatingSystem.IsLinux())
            {
                if (monitor.Desktop.IsEmpty) return;
                if (monitor.RefreshHz > 0) OutputRefreshHz(null) = monitor.RefreshHz;
            }
#endif
            monitorPixels = monitor;
            var metrics = Display;
            if (metrics == lastDisplay) return;
            lastDisplay = metrics;
            AppLog.For("Pookie.Display").Information("Параметры экрана {Display}", metrics.ToString());
#if WINDOWS
            if (Window.GraphicsFactory is ID3D11RenderTargetDeviceProvider provider &&
                ReadRenderAdapter(provider, Window.Handle) is { } adapter)
                AppLog.For("Pookie.Display").Information("Direct2D / D3D11 GPU {Adapter}", adapter);
#endif
        }
        catch (Exception error)
        {
            AppLog.Failure("Pookie.Display", "Не удалось получить параметры экрана", error, Serilog.Events.LogEventLevel.Debug);
        }
    }

#if WINDOWS
    // Ask the renderer for its own device. The adapter driving the display
    // can differ from the one doing the rendering on a hybrid laptop.
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct AdapterDescription
    {
        /// <summary>Null-terminated graphics adapter description</summary>
        public fixed char Name[128];
        /// <summary>PCI vendor, device, subsystem and revision identifiers</summary>
        public uint Vendor, Device, Subsystem, Revision;
        /// <summary>Dedicated video, dedicated system and shared memory sizes in bytes</summary>
        public nuint VideoMemory, SystemMemory, SharedMemory;
        /// <summary>Low and high words of the local adapter identifier</summary>
        public uint LuidLow, LuidHigh;
    }

    private static unsafe string? ReadRenderAdapter(ID3D11RenderTargetDeviceProvider provider, nint handle)
    {
        var device = provider.RetainD3D11DeviceForRenderTarget(handle);
        if (device == 0) return null;
        nint dxgi = 0, adapter = 0;
        try
        {
            var iid = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"); // IDXGIDevice
            if (Marshal.QueryInterface(device, in iid, out dxgi) < 0) return null;
            var getAdapter = (delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)dxgi)[7];
            if (getAdapter(dxgi, &adapter) < 0 || adapter == 0) return null;
            var getDesc = (delegate* unmanaged[Stdcall]<nint, AdapterDescription*, int>)(*(nint**)adapter)[8];
            AdapterDescription desc = default;
            if (getDesc(adapter, &desc) < 0) return null;
            return $"{new string(desc.Name)} ({desc.Vendor:X4}:{desc.Device:X4}, LUID {desc.LuidHigh:X8}:{desc.LuidLow:X8})";
        }
        finally
        {
            if (adapter != 0) Marshal.Release(adapter);
            if (dxgi != 0) Marshal.Release(dxgi);
            Marshal.Release(device);
        }
    }
#endif
}
