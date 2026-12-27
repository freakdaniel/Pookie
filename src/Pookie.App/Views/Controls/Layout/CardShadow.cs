using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

// The card keeps moving while scrolling; its shadow geometry does not change.
// Retain only the decoration, so waveform, artwork and controls remain live.
internal sealed class CardShadow : Panel
{
    private readonly Thickness shadowPadding;
    private readonly double radius;
    private readonly FrameworkElement child;
    private readonly BoxShadowRaster shadow;
    private readonly bool opaqueCenter;
    private double shadowOpacity = 1;
    internal double ShadowOpacity
    {
        get => shadowOpacity;
        set { if (shadowOpacity == value) return; shadowOpacity = value; InvalidateVisual(); }
    }

    internal CardShadow(FrameworkElement child, double blur = 12, double offset = 4, double radius = 20, Color? color = null,
        bool softFalloff = false, bool opaqueCenter = false)
    {
        this.child = child; this.radius = radius; this.opaqueCenter = opaqueCenter;
        shadowPadding = new Thickness(blur, Math.Max(0, blur - offset), blur, Math.Max(0, blur + offset));
        shadow = new BoxShadowRaster(blur, offset, color ?? Color.FromArgb(60, 0, 0, 0), softFalloff);
        Add(child);
    }

    /// <inheritdoc/>
    protected override Size MeasureContent(Size availableSize)
    {
        child.Measure(availableSize.Deflate(shadowPadding));
        return child.DesiredSize.Inflate(shadowPadding);
    }

    /// <inheritdoc/>
    protected override void ArrangeContent(Rect bounds) => child.Arrange(bounds.Deflate(shadowPadding));

    internal void PrepareShadow(double scale)
    {
        using var scope = Application.Current.GraphicsFactory.AcquireBackgroundRenderScope();
        shadow.Prepare(radius, scale);
    }

    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        if (shadowOpacity <= 0 || child.Bounds.Width <= 0 || child.Bounds.Height <= 0) return;
        // The window and the half-resolution header capture share one raster.
        shadow.Draw(context, child.Bounds, radius, shadowOpacity, rasterScale: GetDpi() / 96d, opaqueCenter: opaqueCenter);
    }

    /// <inheritdoc/>
    protected override UIElement? OnHitTest(Point point) =>
        IsVisible && IsHitTestVisible && IsEffectivelyEnabled ? child.HitTest(point) : null;

    /// <inheritdoc/>
    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);
        if (newRoot == null) shadow.Dispose();
    }

    /// <inheritdoc/>
    protected override void OnDispose() { shadow.Dispose(); base.OnDispose(); }
}
