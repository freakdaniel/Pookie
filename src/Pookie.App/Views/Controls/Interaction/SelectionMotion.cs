using Aprillz.MewUI;
using Aprillz.MewUI.Animation;

namespace Pookie.App;

// Shared by the two-way selectors and the variable-width navigation buttons.
internal static class SelectionMotion
{
    internal static AnimationClock CreateClock() => new(TimeSpan.FromMilliseconds(220), Easing.CubicBezier(.2, 0, 0, 1));

    internal static double Stretch(double start, double distance, double t) =>
        start * (1 - t) + .16 * Math.Min(1, distance) * Math.Sin(Math.PI * t);

    internal static Rect Bounds(Rect slot, double stretch, double minX, double maxX)
    {
        var extra = slot.Width * stretch / 2;
        var left = Math.Max(minX, slot.X - extra);
        var right = Math.Min(maxX, slot.Right + extra);
        return new(left, slot.Y + stretch * 6, Math.Max(0, right - left), slot.Height - stretch * 12);
    }
}
