using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

// One page scrollbar moves the page heading out first, then hands the remaining
// offset to its existing virtualized list. Lists keep a finite viewport throughout.
internal sealed class ShellPageScroll : Panel
{
    private readonly FrameworkElement content;
    private readonly ScrollViewer owner;
    private readonly Func<ScrollViewer?> current;
    private readonly Func<MouseWheelEventArgs, bool> scroll;
    private readonly Func<double> trailingSpace;
    private readonly Func<double> maximumContentWidth;
    private readonly Func<bool> keepOffsetDuringLayout;
    private readonly Func<ScrollViewer?> measuredForm;
    private FrameworkElement? Form => inner != null && ReferenceEquals(inner, measuredForm()) ? inner.Content as FrameworkElement : null;
    private readonly Dictionary<ScrollViewer, (Action Changed, Action<MouseWheelEventArgs> Wheel)> handlers = [];
    private ScrollViewer? inner;
    private double prefix, tail, extent, collapse;
    private bool applyingOffset;
    private bool layoutFrameQueued;
    // ScrollViewer retains fractional input in DIPs, but places children on
    // whole device pixels. Split that placement between the header and list
    // only after rounding, or they can disagree by one pixel at the handoff.
    private double Snap(double dip) => LayoutRounding.RoundToPixel(dip, GetDpi() / 96d);
    private double HalfPixel => 48d / GetDpi();
    internal bool IsReady => ReferenceEquals(inner, current()) && !IsMeasureDirty && !IsArrangeDirty &&
        Math.Abs(extent - ContentExtent()) <= HalfPixel;

    internal ShellPageScroll(FrameworkElement content, ScrollViewer owner, Func<ScrollViewer?> current,
        Func<MouseWheelEventArgs, bool> scroll, Func<double> trailingSpace, Func<double> maximumContentWidth,
        Func<bool> keepOffsetDuringLayout, Func<ScrollViewer?> measuredForm)
    {
        this.content = content; this.owner = owner; this.current = current; this.scroll = scroll; this.trailingSpace = trailingSpace;
        this.maximumContentWidth = maximumContentWidth;
        this.keepOffsetDuringLayout = keepOffsetDuringLayout;
        this.measuredForm = measuredForm;
        // Keep the native thumb, track and hit testing below the glass header.
        // The content viewport still spans the header for the scroll-under effect.
        if (VerticalBar(owner) is { } bar) bar.Margin = new Thickness(0, ShellHeader.HeaderHeight, 0, 0);
        Add(content);
        owner.SizeChanged += OnViewportChanged;
    }

    private void OnViewportChanged(SizeChangedEventArgs _) => InvalidateMeasure();

    internal void Refresh(bool scheduleFrame = true)
    {
        var layoutChanged = false;
        var selected = current();
        if (!ReferenceEquals(inner, selected))
        {
            inner = selected; prefix = tail = collapse = 0;
            if (inner != null && !handlers.ContainsKey(inner))
            {
                var viewer = inner;
                void Changed()
                {
                    if (applyingOffset || !ReferenceEquals(inner, viewer)) return;
                    var expected = Math.Clamp(Snap(owner.VerticalOffset) - prefix, 0, SmoothScroll.Maximum(viewer));
                    if (Math.Abs(Snap(viewer.VerticalOffset) - expected) > HalfPixel)
                        owner.SetScrollOffsets(0, prefix + viewer.VerticalOffset);
                }
                void Wheel(MouseWheelEventArgs args)
                {
                    if (args.Handled || args.Delta.Y == 0) return;
                    args.Handled = scroll(args);
                }
                viewer.ScrollChanged += Changed; viewer.MouseWheel += Wheel;
                handlers.Add(viewer, (Changed, Wheel));
            }
            layoutChanged = true;
        }
        if (inner != null)
        {
            inner.CornerRadius = 0;
            prefix = Snap(Math.Max(0, inner.Bounds.Y - content.Bounds.Y));
            tail = Snap(Math.Max(0, content.Bounds.Bottom - inner.Bounds.Bottom));
            if (VerticalBar(inner) is { } bar) { bar.Opacity = 0; bar.IsHitTestVisible = false; }
        }
        var nextCollapse = inner == null ? 0 : Math.Min(Snap(owner.VerticalOffset), prefix);
        if (Math.Abs(collapse - nextCollapse) > .001) { collapse = nextCollapse; layoutChanged = true; }
        var next = ContentExtent();
        if (Math.Abs(extent - next) > HalfPixel) { extent = next; layoutChanged = true; }
        // A descendant can request another arrange while an ancestor is still
        // completing this pass. The ancestor then clears its own dirty flag.
        // Reissue that pending request at the frame boundary, including when
        // the content extent has not changed and no animation will wake us.
        if (!layoutChanged && !IsMeasureDirty && !IsArrangeDirty) return;
        if (layoutChanged) InvalidateMeasure();
        else if (IsMeasureDirty) owner.InvalidateMeasure();
        else owner.InvalidateArrange();
        // When called after rendering, commit the updated extent on a new
        // dispatcher turn even if playback and other animations are idle.
        if (!scheduleFrame || layoutFrameQueued) return;
        layoutFrameQueued = true;
        Application.Current.Dispatcher!.BeginInvoke(() =>
        {
            layoutFrameQueued = false;
            if (FindVisualRoot() is Window window) window.InvalidateVisual();
        });
    }

    private double ContentExtent()
    {
        if (inner == null) return owner.ActualHeight;
        double height;
        if (Form is { } form) height = form.DesiredSize.Height;
        else
        {
            var maximum = SmoothScroll.Maximum(inner);
            height = maximum + inner.ViewportHeight;
            if (maximum <= 0 && inner.Content is FrameworkElement element)
                height = Math.Min(height, Math.Min(inner.DesiredSize.Height, element.DesiredSize.Height));
        }
        var total = Snap(prefix + height + tail + trailingSpace());
        // Independent pixel rounding of the heading/list/footer can leave a
        // sub-DIP remainder on a page that otherwise fits its viewport.
        return total <= owner.ActualHeight + 1 ? owner.ActualHeight : total;
    }

    private static ScrollBar? VerticalBar(ScrollViewer viewer)
    {
        ScrollBar? result = null;
        ((IVisualTreeHost)viewer).VisitChildren(element =>
        {
            if (element is not ScrollBar { Orientation: Orientation.Vertical } bar) return true;
            result = bar; return false;
        });
        return result;
    }

    /// <inheritdoc/>
    protected override Size MeasureContent(Size availableSize)
    {
        var height = owner.ActualHeight > 0 ? owner.ActualHeight : 840;
        content.Measure(new Size(Math.Min(availableSize.Width, maximumContentWidth()), height + collapse));
        // An expanding form has a finite measured height before Arrange updates
        // its scrollbar. Use it now so the outer viewport clamps in the same frame.
        if (Form != null) extent = ContentExtent();
        return new Size(availableSize.Width, Math.Max(height, extent));
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        // Use the actual arranged position. The observable offset isn't
        // published until after this pass when a new viewport clamps it.
        var offset = Snap(Math.Max(0, owner.Bounds.Y - Bounds.Y));
        var form = Form;
        var maximum = form != null
            ? Math.Max(0, Snap(form.DesiredSize.Height) - inner!.ViewportHeight)
            : inner == null ? 0 : SmoothScroll.Maximum(inner);
        var desired = Math.Clamp(offset - prefix, 0, maximum);
        // The final breathing room scrolls with the page. Mid-list viewports
        // reach the player, so rows pass through the fade instead of a blank gutter.
        var endShift = inner == null ? 0 : Math.Max(0, offset - prefix - maximum);
        // For a resizing form the measured collapse can be one frame behind
        // the clamped offset. Split this frame's offset between both viewers.
        var shift = form != null ? offset - desired : collapse + endShift;
        // Keep measurement in MeasureContent. Remeasuring the rounded width here
        // can oscillate at fractional DPI. Refresh reconciles changes at the frame boundary.
        var width = Math.Min(finalSize.Width, maximumContentWidth());
        // The inner viewer also raises ScrollChanged when Arrange clamps its
        // offset against a new extent. That layout correction must not jump
        // the outer viewport back to an intermediate offset.
        applyingOffset = true;
        try
        {
            if (inner != null && (Math.Abs(Snap(inner.VerticalOffset) - desired) > HalfPixel || inner.HorizontalOffset != 0))
                inner.SetScrollOffsets(0, desired);
            applyingOffset = form != null || keepOffsetDuringLayout();
            content.Arrange(new Rect(Bounds.X + (finalSize.Width - width) / 2, Bounds.Y + offset - shift,
                width, owner.ActualHeight + collapse));
        }
        finally { applyingOffset = false; }
        return finalSize;
    }

    /// <inheritdoc/>
    protected override void OnDispose()
    {
        owner.SizeChanged -= OnViewportChanged;
        foreach (var (viewer, handler) in handlers)
        { viewer.ScrollChanged -= handler.Changed; viewer.MouseWheel -= handler.Wheel; }
        base.OnDispose();
    }
}
