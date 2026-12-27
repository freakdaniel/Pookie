using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Animation;

namespace Pookie.App;

internal sealed class ChatColumns(FrameworkElement inbox, FrameworkElement thread, Action<bool> compactChanged) : Panel
{
    internal const double SidebarWidth = 360;
    internal const double ColumnGap = 16;
    internal const double ReadingWidth = 696;
    // Round size independently from position. Rounding the two moving edges
    // of a 360 DIP panel at 110 DPI otherwise alternates between 412/413 px.
    internal static double SnapPixel(double value, double scale) => Math.Round(value * scale) / scale;
    private const double CompactWidth = 760;
    private bool compact, panelOpen, panelVisible, docked;
    private double reveal, revealStart;
    private readonly AnimationClock panelAnimation = new(TimeSpan.FromMilliseconds(280), Easing.CubicBezier(.4, 0, .2, 1));
    private FrameworkElement? details;
    private readonly Border outsideClickLayer = new Border().Background(Color.Transparent).BorderThickness(0).CornerRadius(0).Padding(0);
    internal Action? CloseDetails;
    internal Action? GeometryChanged;
    internal FrameworkElement? OverlayHeader;
    internal bool Animating => panelAnimation.IsRunning;
    internal double Reveal => reveal;
    // Let the history scrollbar use the gap beside docked details while the
    // reading column and floating controls keep their original position.
    internal double ScrollGutter => docked ? ColumnGap * reveal : 0;
    internal bool Selected
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateMeasure();
        }
    }

    internal bool DetailsOpen
    {
        get => panelOpen;
        set
        {
            if (panelOpen == value) return;
            panelAnimation.Stop();
            panelOpen = value;
            panelVisible = true;
            revealStart = reveal;
            outsideClickLayer.IsHitTestVisible = value;
            UpdateDetails();
            panelAnimation.Start();
            InvalidateMeasure();
        }
    }

    private void UpdateDetails()
    {
        if (details == null) return;
        details.Opacity = reveal;
        details.IsHitTestVisible = panelOpen && reveal > .7;
    }

    private void AnimateDetails(double progress)
    {
        var target = panelOpen ? 1d : 0d;
        reveal = revealStart + (target - revealStart) * progress;
        UpdateDetails();
        GeometryChanged?.Invoke();
        InvalidateMeasure();
    }

    private void FinishDetailsAnimation()
    {
        reveal = panelOpen ? 1 : 0;
        panelVisible = panelOpen;
        GeometryChanged?.Invoke();
        InvalidateMeasure();
    }

    internal void ResetDetails()
    {
        panelAnimation.Stop();
        panelOpen = panelVisible = false;
        reveal = 0;
        details?.IsVisible = false;
        UpdateDetails();
        outsideClickLayer.IsVisible = outsideClickLayer.IsHitTestVisible = false;
        InvalidateMeasure();
    }

    internal ChatColumns Initialize()
    {
        panelAnimation.TickCallback = AnimateDetails;
        panelAnimation.CompletedCallback = FinishDetailsAnimation;
        Add(inbox);
        Add(thread);
        return this;
    }

    internal void SetDetails(FrameworkElement element)
    {
        details = element;
        Add(outsideClickLayer);
        Add(element);
        outsideClickLayer.OnMouseDown(e =>
        {
            if (e.Button != MouseButton.Left) return;
            e.Handled = true;
            CloseDetails?.Invoke();
        });
    }
    /// <inheritdoc/>
    protected override Size MeasureContent(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 1000;
        var narrow = width < CompactWidth;
        if (compact != narrow) { compact = narrow; compactChanged(compact); }
        var center = compact ? width : Math.Max(0, width - SidebarWidth - ColumnGap);
        // Dock only when the complete reading column fits. Otherwise the drawer
        // overlays an unchanged conversation instead of narrowing its messages.
        docked = panelVisible && !compact && center - SidebarWidth - ColumnGap + 96d / GetDpi() >= ReadingWidth;
        inbox.IsVisible = !compact || !Selected;
        thread.IsVisible = !compact || Selected;
        if (inbox.IsVisible) inbox.Measure(new Size(compact ? width : SidebarWidth, availableSize.Height));
        if (thread.IsVisible) thread.Measure(new Size(Math.Max(0, center - (docked ? SidebarWidth * reveal : 0)), availableSize.Height));
        outsideClickLayer.IsVisible = panelVisible && !docked;
        if (outsideClickLayer.IsVisible) outsideClickLayer.Measure(new Size(width, availableSize.Height));
        details?.IsVisible = panelVisible;
        if (panelVisible)
            details?.Measure(new Size(SnapPixel(Math.Min(SidebarWidth, center), GetDpi() / 96d), availableSize.Height));
        return new Size(width, double.IsFinite(availableSize.Height) ? availableSize.Height : 600);
    }
    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var start = compact ? Bounds.X : Bounds.X + SidebarWidth + ColumnGap;
        var center = compact ? finalSize.Width : Math.Max(0, finalSize.Width - SidebarWidth - ColumnGap);
        var room = Math.Max(0, center - (docked ? SidebarWidth * reveal : 0));
        if (inbox.IsVisible) inbox.Arrange(new Rect(Bounds.X, Bounds.Y, compact ? finalSize.Width : SidebarWidth, finalSize.Height));
        if (thread.IsVisible) thread.Arrange(new Rect(start, Bounds.Y, room, finalSize.Height));
        if (outsideClickLayer.IsVisible) outsideClickLayer.Arrange(new Rect(start, Bounds.Y, center, finalSize.Height));
        var scale = GetDpi() / 96d;
        var detailsWidth = SnapPixel(Math.Min(SidebarWidth, center), scale);
        var detailsX = SnapPixel(Bounds.Right - detailsWidth + (detailsWidth + ColumnGap) * (1 - reveal), scale);
        if (panelVisible && details != null) details.Arrange(new Rect(detailsX, Bounds.Y, detailsWidth, finalSize.Height));
        return finalSize;
    }
    /// <inheritdoc/>
    protected override ChildClip? GetChildClip(UIElement child) => new(Bounds);
    /// <inheritdoc/>
    protected override UIElement? OnHitTest(Point point)
    {
        // The transparent outside-click layer dismisses from the history, but
        // must not turn a click on the already-open profile header into Close.
        // Search uses a separate overlapping subtree, so route through thread.
        if (outsideClickLayer.IsVisible && OverlayHeader is { } header && header.Bounds.Contains(point))
        {
            if (details?.HitTest(point) is { } detailsHit) return detailsHit;
            if (thread.HitTest(point) is { } headerHit) return headerHit;
        }
        return base.OnHitTest(point);
    }
    /// <inheritdoc/>
    protected override void OnDispose() { panelAnimation.Stop(); GeometryChanged = null; base.OnDispose(); }
}
