using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

// Keep the visible background in one property slot. Changing named styles in
// MewUI 0.22 can snap their setters before the new state's transition starts.
internal sealed class MaterialTrackButton : Button
{
    private readonly GlassGeometry geometry = new();
    private Color? target;
    private bool passive;
    private bool suppressStateLayer;
    internal void SuppressStateLayer() { suppressStateLayer = true; RefreshSurface(true); }
    internal void SetPassive(bool value)
    {
        passive = value; IsHitTestVisible = !value; RefreshSurface(true);
    }
    /// <inheritdoc/>
    protected override void OnClick() { if (!passive) base.OnClick(); }

    private (Color Surface, Color Foreground)? palette;
    private bool coloredGlass, accentStateLayer;
    private double accentState, accentStateFrom, accentStateTarget;
    internal int AccentRasterizations => tintedGlass?.Rasterizations ?? 0;
    internal void UseGlassAccentStateLayer() => accentStateLayer = true;
    internal Color? GlassAccentSurface => coloredGlass ? palette?.Surface : null;
    internal void GlassAccent(Color? surface, Color foreground)
    {
        coloredGlass = surface != null;
        palette = surface is { } color ? (color, foreground) : null;
        RefreshSurface();
        InvalidateVisual();
    }
    private bool pending, pendingHot, snapNext;
    private Color surfaceFrom;
    private Color glassTint, glassTintFrom, glassTintTarget;
    private readonly AnimationClock surfaceClock = new(TimeSpan.FromMilliseconds(240), Easing.CubicBezier(.2, 0, 0, 1));
    private bool connected, groupStart;
    private bool glassFinish;
    private bool cardGlassFallback;
    internal bool RetainDecorationOnDetach { get; set; }
    internal SharedGlassSheenRaster? SharedSheen { get; set; }
    private Action? invalidateDecoration;
    private bool lightGlass, listStateLayer;
    internal bool BakeGlyphOpacity { get; set; }
    private readonly GlassSheenRaster sheen = new();
    private TintedGlassRaster? tintedGlass;
    private LiquidGlassLens? lens;
    private CoverGlassBackdrop? glassBackdrop;
    private OverlayButtonBackdrop? overlayBackdrop;
    internal bool HasOverlayBlur => overlayBackdrop?.Ready == true;
    internal Rect OverlayBlurBounds => overlayBackdrop?.CaptureBounds ?? default;
    internal void UseOverlayBackdrop(FrameworkElement overlay, Action<IGraphicsContext> draw)
    {
        overlayBackdrop?.Dispose();
        overlayBackdrop = new(this, overlay, draw);
        overlayBackdrop.Attach(FindVisualRoot() as Window);
    }
    internal void UseGlassFinish() => glassFinish = true;
    internal void UseCardGlassFallback() => cardGlassFallback = true;
    internal void UseLightGlassFinish() { lightGlass = glassFinish = true; RefreshSurface(true); }
    internal void UseListStateLayer() { listStateLayer = true; surfaceClock.Duration = TimeSpan.FromMilliseconds(150); RefreshSurface(true); }
    internal void AttachGlassBackdrop(CoverGlassBackdrop? backdrop)
    {
        if (!glassFinish) return;
        glassBackdrop?.Changed -= InvalidateVisual;
        lens?.Dispose();
        glassBackdrop = backdrop;
        backdrop?.Changed += InvalidateVisual;
        InvalidateVisual();
    }
    private double innerCorner = 8, shapeFrom, shapeTarget = 8;
    private readonly AnimationClock shapeClock = new(TimeSpan.FromMilliseconds(180), Easing.CubicBezier(.2, 0, 0, 1));
    internal bool IsConnected => connected;
    internal CornerRadius ConnectedCorners => groupStart
        ? new(CornerRadius, innerCorner, innerCorner, CornerRadius)
        : new(innerCorner, CornerRadius, CornerRadius, innerCorner);

    internal MaterialTrackButton()
    {
        // Own the colour animation: straight RGBA transitions briefly make the
        // translucent white glass opaque before it has acquired its selected tint.
        Transitions = [];
        surfaceClock.TickCallback = amount =>
        {
            accentState = accentStateFrom + (accentStateTarget - accentStateFrom) * amount;
            glassTint = BlendSurface(glassTintFrom, glassTintTarget, amount);
            Background = BlendSurface(surfaceFrom, target!.Value, amount);
        };
    }

    private static Color BlendSurface(Color from, Color to, double amount)
    {
        if (amount <= 0) return from;
        if (amount >= 1) return to;
        var alpha = from.A + (to.A - from.A) * amount;
        if (alpha <= 0) return Color.Transparent;
        // Interpolate premultiplied channels so the visible colour follows a
        // direct path over any artwork, including during interrupted transitions.
        byte Channel(byte start, byte end) => (byte)Math.Clamp(Math.Round(
            (start * from.A * (1 - amount) + end * to.A * amount) / alpha), 0, 255);
        return Color.FromArgb((byte)Math.Round(alpha), Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
    }

    internal void Variant(string variant)
    {
        StyleName = variant;
        RefreshSurface(snapNext); RefreshShape(snapNext); snapNext = false;
    }

    internal void Palette(Color surface, Color foreground)
    {
        palette = (surface, foreground);
        RefreshSurface();
    }

    internal void Connect(bool start)
    {
        connected = true; groupStart = start;
        shapeClock.TickCallback = amount => { innerCorner = shapeFrom + (shapeTarget - shapeFrom) * amount; InvalidateVisual(); };
        RefreshShape(true);
    }

    internal void Disconnect() { shapeClock.Stop(); connected = false; InvalidateVisual(); }

    private void RefreshShape(bool snap = false)
    {
        if (!connected) return;
        var next = StyleName is TrackButtons.Selected or TrackButtons.Reposted ? CornerRadius : 8;
        if (shapeTarget == next && !snap) return;
        shapeClock.Stop(); shapeTarget = next;
        if (snap || FindVisualRoot() is not Window) { innerCorner = next; InvalidateVisual(); return; }
        shapeFrom = innerCorner; shapeClock.Start();
    }

    internal void SnapNextChange() => snapNext = true;

    internal void Availability(bool available, bool waiting)
    {
        if (waiting && !pending)
        {
            pendingHot = IsMouseOver; pending = true;
            // Pending requests still reject input, but never flash a disabled
            // colour/opacity between the inactive and active states.
            Opacity = 1;
        }
        IsEnabled = available;
        if (!waiting && pending)
        {
            pending = false; ClearLocalValue(UIElement.OpacityProperty);
        }
        RefreshSurface();
    }

    private void RefreshSurface(bool snap = false)
    {
        if (Content is UIElement ink)
        {
            var dimmed = !IsEffectivelyEnabled && !pending;
            ink.Opacity = BakeGlyphOpacity && ink is Image glyph && TrackButtons.TrySetBakedGlyphOpacity(glyph, dimmed)
                ? 1 : dimmed ? .38 : 1;
        }
        var variant = StyleName;
        if (variant == null) return;
        var surface = palette?.Surface ?? TrackButtons.Surface(variant);
        var foreground = palette?.Foreground ?? TrackButtons.Foreground(variant);
        var hot = !suppressStateLayer && !passive && (pending ? pendingHot : IsEnabled && IsMouseOver);
        // Connected toggles animate directly between selection states. A separate
        // pressed colour/shape would introduce a detour during that transition.
        var pressed = !suppressStateLayer && !passive && !connected && !pending && IsEnabled && IsPressed;
        var next = pressed ? TrackButtons.PressedColor(surface, foreground) : hot ? TrackButtons.HoverColor(surface, foreground) : surface;
        if (lightGlass && variant == TrackButtons.Glass)
            next = Color.FromArgb((byte)(IsEnabled && IsPressed ? 56 : hot ? 44 : 32), 255, 255, 255);
        if (listStateLayer && variant == TrackButtons.Text)
            next = Color.FromArgb((byte)(IsEnabled && IsPressed ? 32 : hot ? 22 : 0), 255, 255, 255);
        if (target == next && !snap) return;
        var first = target == null;
        surfaceClock.Stop();
        surfaceFrom = Background;
        accentStateFrom = accentState;
        accentStateTarget = pressed ? .12 : hot ? .08 : 0;
        glassTintFrom = glassTint;
        // Explicit light glass already has its own white resting, hover and pressed tints.
        glassTintTarget = variant != TrackButtons.Glass ? Color.FromArgb(160, next.R, next.G, next.B)
            : lightGlass ? next : GlassSheen.LightControlTint(next);
        target = next;
        if (first || snap || FindVisualRoot() is not Window) { accentState = accentStateTarget; glassTint = glassTintTarget; Background = next; }
        else surfaceClock.Start();
    }

    /// <inheritdoc/>
    protected override void OnMewPropertyChanged(MewProperty property)
    {
        base.OnMewPropertyChanged(property);
        if (property == IsMouseOverProperty && pending) pendingHot = IsMouseOver;
        if (property == IsMouseOverProperty || property == IsPressedProperty || property == IsEnabledProperty)
        { RefreshSurface(); RefreshShape(); }
    }

    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        RefreshSurface();
        // Only disabled ink changes the caller's state. A native Restore on
        // every ordinary button is measurable while scrolling dense lists.
        if (IsEffectivelyEnabled || pending) { DrawSurface(context); return; }
        context.Save();
        try
        {
            context.GlobalAlpha *= .38f;
            DrawSurface(context);
        }
        finally { context.Restore(); }
    }

    private void DrawSurface(IGraphicsContext context)
    {
        if (coloredGlass)
        {
            var bounds = GetSnappedBorderBounds(Bounds);
            var corners = connected ? ConnectedCorners : new CornerRadius(CornerRadius);
            var finish = tintedGlass ??= new();
            finish.DrawShadow(context, bounds, CornerRadius);
            if (overlayBackdrop is { Ready: true }) overlayBackdrop.Draw(context, bounds, CornerRadius);
            glassBackdrop?.Draw(context, bounds, corners, geometry.Get(bounds, corners), lens ??= new(), GetDpi() / 96d, invalidateDecoration ??= InvalidateVisual);
            // Keep the expensive optical rim raster fixed. Hover/press animate a
            // cheap GPU state layer over the same blue glass pigment.
            finish.Draw(context, bounds, corners, accentStateLayer ? palette!.Value.Surface : Background, GetDpi() / 96d);
            if (accentStateLayer && accentState > 0 && palette is { } ink)
                context.FillPath(geometry.Get(bounds, corners),
                    Color.FromArgb((byte)Math.Round(255 * accentState), ink.Foreground.R, ink.Foreground.G, ink.Foreground.B));
            return;
        }
        if (overlayBackdrop is { Ready: true })
        {
            var bounds = GetSnappedBorderBounds(Bounds);
            overlayBackdrop.Draw(context, bounds, CornerRadius);
            context.FillRoundedRectangle(bounds, CornerRadius, CornerRadius, glassTint);
        }
        else if (glassBackdrop != null || cardGlassFallback && StyleName == TrackButtons.Glass)
        {
            var bounds = GetSnappedBorderBounds(Bounds);
            var corners = connected ? ConnectedCorners : new CornerRadius(CornerRadius);
            // Scrolling only moves the button. Keep its geometry and lens
            // in local coordinates so both remain usable on the next frame.
            var local = OperatingSystem.IsWindows() && RetainDecorationOnDetach;
            var origin = local ? bounds.Position : Point.Zero;
            if (local) context.Save();
            try
            {
                if (local)
                {
                    context.Translate(origin.X, origin.Y);
                    bounds = new Rect(0, 0, bounds.Width, bounds.Height);
                }
                var shape = geometry.Get(bounds, corners);
                glassBackdrop?.Draw(context, bounds, corners, shape, lens ??= new(), GetDpi() / 96d, invalidateDecoration ??= InvalidateVisual, origin);
                context.FillPath(shape, glassTint);
            }
            finally { if (local) context.Restore(); }
        }
        else if (connected)
            DrawBackgroundAndBorder(context, GetSnappedBorderBounds(Bounds), Background, BorderBrush, new Thickness(BorderThickness), ConnectedCorners);
        else base.OnRender(context);
        if (glassFinish)
        {
            var bounds = GetSnappedBorderBounds(Bounds);
            var corners = connected ? ConnectedCorners : new CornerRadius(CornerRadius);
            var scale = GetDpi() / 96d;
            if (shapeClock.IsRunning || SharedSheen?.TryDraw(context, bounds, corners, scale, invalidateDecoration ??= InvalidateVisual) != true)
                sheen.Draw(context, bounds, corners, .35, scale);
        }
    }

    /// <inheritdoc/>
    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);
        overlayBackdrop?.Attach(newRoot as Window);
        if (newRoot == null)
        {
            surfaceClock.Stop(); shapeClock.Stop();
            if (target is { } color) Background = color;
            glassTint = glassTintTarget; innerCorner = shapeTarget;
            lens?.Dispose();
            if (!RetainDecorationOnDetach) { sheen.Dispose(); tintedGlass?.Dispose(); }
        }
    }

    /// <inheritdoc/>
    protected override void OnDispose()
    {
        surfaceClock.Stop(); shapeClock.Stop();
        overlayBackdrop?.Dispose(); overlayBackdrop = null;
        ReleaseDecorationResources();
        glassBackdrop?.Changed -= InvalidateVisual;
        base.OnDispose();
    }

    internal void ReleaseDecorationResources()
    { lens?.Dispose(); sheen.Dispose(); tintedGlass?.Dispose(); }
}
