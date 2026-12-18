using System.Runtime.InteropServices;
using Aprillz.MewUI;

namespace Pookie.App.Platform;

// Window layout, the render target and the output mode are distinct. In
// particular, XWayland can expose a larger desktop than the physical panel.
internal readonly record struct DisplayMetrics(Size ClientDip, double RenderScale, MonitorPixels Monitor)
{
    internal int RenderWidth => LayoutRounding.RoundToPixelInt(ClientDip.Width, RenderScale);
    internal int RenderHeight => LayoutRounding.RoundToPixelInt(ClientDip.Height, RenderScale);
    internal Size DesktopDip => new(Monitor.Desktop.Width / RenderScale, Monitor.Desktop.Height / RenderScale);
    internal double? OutputScale => Monitor.Desktop.IsEmpty || Monitor.Output.IsEmpty ? null : Monitor.Output.Width / DesktopDip.Width;

    public override string ToString()
    {
        static string Format(Size size) => size.IsEmpty ? "unknown" : FormattableString.Invariant($"{size.Width:0.##}x{size.Height:0.##}");
        var scale = OutputScale?.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";
        return FormattableString.Invariant($"client_dip={Format(ClientDip)} render_px={RenderWidth}x{RenderHeight} render_scale={RenderScale:0.###}") +
            $" desktop_dip={Format(DesktopDip)} desktop_px={Format(Monitor.Desktop)} output_px={Format(Monitor.Output)} output_scale={scale}";
    }
}

internal readonly partial record struct MonitorPixels(Size Desktop, Size Output)
{
    internal static Task<MonitorPixels> ReadAsync(Window window)
    {
        if (OperatingSystem.IsWindows())
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfoW(MonitorFromWindow(window.Handle, 2), ref info) != 0)
            {
                var pixels = new Size(info.Right - info.Left, info.Bottom - info.Top);
                return Task.FromResult(new MonitorPixels(pixels, pixels));
            }
        }
        if (OperatingSystem.IsLinux())
        {
            var center = window.ClientToScreen(new Point(window.ClientSize.Width / 2, window.ClientSize.Height / 2));
            return Task.Run(() => LinuxDisplay.ReadAsync(center));
        }
        return Task.FromResult(default(MonitorPixels));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        internal int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags;
    }

    [LibraryImport("user32.dll")] private static partial nint MonitorFromWindow(nint hwnd, uint flags);
    [LibraryImport("user32.dll")] private static partial int GetMonitorInfoW(nint monitor, ref MonitorInfo info);
}
