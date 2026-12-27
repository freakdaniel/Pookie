using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Pookie.App;

internal sealed class PlayerBackdrop : Control
{
    private readonly AnimationClock clock;
    private const int RasterRows = 64;
    private WriteableBitmap? rasterSource;
    private IImage? rasterImage;
    private IGraphicsFactory? rasterFactory;
    private PlayerGradient rasterPalette;
    private float[] grain = [];
    private float[] columnColors = [];
    private PlayerGradient from = PlayerGradient.FromPalette(PlayerPalette.Neutral);
    internal PlayerGradient CurrentGradient { get; private set; } = PlayerGradient.FromPalette(PlayerPalette.Neutral);
    internal PlayerPalette Current => CurrentGradient.ToPalette();
    internal PlayerPalette Target { get; private set; } = PlayerPalette.Neutral;
    internal bool Running => clock.IsRunning;
    internal double BlendAmount => clock.Progress;
    internal bool ReuseRasterForResize { get; set; }
    internal event Action? PaletteChanged;

    internal PlayerBackdrop()
    {
        IsHitTestVisible = false;
        clock = new AnimationClock(TimeSpan.FromMilliseconds(950), Easing.CubicBezier(.42, 0, .58, 1))
        {
            TickCallback = amount => { CurrentGradient = from.Lerp(PlayerGradient.FromPalette(Target), amount); RefreshPalette(); }
        };
    }

    internal void SetPalette(PlayerPalette palette)
    {
        if (Target == palette) return;
        clock.Stop();
        from = CurrentGradient;
        Target = palette;
        clock.Start();
    }

    internal void Reset()
    {
        clock.Stop();
        Target = PlayerPalette.Neutral;
        CurrentGradient = from = PlayerGradient.FromPalette(Target);
        RefreshPalette();
    }

    private void RefreshPalette()
    {
        InvalidateVisual();
        PaletteChanged?.Invoke();
    }

    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context) => RenderRegion(context, Bounds);

    // Reuse the exact player brush and coordinates for surfaces joined to the bar.
    internal void RenderRegion(IGraphicsContext context, Rect region) =>
        RenderRegion(context, region, Bounds, 1, ReuseRasterForResize);

    internal void RenderRegion(IGraphicsContext context, Rect region, Rect gradientBounds, double opacity, bool resizing = false)
    {
        if (opacity <= 0 || gradientBounds.IsEmpty) return;
        var scale = Math.Max(context.DpiScale, GetDpi() / 96d);
        var width = Math.Max(1, LayoutRounding.RoundToPixelInt(gradientBounds.Width, scale));
        var factory = Application.IsRunning ? Application.Current.GraphicsFactory : Application.DefaultGraphicsFactory;
        var reuse = resizing && rasterImage != null && rasterFactory == factory;
        if (!reuse) PrepareRaster(factory, width);
        context.FillRectangle(region, new ImageBrush(rasterImage!, new Rect(0, 0, rasterImage!.PixelWidth, RasterRows),
            new Rect(gradientBounds.X, gradientBounds.Y, gradientBounds.Width, RasterRows / scale), TileMode.TileY, opacity: opacity));
    }

    internal bool PrepareRaster(IGraphicsFactory factory, int width)
    {
        var changed = rasterImage == null || rasterImage.PixelWidth != width || rasterFactory != factory;
        if (changed)
        {
            ClearRaster();
            rasterSource = new WriteableBitmap(width, RasterRows, clear: false, hasAlpha: false);
            rasterImage = ((IImageSource)rasterSource).CreateImage(factory);
            rasterFactory = factory;
            if (width * 3 > columnColors.Length)
            {
                var capacity = (width + 255) / 256 * 256;
                columnColors = new float[capacity * 3];
                grain = new float[capacity * RasterRows];
                for (var y = 0; y < RasterRows; y++)
                for (var x = 0; x < capacity; x++) grain[y * capacity + x] = (float)PlayerGradient.Noise(x, y);
            }
        }
        // Bake the actual intermediate colour into one opaque image. Its final
        // frame uses exactly the same drawing/compositing path as every earlier
        // frame, with no opacity-dependent endpoint or completion handoff.
        // Keep one texel per physical column so interpolation cannot erase
        // the dither. Only 64 rows are uploaded, then tiled vertically.
        if (changed || rasterPalette != CurrentGradient)
        {
            using var write = rasterSource!.LockForWrite();
            FillRaster(CurrentGradient, columnColors.AsSpan(0, width * 3), write.PixelsBgra32, grain);
            rasterPalette = CurrentGradient;
        }
        return changed;
    }

    internal static byte[] CreateRaster(PlayerPalette palette, int width) => CreateRaster(PlayerGradient.FromPalette(palette), width);

    internal static byte[] CreateRaster(PlayerGradient gradient, int width)
    {
        var pixels = new byte[checked(width * RasterRows * 4)];
        FillRaster(gradient, new float[width * 3], pixels);
        return pixels;
    }

    private static void FillRaster(PlayerGradient gradient, Span<float> colors, Span<byte> pixels, ReadOnlySpan<float> grain = default)
    {
        var width = colors.Length / 3;
        var grainWidth = grain.Length / RasterRows;
        var red = colors[..width];
        var green = colors.Slice(width, width);
        var blue = colors[(width * 2)..];
        for (var x = 0; x < width; x++)
        {
            var color = gradient.Sample((x + .5) / width);
            red[x] = color.X; green[x] = color.Y; blue[x] = color.Z;
        }
        // The same noise is added to all channels. Pack a vector of adjacent
        // physical columns at once during the 950 ms palette transition.
        var words = MemoryMarshal.Cast<byte, int>(pixels);
        var lanes = Vector<float>.Count;
        var opaque = new Vector<int>(unchecked((int)0xff000000));
        for (var y = 0; y < RasterRows; y++)
        {
            var row = words.Slice(y * width, width);
            var noiseRow = grain.Slice(y * grainWidth, grainWidth);
            int x = 0;
            if (System.Numerics.Vector.IsHardwareAccelerated && !noiseRow.IsEmpty)
                for (; x <= width - lanes; x += lanes)
                {
                    var noise = new Vector<float>(noiseRow[x..]);
                    var r = System.Numerics.Vector.ConvertToInt32(new Vector<float>(red[x..]) + noise);
                    var g = System.Numerics.Vector.ConvertToInt32(new Vector<float>(green[x..]) + noise);
                    var b = System.Numerics.Vector.ConvertToInt32(new Vector<float>(blue[x..]) + noise);
                    (opaque | (r << 16) | (g << 8) | b).CopyTo(row[x..]);
                }
            for (; x < width; x++)
            {
                var noise = noiseRow.IsEmpty ? (float)PlayerGradient.Noise(x, y) : noiseRow[x];
                row[x] = unchecked((int)0xff000000) | (byte)(red[x] + noise) << 16 |
                    (byte)(green[x] + noise) << 8 | (byte)(blue[x] + noise);
            }
        }
    }

    private void ClearRaster()
    {
        rasterImage?.Dispose(); rasterImage = null;
        rasterSource?.Dispose(); rasterSource = null;
        rasterFactory = null;
    }

    /// <inheritdoc/>
    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);
        if (newRoot == null) ClearRaster();
    }

    /// <inheritdoc/>
    protected override void OnDispose()
    {
        clock.Stop();
        ClearRaster();
        base.OnDispose();
    }
}

// Share the compact player's texture, including its dither pattern at the moving join.
internal sealed class ExpandedPlayerBackdrop : Control
{
    internal PlayerBackdrop Source { get; }
    internal CanvasBackdrop Canvas { get; } = new();
    internal double CompactTop => Bounds.Bottom - Math.Min(Source.ActualHeight, Bounds.Height);
    private double brushOpacity = 1;
    internal double BrushOpacity
    {
        get => brushOpacity;
        set { if (brushOpacity != value) { brushOpacity = value; InvalidateVisual(); } }
    }

    internal ExpandedPlayerBackdrop(PlayerBackdrop source)
    {
        Source = source;
        IsHitTestVisible = false;
        source.PaletteChanged += InvalidateVisual;
        Canvas.Changed += InvalidateVisual;
    }

    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        if (Canvas.Amount == 0)
            Source.RenderRegion(context, Bounds, new Rect(Bounds.X, CompactTop, Bounds.Width, Bounds.Height), brushOpacity);
        else
            Canvas.DrawBackground(context, Bounds, brushOpacity, Source.CurrentGradient);
    }

    /// <inheritdoc/>
    protected override void OnDispose()
    {
        Source.PaletteChanged -= InvalidateVisual;
        Canvas.Changed -= InvalidateVisual;
        Canvas.Dispose();
        base.OnDispose();
    }
}
