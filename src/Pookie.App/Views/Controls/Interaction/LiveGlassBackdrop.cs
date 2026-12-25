using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Filters;

namespace Pookie.App;

// Capture in the window's paint order, before the glass and its foreground.
// Repainting any part of the sample must clear and paint its entire footprint.
internal sealed class LiveGlassBackdrop(FrameworkElement surface, Action<IGraphicsContext, Element> renderBehind,
    ChatPopupLayer? popup = null, Color? tint = null, Func<Rect>? captureArea = null, double maximumSampleSide = 512,
    double sampleDensity = .5, bool reuseStrip = false, Func<bool>? deferResizeCapture = null,
    bool staticBackdrop = false, Func<bool>? resizing = null, Func<int?>? sourceVersion = null) : IDisposable
{
    private static readonly HashSet<LiveGlassBackdrop> active = [];
    private static readonly HashSet<Window> warming = [];
    private static long damagePass;
    private long expandedPass;
    private readonly float[] parameters = new float[4 + GlassShader.MaxCards * 5];
    private ShaderFilter? filter;
    private IImage? optical;
    private bool shaderUnavailable;
    private readonly Dictionary<Control, CardInk> cards = [];
    private const double Halo = 40;
    private Window? window;
    private DialogSnapshot? sample;
    private Rect sampleArea;
    private Rect capturedBounds;
    private Rect resizeBounds;
    private Size captureViewport;
    private double captureDpi;
    private bool capturing;
    private bool holdResizeCapture;
    private bool translationInProgress;
    internal long Version { get; private set; }
    internal long OpticalPaints { get; private set; }
    internal int OpticalAllocations { get; private set; }
    internal IImage? OpticalImage(GlassCard card) => IsOpticsCurrent(card) ? optical : null;
    internal bool IsOpticsCurrent(GlassCard card) => cards.TryGetValue(card, out var ink) &&
        ink.Version == Version && ink.PaintedBounds == PresentedBounds(card.Bounds);
    internal bool Ready => sample != null && (capturedBounds == SampleBounds || resizeBounds == SampleBounds);
    private int? capturedSourceVersion;
    private bool sourceUnchanged;
    private bool CanReuseStaticSample => (staticBackdrop || sourceUnchanged ||
        capturedSourceVersion is { } version && sourceVersion?.Invoke() == version) &&
        Ready && capturedBounds == SampleBounds &&
        window is { } owner && captureViewport == owner.ClientSize && captureDpi == owner.DpiScale;
    internal bool HasGpuOptics => Ready && optical != null;
    internal Rect CaptureBounds => Ready ? capturedBounds : Rect.Empty;
    private Rect SurfaceBounds => popup?.SurfaceBounds ?? captureArea?.Invoke() ?? surface.Bounds;
    private Rect SampleBounds => SurfaceBounds.Inflate(Halo, Halo);
    private Color Tint => tint ?? Color.FromArgb(174, 22, 22, 27);
    private bool Visible
    {
        get
        {
            for (Element? ancestor = surface; ancestor is UIElement element; ancestor = ancestor.Parent)
                if (!element.IsVisible || element.Opacity <= 0) return false;
            return true;
        }
    }
    internal void Register(Control card) { cards.Add(card, new()); filter = null; }
    internal void Unregister(Control card) { cards.Remove(card); filter = null; }

    internal static void WarmWindow(Window owner)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return;
        warming.Add(owner);
        WindowPresentation.EnableLiveGlass(true);
        owner.Closed += () =>
        {
            if (warming.Remove(owner)) ReleaseHooksIfIdle();
        };
    }

    internal static void WarmInFrame(Window owner, IGraphicsContext frame)
    {
        if (!warming.Remove(owner)) return;
        try
        {
            if (OperatingSystem.IsLinux())
            {
                if (OpenGlBackdropCopy.GetCurrentContext() == 0) return;
                Pookie.Logging.AppLog.For("Pookie.Display").Information("OpenGL GPU {Renderer}", OpenGlBackdropCopy.Renderer);
            }
            const int width = 67, height = 53;
            var bounds = new Rect(0, 0, width, height);
            using var warm = new DialogSnapshot(owner.GraphicsFactory, bounds, 1);
            if (!warm.CopyBackdrop(frame, bounds)) warm.Capture(static _ => { }, PopupAppearance.AppBackground);
            Span<float> values = stackalloc float[4 + GlassShader.MaxCards * 5];
            values.Clear();
            values[6] = width; values[7] = height;
            if (GlassShader.Create(values) is { } shader) warm.PaintGlass(shader);
        }
        catch (NotSupportedException error)
        {
            Pookie.Logging.AppLog.For("Pookie.Rendering").Warning(error, "GPU popup refraction unavailable");
        }
        finally { ReleaseHooksIfIdle(); }
    }

    private static void ReleaseHooksIfIdle()
    {
        if (active.Count == 0 && warming.Count == 0) WindowPresentation.EnableLiveGlass(false);
    }

    internal void Reset()
    {
        capturedBounds = resizeBounds = Rect.Empty;
        sourceUnchanged = false;
    }

    internal bool ReuseForResizedFrame()
    {
        if (window == null || sample == null || capturedBounds.IsEmpty || Math.Abs(captureDpi - window.DpiScale) > .0001 ||
            SurfaceBounds.IsEmpty) return false;
        resizeBounds = SampleBounds;
        captureViewport = window.ClientSize;
        holdResizeCapture = true;
        return true;
    }

    internal void ResumeCapture() => holdResizeCapture = false;

    internal void SetTranslationInProgress(bool moving)
    {
        if (translationInProgress == moving) return;
        translationInProgress = moving;
        if (!moving) surface.InvalidateVisual();
    }

    private static Rect SamplePixels(Rect bounds, Size client, double dpi)
    {
        var left = Math.Max(0, Math.Floor(bounds.X * dpi));
        var top = Math.Max(0, Math.Floor(bounds.Y * dpi));
        var right = Math.Min(Math.Round(client.Width * dpi), Math.Ceiling(bounds.Right * dpi));
        var bottom = Math.Min(Math.Round(client.Height * dpi), Math.Ceiling(bounds.Bottom * dpi));
        return right > left && bottom > top ? new Rect(left, top, right - left, bottom - top) : Rect.Empty;
    }

    private static Rect SampleDips(Rect pixels, double dpi) =>
        new(pixels.X / dpi, pixels.Y / dpi, pixels.Width / dpi, pixels.Height / dpi);

    internal void Attach(Window? source)
    {
        if (window == source) return;
        Dispose();
        window = source;
        if (source != null && cards.Count != 0 && active.Add(this) && active.Count == 1)
            WindowPresentation.EnableLiveGlass(true);
    }

    internal static void ExpandDamage(Window owner, IReadOnlyList<Rect> damage, Action<Rect> addDamage,
        List<Rect>? originals = null, List<UIElement?>? owners = null, bool fullyDirty = true)
    {
        // Check the original list before appending any expanded rectangles.
        // Once stale, a source stays stale until we actually capture it again,
        // even if the popup is clipped or not replayed for several frames.
        foreach (var backdrop in active)
            if (backdrop.window == owner && backdrop.sourceUnchanged &&
                (fullyDirty || originals == null || owners == null || !backdrop.OnlyForegroundChanged(owner, originals, owners)))
                backdrop.sourceUnchanged = false;
        if (damage.Count == 0) return;
        // A clipped or coalesced dirty rectangle can be fractionally smaller
        // than the requested bounds at non-integral DPI. Never rely on the
        // backend echoing our rectangle to terminate the overlap walk.
        var pass = ++damagePass;
        bool changed;
        do
        {
            changed = false;
            foreach (var backdrop in active)
            {
                if (backdrop.expandedPass == pass || backdrop.window != owner || backdrop.translationInProgress ||
                    !backdrop.Visible || backdrop.CanReuseStaticSample) continue;
                // Include the fractional edge pixels that a framebuffer copy
                // reads. Otherwise its source can still contain the old glass.
                var bounds = SampleDips(SamplePixels(backdrop.SampleBounds, owner.ClientSize, owner.DpiScale), owner.DpiScale);
                if (bounds.IsEmpty) continue;
                var intersects = false;
                for (var i = 0; i < damage.Count; ++i)
                {
                    var area = damage[i];
                    if (area.Contains(bounds)) { intersects = false; break; }
                    intersects |= bounds.IntersectsWith(area);
                }
                if (!intersects) continue;
                backdrop.expandedPass = pass;
                addDamage(bounds);
                changed = true;
            }
        } while (changed);
    }

    private bool OnlyForegroundChanged(Window owner, List<Rect> originals, List<UIElement?> owners)
    {
        if (!Visible || !Ready || captureViewport != owner.ClientSize || captureDpi != owner.DpiScale) return false;
        var bounds = SampleDips(SamplePixels(SampleBounds, owner.ClientSize, owner.DpiScale), owner.DpiScale);
        for (var i = 0; i < originals.Count; ++i)
        {
            if (!originals[i].IntersectsWith(bounds)) continue;
            // The layer and its children are painted after the backdrop copy.
            // An unowned dirty area can include a change behind the popup.
            Element? element = owners[i];
            while (element != null && element != surface) element = element.Parent;
            if (element == null) return false;
        }
        // Another live filter can change its output beyond the original
        // damage rectangle. Be conservative where their footprints overlap.
        foreach (var other in active)
            if (other != this && other.window == owner && other.Visible && other.SampleBounds.IntersectsWith(bounds))
                return false;
        return true;
    }

    internal void CaptureLive(IGraphicsContext context)
    {
        if (capturing || translationInProgress) return;
        if (resizing != null)
        {
            // Keep the captured scene texture; update the optical shape in the
            // same output surface on every frame, including the last one.
            if (resizing() && ReuseForResizedFrame())
            {
                PaintOptics();
                return;
            }
            if (holdResizeCapture) ResumeCapture();
        }
        if (holdResizeCapture || !Visible || popup is { Reveal: <= 0 } || SurfaceBounds.IsEmpty ||
            cards.Count == 0 || window?.Content is not { } root ||
            context.GetClipBoundsLocal() is { } clip && !clip.IntersectsWith(SampleBounds)) return;

        var owner = window;
        var requested = SampleBounds;
        var dpi = context.DpiScale;
        // A standalone startup screen has no changing content behind its glass.
        // Reuse its optical sample until the viewport, card geometry or DPI changes.
        var translatedStrip = reuseStrip && !context.GetTransform().IsIdentity;
        if (!translatedStrip && CanReuseStaticSample && captureDpi == dpi)
        {
            PaintOptics();
            return;
        }
        var resized = captureViewport != owner.ClientSize && captureDpi == dpi;
        captureViewport = owner.ClientSize;
        captureDpi = dpi;
        if (resized && resizeBounds.IsEmpty && sample != null && !capturedBounds.IsEmpty &&
            requested != capturedBounds && deferResizeCapture?.Invoke() == true)
        {
            // Present the new layout with the existing blurred image. Its
            // replacement needs a separate page replay and GPU filter pass.
            resizeBounds = requested;
            Application.Current.Dispatcher!.BeginInvoke(surface.InvalidateVisual);
            return;
        }
        var pixels = SamplePixels(requested, owner.ClientSize, dpi);
        if (pixels.IsEmpty) return;
        var bounds = SampleDips(pixels, dpi);
        var scale = Math.Min(dpi * sampleDensity, maximumSampleSide / Math.Max(bounds.Width, bounds.Height));

        capturing = true;
        try
        {
            var existing = sample?.Bounds ?? Rect.Empty;
            var reusable = reuseStrip && existing.X == bounds.X && existing.Y == bounds.Y &&
                existing.Height == bounds.Height && existing.Width >= bounds.Width;
            // Moving a popup or a toolbar changes the source pixels, but a
            // same-size capture can keep its Direct2D target and filter chain.
            reusable |= OperatingSystem.IsWindows() && existing.Size == bounds.Size;
            if (sample == null || (!reusable && existing != bounds) || sample.Scale != scale)
            {
                ReleaseSample();
                // The pinned header always starts at the client origin. Give
                // its Windows repaint surface spare columns so a resize does
                // not also recreate the renderer and blur filter surfaces.
                var capacity = reuseStrip
                    ? new Rect(bounds.X, bounds.Y, Math.Ceiling(bounds.Width / 256) * 256, bounds.Height) : bounds;
                sample = new(owner.GraphicsFactory, capacity, scale);
            }
            if (sampleArea.X != bounds.X || sampleArea.Y != bounds.Y) filter = null;
            sampleArea = new Rect(bounds.X, bounds.Y, sample.Bounds.Width, sample.Bounds.Height);
            var copied = context.GetTransform().IsIdentity && sample.CopyBackdrop(context, pixels);
            if (!copied)
            {
                sample.Capture(target =>
                {
                    if (sampleArea != sample.Bounds)
                        target.Translate(sample.Bounds.X - sampleArea.X, sample.Bounds.Y - sampleArea.Y);
                    target.SetClip(bounds);
                    renderBehind(target, root);
                }, PopupAppearance.AppBackground);
            }
            capturedSourceVersion = sourceVersion?.Invoke();
            // A capture redrawn into a separate surface (e.g. behind a
            // rounded clip) follows the same damage as a framebuffer copy.
            sourceUnchanged = OperatingSystem.IsWindows() && (popup != null || surface is ShellHeader or WaveCommentPreview);
            capturedBounds = requested;
            resizeBounds = Rect.Empty;
            Version++;
            PaintOptics();
        }
        finally { capturing = false; }
    }

    private void PaintOptics()
    {
        if (sample == null) return;
        var count = 0;
        var repaint = optical == null;
        var changed = filter == null;
        var source = sampleArea;
        var scale = sample.Scale;
        var tint = Tint;
        parameters[0] = tint.R / 255f; parameters[1] = tint.G / 255f;
        parameters[2] = tint.B / 255f; parameters[3] = tint.A / 255f;
        foreach (var (card, ink) in cards)
        {
            var bounds = card.IsVisible && !card.Bounds.IsEmpty ? PresentedBounds(card.Bounds) : Rect.Empty;
            changed |= ink.PaintedBounds != bounds || ink.Radius != card.CornerRadius;
            ink.PaintedBounds = bounds;
            ink.Radius = card.CornerRadius;
            if (bounds.IsEmpty) continue;
            repaint |= ink.Version != Version;
            if (count == GlassShader.MaxCards) { count++; break; }
            var i = 4 + 4 * count;
            parameters[i] = (float)((bounds.X - source.X) * scale);
            parameters[i + 1] = (float)((bounds.Y - source.Y) * scale);
            parameters[i + 2] = (float)(bounds.Width * scale);
            parameters[i + 3] = (float)(bounds.Height * scale);
            parameters[4 + 4 * GlassShader.MaxCards + count++] = (float)(card.CornerRadius * bounds.Width / card.Bounds.Width);
        }
        if (!repaint && !changed) return;
        optical = null;
        if (!shaderUnavailable && count is > 0 and <= GlassShader.MaxCards)
        {
            if (count < GlassShader.MaxCards) parameters[4 + 4 * count + 2] = 0;
            if (changed) filter = GlassShader.Create(parameters);
            if (filter != null)
            {
                var before = sample.GlassAllocations;
                try
                {
                    optical = sample.PaintGlass(filter);
                    OpticalAllocations += sample.GlassAllocations - before;
                    OpticalPaints++;
                    foreach (var ink in cards.Values) ink.Version = Version;
                    return;
                }
                catch (NotSupportedException error)
                {
                    shaderUnavailable = true;
                    Pookie.Logging.AppLog.For("Pookie.Rendering").Warning(error, "Glass shader unavailable. Using backdrop blur.");
                }
            }
        }
        sample.Blur(20);
    }

    internal void Draw(Control card, IGraphicsContext context, bool presented)
    {
        if (popup is { Reveal: <= 0 } || !cards.TryGetValue(card, out var ink) || card.Bounds.IsEmpty) return;
        var local = card.Bounds;
        var shape = ink.Geometry.Get(local, new CornerRadius(card.CornerRadius));
        if (translationInProgress || !Ready)
        {
            if (popup == null) context.FillPath(shape, Tint);
            return;
        }
        if (optical != null && ink.Version == Version)
        {
            // MewVG maps the entire texture to the brush destination. Translate
            // the common sample into this card's pre-animation coordinates.
            var painted = ink.PaintedBounds;
            if (painted.IsEmpty) return;
            var area = sampleArea;
            var sx = local.Width / painted.Width;
            var sy = local.Height / painted.Height;
            var destination = new Rect(local.X + (area.X - painted.X) * sx, local.Y + (area.Y - painted.Y) * sy,
                area.Width * sx, area.Height * sy);
            // Direct2D bitmap brushes take source coordinates in bitmap DIPs.
            // Using pixels here magnifies just the top-left part of a reduced capture.
            var bitmapScale = OperatingSystem.IsWindows() ? sample!.Scale : 1;
            var texture = new Rect(0, 0, optical.PixelWidth / bitmapScale, optical.PixelHeight / bitmapScale);
            context.FillPath(shape, ink.BrushFor(optical, texture, destination));
            if (presented && card is GlassCard surfaceCard)
            {
                surfaceCard.PopupBackdropPaintVersion = Version;
                surfaceCard.PopupOpticsPaintVersion = OpticalPaints;
            }
            return;
        }
        var image = sample!.Image;
        var imageBounds = sample.ImageBounds;
        if (sampleArea != sample.Bounds)
            imageBounds = new Rect(imageBounds.X + sampleArea.X - sample.Bounds.X, imageBounds.Y + sampleArea.Y - sample.Bounds.Y,
                imageBounds.Width, imageBounds.Height);
        if (!resizeBounds.IsEmpty)
        {
            var horizontal = resizeBounds.Width / capturedBounds.Width;
            var vertical = resizeBounds.Height / capturedBounds.Height;
            imageBounds = new Rect(resizeBounds.X + (imageBounds.X - capturedBounds.X) * horizontal,
                resizeBounds.Y + (imageBounds.Y - capturedBounds.Y) * vertical,
                imageBounds.Width * horizontal, imageBounds.Height * vertical);
        }
        var visual = PresentedBounds(local);
        var scale = visual.Width / local.Width;
        // Convert window coordinates back to card coordinates before the
        // compositor applies the reveal transform to the card and its ink.
        var sampleX = local.X + (imageBounds.X - visual.X) / scale;
        var sampleY = local.Y + (imageBounds.Y - visual.Y) / scale;
        var centerX = local.X + local.Width / 2;
        var centerY = local.Y + local.Height / 2;
        var magnifyX = 1 + Math.Min(4, local.Width * .1) * 2 / local.Width;
        var magnifyY = 1 + Math.Min(4, local.Height * .1) * 2 / local.Height;
        var warped = new Rect(centerX + (sampleX - centerX) * magnifyX,
            centerY + (sampleY - centerY) * magnifyY,
            imageBounds.Width * magnifyX / scale, imageBounds.Height * magnifyY / scale);
        var source = new Rect(0, 0, image.PixelWidth / sample.Scale, image.PixelHeight / sample.Scale);
        context.FillPath(shape, ink.BrushFor(image, source, warped));
        context.FillPath(shape, Tint);
        if (presented && card is GlassCard fallbackCard) fallbackCard.PopupBackdropPaintVersion = Version;
    }

    private Rect PresentedBounds(Rect bounds) => popup?.PresentedBounds(bounds) ?? bounds;

    private void ReleaseSample()
    {
        foreach (var ink in cards.Values) ink.Brush = null;
        sample?.Dispose();
        sample = null;
        optical = null;
        filter = null;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (active.Remove(this)) ReleaseHooksIfIdle();
        window = null;
        ReleaseSample();
        shaderUnavailable = false;
        Reset();
        ResumeCapture();
        sampleArea = Rect.Empty;
        captureViewport = Size.Empty;
        captureDpi = 0;
    }

    private sealed class CardInk
    {
        internal readonly GlassGeometry Geometry = new();
        internal ImageBrush? Brush;

        // A brush just maps the current image. The pixels and the shader
        // output can change every frame without changing this mapping.
        internal ImageBrush BrushFor(IImage image, Rect source, Rect destination)
        {
            if (Brush == null || !ReferenceEquals(Brush.Image, image) ||
                Brush.SourceRect != source || Brush.DestinationRect != destination)
                Brush = new ImageBrush(image, source, destination, TileMode.None);
            return Brush;
        }

        internal long Version;
        internal Rect PaintedBounds;
        internal double Radius;
    }
}
