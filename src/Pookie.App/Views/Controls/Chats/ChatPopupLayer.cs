using System.Numerics;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

// One reusable, non-modal overlay. Animation transforms paint and hit testing,
// never the history layout. Reversal starts at the current presentation value.
internal sealed class ChatPopupLayer(FrameworkElement content, Func<Rect> anchor, Func<Rect> viewport, bool atPointer = false,
    Func<MenuPlacement>? placement = null, bool alignRight = false, double gap = 8, bool alignCenter = false,
    Func<bool>? keepTriggerClear = null) : Panel, IVisualTreeHost
{
    private readonly AnimationClock motion = new(TimeSpan.FromMilliseconds(200), Easing.CubicBezier(.4, 0, .2, 1));
    private readonly TransformDecorator presentation = new();
    // Direct2D can composite this group before entering the scaled coordinate
    // system. Both targets enclose the same content and use the same easing.
    private FrameworkElement FadeTarget => OperatingSystem.IsWindows() ? presentation : content;
    private double amount, from;
    private Point origin;
    private Rect arrangedArea, arrangedTrigger;
    private Size measuredConstraint;
    private LiveGlassBackdrop? glass;
    private static HashSet<ChatPopupLayer>? excludedFromCapture;
    internal FrameworkElement Surface => content;
    internal bool HasGlassBackdrop => glass?.Ready == true;
    internal bool HasGpuGlassOptics => glass?.HasGpuOptics == true;
    internal Rect GlassCaptureBounds => glass?.CaptureBounds ?? Rect.Empty;
    internal bool IsOpen { get; private set; }
    internal double Reveal => amount;
    internal Rect SurfaceBounds => content.Bounds;
    internal Rect PresentedBounds(Rect bounds)
    {
        var scale = .94 + .06 * amount;
        return new(origin.X + (bounds.X - origin.X) * scale, origin.Y + (bounds.Y - origin.Y) * scale,
            bounds.Width * scale, bounds.Height * scale);
    }
    internal void CaptureLiveGlass(IGraphicsContext context) => glass?.CaptureLive(context);
    internal Action? Closed;
    internal ChatPopupLayer Initialize()
    {
        // Capture at a stationary layer. Only the foreground changes scale,
        // so its previous extent belongs to the popup, not the page below it.
        presentation.Child = content;
        Add(presentation); IsVisible = false; FadeTarget.Opacity = 0;
        content.Focusable = true; content.IsTabStop = false;
        glass = new LiveGlassBackdrop(this, RenderBehind, this);
        VisualTree.Visit(content, element =>
        {
            if (element is not GlassCard card) return;
            for (var parent = card.Parent; parent != null && parent != this; parent = parent.Parent)
                if (parent is GlassCard) return;
            card.UseLiveBackdrop(glass);
        });
        return this;
    }
    internal void Show()
    {
        // An explicit reopen must reveal the new position with a fresh backdrop.
        // Reversing a close at the same anchor keeps its continuous presentation.
        if (IsOpen || IsVisible && anchor() != arrangedTrigger)
        { motion.Stop(); amount = FadeTarget.Opacity = 0; glass?.Reset(); }
        IsOpen = true; IsVisible = true; IsHitTestVisible = true;
        glass?.Attach(FindVisualRoot() as Window); Start(1);
    }
    internal void Close(bool immediate = false)
    {
        if (!IsOpen && !immediate) return;
        IsOpen = false; IsHitTestVisible = false;
        if (immediate) { motion.Stop(); amount = FadeTarget.Opacity = 0; IsVisible = false; glass?.Attach(null); Closed?.Invoke(); }
        else Start(0);
    }
    private void Start(double target)
    {
        motion.Stop(); from = amount;
        ApplyReveal(from);
        motion.TickCallback = t => ApplyReveal(from + (target - from) * t);
        motion.CompletedCallback = () => { ApplyReveal(target); if (!IsOpen) { IsVisible = false; glass?.Attach(null); Closed?.Invoke(); } };
        motion.Start(); InvalidateMeasure();
    }
    private void ApplyReveal(double value)
    {
        amount = FadeTarget.Opacity = value;
        presentation.Transform = Matrix3x2.CreateScale((float)(.94 + .06 * amount));
        InvalidateVisual();
    }
    /// <inheritdoc/>
    protected override Size MeasureContent(Size availableSize)
    {
        var area = viewport();
        MeasurePopup(new Size(Math.Max(0, Math.Min(availableSize.Width, area.Width) - 16), Math.Max(0, Math.Min(availableSize.Height, area.Height) - 16)));
        return default;
    }
    private void MeasurePopup(Size constraint)
    { presentation.Measure(constraint); measuredConstraint = constraint; }
    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        ArrangePopup(viewport(), anchor());
        return finalSize;
    }
    private void ArrangePopup(Rect area, Rect trigger)
    {
        arrangedArea = area; arrangedTrigger = trigger;
        // A newly shown layer can be measured before its viewport is arranged.
        // Resolve the final constraint before using a zero/stale desired size.
        var constraint = new Size(Math.Max(0, area.Width - 16), Math.Max(0, area.Height - 16));
        var above = trigger.Y - area.Y - 8 - gap;
        var below = area.Bottom - trigger.Bottom - 8 - gap;
        if (keepTriggerClear?.Invoke() == true)
        {
            // A long menu scrolls on the available side of its trigger.
            constraint = new Size(constraint.Width, Math.Clamp(Math.Max(above, below), 0, constraint.Height));
        }
        if (constraint != measuredConstraint) MeasurePopup(constraint);
        var size = content.DesiredSize;
        var width = Math.Min(size.Width, Math.Max(0, area.Width - 16));
        var height = Math.Min(size.Height, constraint.Height);
        var x = atPointer ? trigger.X : trigger.Right - width;
        var y = atPointer ? trigger.Y - 48 : trigger.Y - height - 8;
        if (!atPointer && y < area.Y + 8 && trigger.Bottom + height + 8 <= area.Bottom - 8) y = trigger.Bottom + 8;
        if (placement?.Invoke() is { } requested)
        {
            x = alignCenter ? trigger.X + (trigger.Width - width) / 2 : alignRight ? trigger.Right - width : trigger.X;
            y = requested == MenuPlacement.Above ? trigger.Y - height - gap : trigger.Bottom + gap;
            if (requested == MenuPlacement.Pointer) { x = trigger.X; y = trigger.Y; }
            else if (requested is MenuPlacement.Left or MenuPlacement.Right)
            {
                y = trigger.Y;
                x = requested == MenuPlacement.Right ? trigger.Right + gap : trigger.X - width - gap;
                if (x + width > area.Right - 8 && trigger.X - width - gap >= area.X + 8) x = trigger.X - width - gap;
                else if (x < area.X + 8 && trigger.Right + width + gap <= area.Right - 8) x = trigger.Right + gap;
            }
            else if (requested == MenuPlacement.Above && height > above && height <= below)
                y = trigger.Bottom + gap;
            else if (requested == MenuPlacement.Below && height > below && height <= above)
                y = trigger.Y - height - gap;
        }
        x = Math.Clamp(x, area.X + 8, Math.Max(area.X + 8, area.Right - width - 8));
        y = Math.Clamp(y, area.Y + 8, Math.Max(area.Y + 8, area.Bottom - height - 8));
        var bounds = new Rect(x, y, width, height);
        if (bounds != content.Bounds) glass?.Reset();
        presentation.Arrange(bounds);
        origin = atPointer || placement != null
            ? new(Math.Clamp(alignCenter ? trigger.X + trigger.Width / 2 : alignRight ? trigger.Right : trigger.X, x, x + width), Math.Clamp(trigger.Y, y, y + height))
            : new(x + width, y + height);
        var frame = presentation.Bounds;
        if (!frame.IsEmpty)
            presentation.TransformOrigin = new((origin.X - frame.X) / frame.Width, (origin.Y - frame.Y) / frame.Height);
    }
    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        if (excludedFromCapture != null) return;
        // The overlay can be arranged before its sibling chat columns during a
        // resize. Reconcile the live anchor/viewport before the first paint, so
        // an open picker/menu never retains the previous window's coordinates.
        var area = viewport(); var trigger = anchor();
        if (area != arrangedArea || trigger != arrangedTrigger)
        {
            if (area != arrangedArea) MeasureContent(new Size(ActualWidth, ActualHeight));
            ArrangePopup(area, trigger);
        }
    }

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
    {
        if (excludedFromCapture?.Contains(this) == true) return true;
        foreach (var child in Children)
            if (!visitor(child)) return false;
        return true;
    }

    internal void RenderBehind(IGraphicsContext context, Element root)
    {
        var previous = excludedFromCapture;
        var hidden = new HashSet<ChatPopupLayer>();
        var reached = false;
        // Exclude the popups from this draw only. Changing their opacity
        // invalidates the window and can turn a capture into another frame.
        VisualTree.Visit(root, element =>
        {
            if (element is not ChatPopupLayer popup) return;
            if (ReferenceEquals(popup, this)) reached = true;
            if (reached && popup.IsVisible) hidden.Add(popup);
        });
        excludedFromCapture = hidden;
        try { root.Render(context); }
        finally { excludedFromCapture = previous; }
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!e.Handled && e.Button == MouseButton.Left && IsOpen)
        { content.Focus(); e.Handled = true; }
    }

    /// <inheritdoc/>
    protected override UIElement? OnHitTest(Point point)
    {
        if (!IsOpen || amount < .1) return null;
        var scale = .94 + .06 * amount;
        var hit = content.HitTest(new(origin.X + (point.X - origin.X) / scale, origin.Y + (point.Y - origin.Y) / scale));
        return ReferenceEquals(hit, content) ? content.Focusable ? content : null : hit;
    }
    /// <inheritdoc/>
    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    { base.OnVisualRootChanged(oldRoot, newRoot); if (newRoot == null) glass?.Attach(null); }
    /// <inheritdoc/>
    protected override void OnDispose() { motion.Stop(); glass?.Dispose(); Closed = null; base.OnDispose(); }
}
