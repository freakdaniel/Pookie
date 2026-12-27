using System.Numerics;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

// Bake the same intermediate gradient as the backdrop while keeping mask alpha
// constant. Cross-fading translucent masks would pulse their combined alpha.
internal sealed class QueueEdgeFade : Control
{
    private readonly ExpandedPlayerBackdrop backdrop;
    private WriteableBitmap? source;
    private IImage? image;
    private IGraphicsFactory? factory;
    private PlayerGradient gradient;
    private float[] grain = [];
    private int width;
    private bool videoChanged;
    private double origin, span, dpi;
    private Rect sampleBounds;
    internal const double FadeHeight = 28;
    private const int RasterRows = 32;
    private static readonly byte[] alpha = Enumerable.Range(0, RasterRows).Select(y =>
    {
        var fade = 1 - y / (RasterRows - 1d);
        return (byte)Math.Round(255 * fade * fade * (3 - 2 * fade));
    }).ToArray();
    internal PlayerPalette RenderedPalette => gradient.ToPalette();
    internal PlayerGradient RenderedGradient => gradient;

    internal QueueEdgeFade(ExpandedPlayerBackdrop backdrop)
    {
        this.backdrop = backdrop;
        backdrop.Source.PaletteChanged += InvalidateVisual;
        backdrop.Canvas.Changed += OnCanvasFrame;
    }

    private void OnCanvasFrame()
    {
        // A prepared, still-hidden queue needs only the latest video frame.
        if (videoChanged) return;
        videoChanged = true;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var video = backdrop.Canvas.Amount > 0;
        var pixelWidth = video ? 64 : Math.Max(1, (int)Math.Ceiling(Bounds.Width * context.DpiScale));
        var rows = video ? RasterRows * 2 : RasterRows;
        var graphics = Application.Current.GraphicsFactory;
        var relativeX = Bounds.X - backdrop.Bounds.X;
        var geometryChanged = width != pixelWidth || origin != relativeX || span != backdrop.ActualWidth || dpi != context.DpiScale;
        if (video && sampleBounds != Bounds)
        {
            sampleBounds = Bounds;
            geometryChanged = true;
        }
        if (image == null || width != pixelWidth || factory != graphics || image.PixelHeight != rows)
        {
            ClearRaster();
            source = new WriteableBitmap(pixelWidth, rows, clear: false);
            image = BitmapImage.Create(graphics, source);
            factory = graphics;
            geometryChanged = true;
        }
        width = pixelWidth; origin = relativeX; span = backdrop.ActualWidth; dpi = context.DpiScale;
        if (geometryChanged && !video)
        {
            grain = new float[width * RasterRows];
            for (var y = 0; y < RasterRows; y++)
            for (var x = 0; x < width; x++)
                grain[y * width + x] = (float)PlayerGradient.Noise((int)Math.Round(origin * dpi) + x, y);
        }
        var height = Math.Min(FadeHeight, Bounds.Height / 2);
        if (videoChanged || geometryChanged || gradient != backdrop.Source.CurrentGradient)
        {
            videoChanged = false;
            gradient = backdrop.Source.CurrentGradient;
            using var write = source!.LockForWrite();
            var pixels = write.PixelsBgra32;
            for (var x = 0; x < width; x++)
            {
                var position = video ? (x + .5) * Bounds.Width / width : (x + .5) / dpi;
                var color = backdrop.Canvas.Amount == 1 ? default : gradient.Sample((origin + position) / Math.Max(1, span));
                if (video)
                {
                    FillVideoEdge(pixels, x, Bounds.X + position, Bounds.Y, height, color);
                    FillVideoEdge(pixels, x + width * RasterRows, Bounds.X + position, Bounds.Bottom, -height, color);
                    continue;
                }
                for (var y = 0; y < RasterRows; y++)
                {
                    var sample = y * width + x;
                    double noise = grain[sample];
                    var i = sample * 4;
                    pixels[i] = (byte)(color.Z + noise); pixels[i + 1] = (byte)(color.Y + noise);
                    pixels[i + 2] = (byte)(color.X + noise); pixels[i + 3] = alpha[y];
                }
            }
        }
        context.DrawImage(image!, new Rect(Bounds.X, Bounds.Y, Bounds.Width, height), new Rect(0, 0, width, RasterRows));
        context.Save();
        context.Translate(0, 2 * Bounds.Bottom - height); context.Scale(1, -1);
        context.DrawImage(image!, new Rect(Bounds.X, Bounds.Bottom - height, Bounds.Width, height),
            new Rect(0, rows - RasterRows, width, RasterRows));
        context.Restore();
    }

    private void FillVideoEdge(Span<byte> pixels, int index, double x, double y, double height, Vector3 gradientColor)
    {
        var video = backdrop.Canvas;
        var outer = Vector3.Lerp(gradientColor, video.Sample(backdrop.Bounds, x, y), (float)video.Amount);
        var inner = Vector3.Lerp(gradientColor, video.Sample(backdrop.Bounds, x, y + height), (float)video.Amount);
        for (var row = 0; row < RasterRows; row++, index += width)
        {
            var color = Vector3.Lerp(outer, inner, (row + .5f) / RasterRows);
            pixels[index * 4] = (byte)color.Z;
            pixels[index * 4 + 1] = (byte)color.Y;
            pixels[index * 4 + 2] = (byte)color.X;
            pixels[index * 4 + 3] = alpha[row];
        }
    }

    private void ClearRaster() { image?.Dispose(); image = null; source?.Dispose(); source = null; }
    /// <inheritdoc/>
    protected override void OnDispose()
    {
        backdrop.Source.PaletteChanged -= InvalidateVisual;
        backdrop.Canvas.Changed -= OnCanvasFrame;
        ClearRaster(); base.OnDispose();
    }
}
