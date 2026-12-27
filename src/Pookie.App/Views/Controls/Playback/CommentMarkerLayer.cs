using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed class CommentMarkerLayer : Grid
{
    internal const int Diameter = 24;
    // Leave room for the spring on both sides of the resting circle. The
    // bitmap cache crops anything painted outside the layer's bounds.
    internal const int Inset = 2;

    internal CommentMarkerLayer()
    {
        CacheMode = new BitmapCache();
        Height = Diameter + 2 * Inset;
    }

    /// <inheritdoc/>
    protected override UIElement? OnHitTest(Point point)
    {
        if (!IsVisible || !IsHitTestVisible || !IsEffectivelyEnabled || !Bounds.Contains(point)) return null;
        for (var i = Children.Count - 1; i >= 0; i--)
            if (Children[i] is UIElement child && child.Opacity > .1 && child.HitTest(point) is { } hit) return hit;
        // Empty parts of the avatar layer belong to the waveform underneath.
        return null;
    }
}
