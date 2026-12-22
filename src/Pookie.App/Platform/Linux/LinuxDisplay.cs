using System.Runtime.InteropServices;
using Aprillz.MewUI;
using Tmds.DBus.Protocol;

namespace Pookie.App.Platform;

internal static partial class LinuxDisplay
{
    internal static async Task<MonitorPixels> ReadAsync(Rect window)
    {
        var (connector, desktop) = GetMonitor(window);
        if (desktop.IsEmpty) return default;
        if (Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") == "x11")
            return new(desktop, desktop);

        // XRandR can only describe the virtual desktop under XWayland. Never
        // substitute the first connector or a preferred (possibly inactive) mode.
        if (connector != null && Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") != null &&
            Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP")?.Contains("GNOME", StringComparison.OrdinalIgnoreCase) == true &&
            DBusAddress.Session is { } address)
        {
            try
            {
                const string service = "org.gnome.Mutter.DisplayConfig";
                using var bus = new DBusConnection(address);
                await bus.ConnectAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                MessageBuffer request;
                {
                    using var writer = bus.GetMessageWriter();
                    writer.WriteMethodCallHeader(destination: service, path: "/org/gnome/Mutter/DisplayConfig",
                        @interface: service, member: "GetCurrentState");
                    request = writer.CreateMessage();
                }
                var (mode, refreshHz) = await bus.CallMethodAsync(request, static (message, state) =>
                    ReadMode(message.GetBodyReader(), (string)state!), connector).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                if ((mode.Width > mode.Height) != (desktop.Width > desktop.Height)) mode = new Size(mode.Height, mode.Width);
                return new(desktop, mode, refreshHz);
            }
            catch (Exception error)
            {
                Pookie.Logging.AppLog.Failure("Pookie.Display", "Недоступен режим монитора GNOME", error, Serilog.Events.LogEventLevel.Debug);
            }
        }
        return new(desktop, Size.Empty);
    }

    // GetCurrentState starts with a serial and an array of monitor specifications,
    // modes and properties. Only the active mode for the XRandR connector matters.
    private static (Size Pixels, int RefreshHz) ReadMode(Reader reader, string connector)
    {
        reader.ReadUInt32();
        var monitors = reader.ReadArrayStart(DBusType.Struct);
        while (reader.HasNext(monitors))
        {
            reader.AlignStruct();
            var matches = reader.ReadString() == connector;
            reader.ReadStringAsSpan(); reader.ReadStringAsSpan(); reader.ReadStringAsSpan();
            var modes = reader.ReadArrayStart(DBusType.Struct);
            if (!matches) reader.SkipTo(modes);
            else while (reader.HasNext(modes))
            {
                reader.AlignStruct();
                reader.ReadStringAsSpan();
                var width = reader.ReadInt32();
                var height = reader.ReadInt32();
                var refresh = reader.ReadDouble();
                reader.ReadDouble(); // preferred scale
                reader.SkipTo(reader.ReadArrayStart(DBusType.Double));
                var properties = reader.ReadDictionaryOfStringToVariantValue();
                if (properties.TryGetValue("is-current", out var current) && current.GetBool() && width > 0 && height > 0)
                    return (new Size(width, height), MonitorPixels.ModeRefreshHz(refresh));
            }
            reader.ReadDictionaryOfStringToVariantValue();
        }
        return (Size.Empty, 0);
    }

    // The window center can be in a gap between outputs or below the desktop.
    // Prefer the output showing the largest part of the client area.
    internal static int VisibleMonitor(Rect window, ReadOnlySpan<Rect> monitors)
    {
        var selected = -1;
        double largest = 0;
        for (var i = 0; i < monitors.Length; i++)
        {
            var visible = monitors[i].Intersect(window);
            var area = visible.Width * visible.Height;
            if (area <= largest) continue;
            largest = area;
            selected = i;
        }
        return selected;
    }

    private static (string? Connector, Size Desktop) GetMonitor(Rect window)
    {
        var display = XOpenDisplay(0);
        if (display == 0) return default;
        try
        {
            if (XRRQueryVersion(display, out var major, out var minor) == 0 || major < 1 || major == 1 && minor < 5) return default;
            var data = XRRGetMonitors(display, XDefaultRootWindow(display), 1, out var count);
            if (data == 0) return default;
            try
            {
                var bounds = new Rect[count];
                var stride = Marshal.SizeOf<Monitor>();
                for (var i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<Monitor>(data + i * stride);
                    bounds[i] = new Rect(item.X, item.Y, item.Width, item.Height);
                }
                var selected = VisibleMonitor(window, bounds);
                if (selected < 0) return default;
                var monitor = Marshal.PtrToStructure<Monitor>(data + selected * stride);
                var name = XGetAtomName(display, monitor.Name);
                try { return (Marshal.PtrToStringUTF8(name), bounds[selected].Size); }
                finally { if (name != 0) _ = XFree(name); }
            }
            finally { XRRFreeMonitors(data); }
        }
        finally { _ = XCloseDisplay(display); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Monitor
    {
        internal nuint Name;
        internal int Primary, Automatic, OutputCount, X, Y, Width, Height, WidthMm, HeightMm;
        internal nint Outputs;
    }

    [LibraryImport("libX11.so.6")] private static partial nint XOpenDisplay(nint name);
    [LibraryImport("libX11.so.6")] private static partial int XCloseDisplay(nint display);
    [LibraryImport("libX11.so.6")] private static partial nuint XDefaultRootWindow(nint display);
    [LibraryImport("libX11.so.6")] private static partial nint XGetAtomName(nint display, nuint atom);
    [LibraryImport("libX11.so.6")] private static partial int XFree(nint data);
    [LibraryImport("libXrandr.so.2")] private static partial int XRRQueryVersion(nint display, out int major, out int minor);
    [LibraryImport("libXrandr.so.2")] private static partial nint XRRGetMonitors(nint display, nuint window, int active, out int count);
    [LibraryImport("libXrandr.so.2")] private static partial void XRRFreeMonitors(nint data);
}
