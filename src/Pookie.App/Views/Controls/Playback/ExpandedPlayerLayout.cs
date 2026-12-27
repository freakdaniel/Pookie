using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

// While the player draws directly to the X11 window the last complete page
// remains in the retained surface. Only the exposed area above the bar is used.
internal sealed class PlayerPageImage : Control
{
    private IImage? image;
    internal IRenderSurface? Source { get; private set; }

    internal void Hold(Window owner, IRenderSurface surface)
    {
        image = owner.GraphicsFactory.CreateImageView(surface);
        Source = surface;
        InvalidateVisual();
    }

    internal void Release()
    {
        if (image == null) return;
        image.Dispose();
        image = null;
        Source = null;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        if (image == null || Source == null) return;
        var scale = Source.DpiScale;
        context.DrawImage(image, Bounds, new Rect(0, 0, Bounds.Width * scale, Bounds.Height * scale));
    }
}

// Only paint the part of the page still exposed above the opaque player. Leave
// the compact bar and the header's sampling area intact during the handoff.
internal sealed class PlayerWorkspace(Border page) : Grid
{
    private double reveal;
    internal PlayerPageImage PageImage { get; } = new() { IsHitTestVisible = false };

    internal void SetPlayerReveal(double amount)
    {
        if (reveal == amount) return;
        reveal = amount;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override ChildClip? GetChildClip(UIElement child)
    {
        if (PageImage.Source != null && (child == page || child is ShellHeader.BackdropLayer or ContentEdgeFade))
            return new ChildClip(Rect.Empty);
        if (reveal <= 0 || child != page && child != PageImage) return base.GetChildClip(child);
        var height = Math.Max(ShellHeader.HeaderHeight + 32, page.ActualHeight * (1 - reveal) + 1);
        return new ChildClip(new Rect(page.Bounds.X, page.Bounds.Y, page.Bounds.Width, height));
    }
}

internal sealed class ExpandedPlayerViewport(ExpandedPlayerBackdrop backdrop) : Grid
{
    private double reveal;

    internal void SetReveal(double amount, bool reduceMotion)
    {
        backdrop.BrushOpacity = reduceMotion ? amount : 1;
        var next = reduceMotion ? 1 : amount;
        if (reveal == next) return;
        reveal = next;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override ChildClip? GetChildClip(UIElement child)
    {
        if (reveal == 1) return base.GetChildClip(child);
        var barTop = backdrop.CompactTop;
        var top = Bounds.Y + (barTop - Bounds.Y) * (1 - reveal);
        // The compact strip already has the matching gradient. Once Canvas
        // takes over, keep its single, full-window crop through the bottom edge.
        var bottom = ReferenceEquals(child, backdrop) && backdrop.Canvas.Amount == 0 ? barTop : Bounds.Bottom;
        return new ChildClip(new Rect(Bounds.X, top, Bounds.Width, bottom - top));
    }
}

// The cover and its details remain one retained subtree throughout the transition.
internal sealed class ExpandedPlayerLayout(PlayerMotionLayer card, PlayerMotionLayer panel, Border cover, Button miniArtwork, Thickness coverShadowPadding) : Panel
{
    private double sideAmount, revealAmount, sideTarget;
    private double coverSize, panelWidth, gap;
    private double center, split;
    private readonly double expandedCornerRadius = cover.CornerRadius;

    internal bool ReduceMotion { get; set; }
    internal double SideAmount => sideAmount;

    // Keep the prepared rows in MewUI's scene through the first reveal, even
    // as thumbnails arrive. The child alpha stays zero and input stays off.
    internal void PreparePanel()
    {
        if (panel.InkStrength == 0) panel.Opacity = 1;
    }

    internal void SetSideTarget(double target)
    {
        if (sideTarget == target) return;
        sideTarget = target;
        InvalidateArrange();
    }

    internal void SetMotion(double reveal, double side)
    {
        revealAmount = reveal;
        sideAmount = side;
        card.InkStrength = ReduceMotion ? reveal : reveal > 0 ? 1 : 0;
        ApplyMotion();
    }

    private void ApplyMotion()
    {
        var restingX = center + (split - center) * sideTarget;
        var animatedX = center + (split - center) * sideAmount;
        var y = ReduceMotion ? 0 : 40 * (1 - revealAmount);
        var settled = Math.Abs(sideTarget - sideAmount) < .000001 && revealAmount > .999999;
        var from = miniArtwork.Bounds;
        var to = cover.Bounds;
        var remaining = 1 - revealAmount;
        if (!ReduceMotion && from.Width > 0 && to.Width > 0)
        {
            // Lead the vertical reveal by up to 8% of the horizontal distance.
            // The same arc runs backwards if the user changes direction mid-flight.
            var across = revealAmount + .32 * revealAmount * remaining;
            var x = (animatedX - restingX) * across + (from.X - to.X) * (1 - across);
            var scale = revealAmount + from.Width / to.Width * remaining;
            // Interpolate the visible radius, then undo the scale applied to the whole card.
            cover.CornerRadius = (miniArtwork.CornerRadius * remaining + expandedCornerRadius * revealAmount) / scale;
            card.Move(x, (from.Y - to.Y) * remaining, settled, scale, new Point(to.X, to.Y));
        }
        else
        {
            cover.CornerRadius = expandedCornerRadius;
            card.Move(animatedX - restingX, y, settled);
        }
        // Let the cover make room first. Derive the trailing position from the
        // cover so an interrupted reveal keeps the same gap without a second clock.
        var follow = sideAmount * (1 + sideAmount) / 2;
        var closedOffset = Math.Max(36, center - split - gap + 24);
        panel.InkStrength = follow * revealAmount;
        if (revealAmount < 1 && panel.InkStrength == 0) panel.Opacity = 0;
        panel.Move(closedOffset * (1 - follow), y, settled && sideAmount > .999999);
    }

    // FrameworkElement removes the outer margin before MeasureContent. Using
    // MeasureOverride here measured the panel 32 px taller than its arranged slot.
    /// <inheritdoc/>
    protected override Size MeasureContent(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 1280;
        var height = double.IsFinite(availableSize.Height) ? availableSize.Height : 720;
        gap = Math.Clamp(width * .065, 40, 120);
        coverSize = Math.Clamp(Math.Min(height - 172, width * .34), 200, 460);
        panelWidth = Math.Min(620, Math.Max(280, width - coverSize - gap - 96));
        cover.Width = cover.Height = coverSize;
        card.Measure(new Size(coverSize, coverSize + 156));
        panel.Measure(new Size(panelWidth, Math.Max(0, height - 32)));
        return new Size(width, height);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        center = (finalSize.Width - coverSize) / 2;
        split = (finalSize.Width - coverSize - gap - panelWidth) / 2;
        var x = center + (split - center) * sideTarget;
        var cardHeight = Math.Min(finalSize.Height, coverSize + 156);
        var y = (finalSize.Height - cardHeight) / 2;
        // A render translation does not change layout bounds. Keep the host's
        // repaint region large enough for both endpoints and the vertical reveal,
        // with a margin for device-pixel rounding and antialiased edges.
        var bounceMargin = Math.Max(24, Math.Abs(center - split) * .1);
        var mini = miniArtwork.Bounds;
        var miniScale = mini.Width / coverSize;
        var miniCardBounds = new Rect(mini.X, mini.Y, mini.Width, cardHeight * miniScale)
            .Inflate(coverShadowPadding * miniScale);
        card.ArrangeWithin(
            new Rect(Bounds.X + Math.Min(center, split), Bounds.Y + y,
                coverSize + Math.Abs(center - split), cardHeight + 40).Inflate(bounceMargin, 2)
                .Inflate(new Thickness(coverShadowPadding.Left, coverShadowPadding.Top, coverShadowPadding.Right, 0))
                .Union(miniCardBounds),
            new Rect(Bounds.X + x, Bounds.Y + y, coverSize, cardHeight));
        var panelX = Bounds.X + split + coverSize + gap;
        var panelHeight = Math.Max(0, finalSize.Height - 32);
        var closedOffset = Math.Max(36, center - split - gap + 24);
        panel.ArrangeWithin(
            new Rect(panelX, Bounds.Y + 16, panelWidth + closedOffset, panelHeight + 40).Inflate(bounceMargin, 2),
            new Rect(panelX, Bounds.Y + 16, panelWidth, panelHeight));
        ApplyMotion();
        return finalSize;
    }
}
