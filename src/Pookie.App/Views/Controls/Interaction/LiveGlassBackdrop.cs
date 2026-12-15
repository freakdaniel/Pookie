using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Filters;
using System.Diagnostics;

namespace Pookie.App;

// Capture in the window's paint order, before the glass and its foreground.
// Repainting any part of the sample must clear and paint its entire footprint.
internal sealed class LiveGlassBackdrop(FrameworkElement surface, Action<IGraphicsContext, Element> renderBehind,
    ChatPopupLayer? popup = null, Color? tint = null, Func<Rect>? captureArea = null, double maximumSampleSide = 512,
    double sampleDensity = .5, bool reuseStrip = false, Func<bool>? deferResizeCapture = null,
    Func<bool>? paceCapture = null, bool staticBackdrop = false, Func<bool>? resizing = null, Func<int?>? sourceVersion = null) : IDisposable
{
    private static readonly HashSet<LiveGlassBackdrop> active = [];
    private static readonly HashSet<Window> warming = [];
    private readonly float[] parameters = new float[4 + GlassShader.MaxCards * 5];
    private ShaderFilter? filter;
    private IImage? optical;
    private bool shaderUnavailable;
    private readonly Dictionary<GlassCard, CardInk> cards = [];
    private const double Halo = 40;
    private Window? window;
    private DialogSnapshot? sample;
    private Rect capturedBounds;
    private Rect resizeBounds;
    private Size captureViewport;
    private double captureDpi;
    private bool capturing;
    private bool holdResizeCapture;
    private bool translationInProgress;
    private DispatcherTimer? captureRetry;
    private long lastCapture;
    internal long Version { get; private set; }
    internal long OpticalPaints { get; private set; }
    internal int OpticalAllocations { get; private set; }
    internal IImage? OpticalImage(GlassCard card) => IsOpticsCurrent(card) ? optical : null;
    internal bool IsOpticsCurrent(GlassCard card) => cards.TryGetValue(card, out var ink) &&
        ink.Version == Version && ink.PaintedBounds == PresentedBounds(card.Bounds);
    internal bool Ready => sample != null && (capturedBounds == SampleBounds || resizeBounds == SampleBounds);
    private int? capturedSourceVersion;
    private bool CanReuseStaticSample => (staticBackdrop || capturedSourceVersion is { } version && sourceVersion?.Invoke() == version) &&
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
    internal void Register(GlassCard card) { cards.Add(card, new()); filter = null; }
    internal void Unregister(GlassCard card) { cards.Remove(card); filter = null; }

    internal static void WarmWindow(Window owner)
    {
        if (!OperatingSystem.IsLinux()) return;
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
            if (OpenGlBackdropCopy.GetCurrentContext() == 0) return;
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

    internal void Reset() => capturedBounds = resizeBounds = Rect.Empty;

    internal bool ReuseForResizedFrame()
    {
        if (window == null || sample == null || capturedBounds.IsEmpty || Math.Abs(captureDpi - window.DpiScale) > .0001 ||
            SurfaceBounds.IsEmpty) return false;
        resizeBounds = SampleBounds;
        captureViewport = window.ClientSize;
        holdResizeCapture = true;
        return true;
    }

    internal void ResumeCapture()
    {
        if (holdResizeCapture) lastCapture = Stopwatch.GetTimestamp();
        holdResizeCapture = false;
    }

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

    internal static void ExpandDamage(Window owner, IReadOnlyList<Rect> damage, Action<Rect> addDamage)
    {
        if (damage.Count == 0) return;
        bool changed;
        do
        {
            changed = false;
            foreach (var backdrop in active)
            {
                if (backdrop.window != owner || backdrop.translationInProgress || !backdrop.Visible || backdrop.CanReuseStaticSample) continue;
                // Include the fractional edge pixels that a framebuffer copy
                // reads. Otherwise its source can still contain the old glass.
                var bounds = SampleDips(SamplePixels(backdrop.SampleBounds, owner.ClientSize, owner.DpiScale), owner.DpiScale);
                if (bounds.IsEmpty || !damage.Any(bounds.IntersectsWith) ||
                    damage.Any(area => area.Contains(bounds))) continue;
                addDamage(bounds);
                changed = true;
            }
        } while (changed);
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
        if (CanReuseStaticSample && captureDpi == dpi)
        {
            PaintOptics();
            return;
        }
        // Scroll can trigger several paints in one display interval. Keep the
        // blurred strip visible and rebuild it once the newest offset settles
        // for that interval, even when there is no next input packet.
        if (Ready && captureDpi == dpi && lastCapture != 0 && paceCapture?.Invoke() == true &&
            Stopwatch.GetElapsedTime(lastCapture).TotalMilliseconds < 16)
        {
            if (captureRetry == null)
            {
                captureRetry = new(TimeSpan.FromMilliseconds(16));
                captureRetry.Tick += RetryCapture;
            }
            if (!captureRetry.IsEnabled) captureRetry.Start();
            return;
        }
        captureRetry?.Stop();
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
            if (sample == null || (!reusable && existing != bounds) || sample.Scale != scale)
            {
                sample?.Dispose(); optical = null; filter = null;
                // The pinned header always starts at the client origin. Give
                // its Windows repaint surface spare columns so a resize does
                // not also recreate the renderer and blur filter surfaces.
                var capacity = reuseStrip
                    ? new Rect(bounds.X, bounds.Y, Math.Ceiling(bounds.Width / 256) * 256, bounds.Height) : bounds;
                sample = new(owner.GraphicsFactory, capacity, scale);
            }
            var copied = !reuseStrip && context.GetTransform().IsIdentity && sample.CopyBackdrop(context, pixels);
            if (!copied)
            {
                sample.Capture(target =>
                {
                    target.SetClip(bounds);
                    renderBehind(target, root);
                }, PopupAppearance.AppBackground);
            }
            lastCapture = Stopwatch.GetTimestamp();
            capturedSourceVersion = sourceVersion?.Invoke();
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
        var source = sample.Bounds;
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

    internal void Draw(GlassCard card, IGraphicsContext context, bool presented)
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
            var area = sample!.Bounds;
            var sx = local.Width / painted.Width;
            var sy = local.Height / painted.Height;
            var destination = new Rect(local.X + (area.X - painted.X) * sx, local.Y + (area.Y - painted.Y) * sy,
                area.Width * sx, area.Height * sy);
            context.FillPath(shape, new ImageBrush(optical, new Rect(0, 0, optical.PixelWidth, optical.PixelHeight), destination, TileMode.None));
            if (presented) card.PopupBackdropPaintVersion = Version;
            return;
        }
        var image = sample!.Image;
        var imageBounds = sample.ImageBounds;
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
        context.FillPath(shape, new ImageBrush(image, source, warped, TileMode.None));
        context.FillPath(shape, Tint);
        if (presented) card.PopupBackdropPaintVersion = Version;
    }

    private Rect PresentedBounds(Rect bounds) => popup?.PresentedBounds(bounds) ?? bounds;

    private void RetryCapture()
    {
        captureRetry?.Stop();
        surface.InvalidateVisual();
    }

    public void Dispose()
    {
        if (active.Remove(this)) ReleaseHooksIfIdle();
        window = null;
        sample?.Dispose();
        sample = null;
        optical = null; filter = null; shaderUnavailable = false;
        Reset();
        ResumeCapture();
        captureRetry?.Dispose();
        captureRetry = null;
        lastCapture = 0;
        captureViewport = Size.Empty;
        captureDpi = 0;
    }

    private sealed class CardInk
    {
        internal readonly GlassGeometry Geometry = new();
        internal long Version;
        internal Rect PaintedBounds;
        internal double Radius;
    }
}
