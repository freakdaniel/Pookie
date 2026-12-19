using Aprillz.MewUI;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    // Native window managers can clamp requests to the monitor's work area,
    // including XWayland on a scaled display. Test the largest available size.
    private int VerificationWindowWidth(int requested)
        => VerificationWindowSize(requested, 0).Width;

    private (int Width, int Height) VerificationWindowSize(int requestedWidth, int requestedHeight)
    {
        var work = ScreenHelper.GetWorkAreaForPoint(Window.PointToScreen(new(Window.ClientSize.Width / 2, Window.ClientSize.Height / 2)));
        if (work.IsEmpty) return (requestedWidth, requestedHeight);
        var topLeft = Window.PointFromScreen(work.TopLeft);
        var bottomRight = Window.PointFromScreen(work.BottomRight);
        var width = Math.Min(requestedWidth, (int)Math.Floor(bottomRight.X - topLeft.X - 32));
        // The client area also needs room for the native title bar and borders.
        var height = Math.Min(requestedHeight, (int)Math.Floor(bottomRight.Y - topLeft.Y - 64));
        if (width < 760) throw new InvalidOperationException("Native UI verification requires a 760-DIP viewport.");
        if (width != requestedWidth || height != requestedHeight)
            Console.WriteLine($"UI_VIEWPORT_LIMIT: requested={requestedWidth}x{requestedHeight} actual={width}x{height} DPI={Window.Dpi}");
        return (width, height);
    }

    // Desktop readback and native pointer input need the actual bottom edge
    // above the taskbar, even when the frame barely fits on a scaled monitor.
    private async Task<Point?> ExposeBottomEdgeAsync()
    {
        var size = Window.ClientSize;
        var area = ScreenHelper.GetWorkAreaForPoint(Window.ClientToScreen(new(size.Width / 2, size.Height / 2)));
        var bottom = Window.ClientToScreen(new(0, size.Height)).Y;
        if (area.IsEmpty || bottom <= area.Bottom) return null;
        var position = Window.Position;
        Window.MoveTo(position.X, position.Y - (bottom - area.Bottom) / Window.DpiScale);
        await WaitForLoginFrameAsync();
        return position;
    }
}
