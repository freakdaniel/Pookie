using System.Numerics;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

// The layer bounds cover the entire motion, including live rendering after the
// renderer stops recording rapidly changing frames. Child layout stays fixed.
internal sealed class PlayerMotionLayer : Panel
{
    private Rect contentBounds;
    internal double OffsetX { get; private set; }
    internal double OffsetY { get; private set; }
    private Matrix3x2 childTransform = Matrix3x2.Identity;
    private readonly bool fadeChildren;
    /// <inheritdoc/>
    protected override double ChildAlpha => fadeChildren ? inkStrength : 1;
    private double inkStrength = 1;
    internal double InkStrength
    {
        get => inkStrength;
        set
        {
            if (inkStrength == value) return;
            inkStrength = Math.Clamp(value, 0, 1);
            Opacity = fadeChildren && inkStrength > 0 ? 1 : inkStrength;
            if (fadeChildren) InvalidateVisual();
        }
    }

    internal PlayerMotionLayer(FrameworkElement child, bool fadeClippedContent = false)
    {
        // The card shadow overlaps the cover and needs a group fade. The panel
        // can fade its rows in place, keeping the video behind it live.
        fadeChildren = fadeClippedContent;
        SkipViewportCull = true;
        Add(child);
    }

    internal void Move(double x, double y, bool interactive, double scale = 1, Point origin = default)
    {
        IsHitTestVisible = interactive;
        var transform = new Matrix3x2((float)scale, 0, 0, (float)scale,
            (float)(x + origin.X * (1 - scale)), (float)(y + origin.Y * (1 - scale)));
        if (childTransform == transform) return;
        childTransform = transform;
        OffsetX = x; OffsetY = y;
        InvalidateVisual();
    }

    internal void ArrangeWithin(Rect motionBounds, Rect childBounds)
    {
        if (contentBounds != childBounds)
        {
            contentBounds = childBounds;
            InvalidateArrange();
        }
        Arrange(motionBounds);
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        Children[0].Measure(availableSize);
        return Children[0].DesiredSize;
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        Children[0].Arrange(contentBounds);
        return finalSize;
    }

    /// <inheritdoc/>
    protected override bool TryGetChildTransform(out Matrix3x2 transform)
    {
        transform = childTransform;
        return !transform.IsIdentity;
    }
}
