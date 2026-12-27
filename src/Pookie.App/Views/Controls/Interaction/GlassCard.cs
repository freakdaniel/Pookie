using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

// A resizable glass surface for content cards and native multiline editors.
internal class GlassCard : ContentControl
{
    private readonly GlassSheenRaster sheen = new();
    private readonly BoxShadowRaster shadow = new(6, 2, Color.FromArgb(90, 0, 0, 0));
    private readonly Color? underlay;
    private readonly AnimationClock motion = new(TimeSpan.FromMilliseconds(180), Easing.CubicBezier(.2, 0, 0, 1));
    private double emphasis, from, target;
    private bool emphasized;
    private LiveGlassBackdrop? popupBackdrop;
    internal long PopupBackdropPaintVersion { get; set; }
    internal long PopupOpticsPaintVersion { get; set; }
    internal void DrawLiveGlass(IGraphicsContext context) => popupBackdrop?.Draw(this, context, presented: true);
    internal void UseLiveBackdrop(LiveGlassBackdrop backdrop)
    { popupBackdrop?.Unregister(this); popupBackdrop = backdrop; backdrop.Register(this); InvalidateVisual(); }
    internal bool HoverEnabled { get; init; } = true;
    internal bool ShadowEnabled { get; init; } = true;
    internal bool CacheShadow { get; init; }
    internal Func<bool>? ResizeInProgress { get; init; }
    internal int ReflectionRasterizations => sheen.Rasterizations;
    internal IImage? OpticalImage => popupBackdrop?.OpticalImage(this);
    internal bool IsOpticsCurrent => popupBackdrop?.IsOpticsCurrent(this) == true;

    internal GlassCard(Color? underlay = null)
    {
        this.underlay = underlay;
        CornerRadius = 20; BorderThickness = 0; Background = GlassSheen.Surface;
        Transitions = [Transition.Create(Control.BackgroundProperty, 180)];
        motion.TickCallback = value => { emphasis = from + (target - from) * value; InvalidateVisual(); };
        MouseEnter += _ => Refresh(); MouseLeave += _ => Refresh();
    }

    internal GlassCard Child(FrameworkElement content) { Content = content; return this; }
    internal void SetEmphasized(bool value) { emphasized = value; Refresh(); }
    private void Refresh()
    {
        var next = emphasized ? 1 : HoverEnabled && IsMouseOver ? .45 : 0;
        if (next == target) return;
        motion.Stop(); from = emphasis; target = next;
        if (FindVisualRoot() is Window) motion.Start(); else { emphasis = next; InvalidateVisual(); }
    }

    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        if (ShadowEnabled) shadow.Draw(context, Bounds, CornerRadius, (byte)(65 + emphasis * 25) / 90d,
            cache: CacheShadow || ResizeInProgress != null);
        if (popupBackdrop != null && !WindowPresentation.IsRecording(context))
            popupBackdrop.Draw(this, context, presented: false);
        if (popupBackdrop == null)
        {
            // Drawers keep the shared translucent finish without leaking underlying text.
            if (underlay is { } color) context.FillRoundedRectangle(Bounds, CornerRadius, CornerRadius, color);
            base.OnRender(context);
        }
        RenderGlassBackground(context);
        var corners = new CornerRadius(CornerRadius);
        // A height-animated surface retains its fixed-size corner patches even
        // after settling; only their flat middle stretches with the layout.
        sheen.Draw(context, Bounds, corners, emphasis, GetDpi() / 96d, reuseHeight: ResizeInProgress != null);
    }

    /// <summary>Draws the surface behind the glass card content</summary>
    /// <param name="context">Drawing surface for the card</param>
    protected virtual void RenderGlassBackground(IGraphicsContext context) { }

    /// <inheritdoc/>
    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);
        if (newRoot == null) { motion.Stop(); emphasis = target; sheen.Dispose(); shadow.Dispose(); }
    }

    /// <inheritdoc/>
    protected override void OnDispose() { popupBackdrop?.Unregister(this); motion.Stop(); sheen.Dispose(); shadow.Dispose(); base.OnDispose(); }
}
