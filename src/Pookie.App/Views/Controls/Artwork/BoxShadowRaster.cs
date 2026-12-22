using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Resources;

namespace Pookie.App;

// Rounded shadow corners are fixed-size; only the flat edge/centre stretch.
// Keep a small nine-slice raster instead of generating many radial/linear
// gradient brushes on every scrolling frame or caching a full card-sized image.
internal sealed class BoxShadowRaster(double blur, double offset, Color color, bool softFalloff = false) : IDisposable
{
    private readonly record struct Key(Size Patch, double Radius, double Blur, double Scale, Color Color, bool SoftFalloff);
    private static readonly Storage.ResourceCache<Key, byte[]> masks =
        new(96, new Storage.CacheBudget(2 * 1024 * 1024), static pixels => pixels.Length);
    private DecorationRaster? raster;
    private IGraphicsFactory? factory;
    private double radius = -1, scale;
    private Size patchSize;
    private int left, top, right, bottom;
    internal long PixelBytes => raster?.PixelBytes ?? 0;

    internal void Draw(IGraphicsContext context, Rect bounds, double cornerRadius, double opacity = 1, double rasterScale = 0, bool cache = false, bool opaqueCenter = false)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0 || blur <= 0 || color.A == 0) return;
        var nextRadius = Math.Max(0, Math.Min(cornerRadius, Math.Min(bounds.Width, bounds.Height) / 2));
        if (!softFalloff && !OperatingSystem.IsWindows() && !cache && !opaqueCenter)
        {
            context.DrawBoxShadow(bounds, nextRadius, blur,
                Color.FromArgb((byte)Math.Round(color.A * opacity), color.R, color.G, color.B), offsetY: offset);
            return;
        }
        var targetScale = context.DpiScale;
        var image = Prepare(nextRadius, rasterScale > 0 ? rasterScale : targetScale, bounds.Size);
        var transform = context.GetTransform();
        var x1 = Math.Round((bounds.X - blur + transform.M31) * targetScale) / targetScale - transform.M31;
        var y1 = Math.Round((bounds.Y - blur + offset + transform.M32) * targetScale) / targetScale - transform.M32;
        var x2 = Math.Ceiling((bounds.Right + blur + transform.M31) * targetScale) / targetScale - transform.M31;
        var y2 = Math.Ceiling((bounds.Bottom + blur + offset + transform.M32) * targetScale) / targetScale - transform.M32;
        var target = new Rect(x1, y1, x2 - x1, y2 - y1);
        // Small controls can be narrower than both full shadow corners. Scaling
        // the outer slices together retains their shape without negative spans.
        var horizontal = Math.Min(1, target.Width * scale / (left + right));
        var vertical = Math.Min(1, target.Height * scale / (top + bottom));
        Span<double> xs = stackalloc double[] { target.X, target.X + left / scale * horizontal, target.Right - right / scale * horizontal, target.Right };
        Span<double> ys = stackalloc double[] { target.Y, target.Y + top / scale * vertical, target.Bottom - bottom / scale * vertical, target.Bottom };
        Span<int> sx = stackalloc int[] { 0, left, image.PixelWidth - right, image.PixelWidth };
        Span<int> sy = stackalloc int[] { 0, top, image.PixelHeight - bottom, image.PixelHeight };
        var alpha = context.GlobalAlpha;
        context.GlobalAlpha = alpha * (float)opacity;
        try
        {
            for (var y = 0; y < 3; y++)
            for (var x = 0; x < 3; x++)
                // The center slice lies entirely behind the opaque artwork.
                if ((!opaqueCenter || x != 1 || y != 1) && xs[x + 1] > xs[x] && ys[y + 1] > ys[y])
                    context.DrawImage(image, new Rect(xs[x], ys[y], xs[x + 1] - xs[x], ys[y + 1] - ys[y]),
                        new Rect(sx[x], sy[y], sx[x + 1] - sx[x], sy[y + 1] - sy[y]));
        }
        finally { context.GlobalAlpha = alpha; }
    }

    internal IImage Prepare(double nextRadius, double nextScale, Size? bounds = null)
    {
        var graphics = Application.Current.GraphicsFactory;
        var corner = nextRadius + blur;
        var side = corner * 2 + 1;
        var patch = bounds is { } available
            ? new Size(Math.Min(side, available.Width), Math.Min(side, available.Height)) : new Size(side, side);
        if (raster != null && factory == graphics && radius == nextRadius && scale == nextScale && patchSize == patch)
            return raster.Image;

        Dispose(); factory = graphics; radius = nextRadius; scale = nextScale; patchSize = patch;
        var size = new Size(patch.Width + blur * 2, patch.Height + blur * 2);
        // Black has identical channels in both alpha representations.
        var black = color.R == 0 && color.G == 0 && color.B == 0;
        raster = new DecorationRaster(graphics, CreateMask(patch, size), premultiplied: OperatingSystem.IsWindows() && black);
        left = Math.Min((raster.Image.PixelWidth - 1) / 2, (int)Math.Ceiling((blur + corner) * scale));
        top = Math.Min((raster.Image.PixelHeight - 1) / 2, (int)Math.Ceiling((blur + corner) * scale));
        right = raster.Image.PixelWidth - left - 1;
        bottom = raster.Image.PixelHeight - top - 1;
        return raster.Image;
    }

    private WriteableBitmap CreateMask(Size patch, Size size)
    {
        var width = (int)Math.Ceiling(size.Width * scale);
        var height = (int)Math.Ceiling(size.Height * scale);
        // Offset and opacity affect composition only. Eviction drops the
        // cache reference without invalidating a control's retained bitmap.
        var key = new Key(patch, radius, blur, scale, color, softFalloff);
        if (masks.TryGetValue(key, out var cached))
            return new WriteableBitmap(new Bgra32PixelBuffer(width, height, cached, HasAlpha: true));
        var pixels = GC.AllocateUninitializedArray<byte>(checked(width * height * 4));
        var centerX = size.Width / 2;
        var centerY = size.Height / 2;
        var innerWidth = patch.Width / 2 - radius;
        var innerHeight = patch.Height / 2 - radius;
        var inset = blur / 4;
        var feather = blur / 2;
        var edgeAlpha = color.A / 2;
        for (var y = 0; y < height; y++)
        {
            var dy = Math.Abs((y + .5) / scale - centerY) - innerHeight;
            for (var x = 0; x < width; x++)
            {
                var dx = Math.Abs((x + .5) / scale - centerX) - innerWidth;
                var outsideX = Math.Max(0, dx);
                var outsideY = Math.Max(0, dy);
                var corner = dx > 0 && dy > 0;
                var distance = (corner ? Math.Sqrt(outsideX * outsideX + outsideY * outsideY) : Math.Max(dx, dy)) - radius;
                double alpha;
                if (softFalloff)
                {
                    var progress = Math.Clamp((distance + inset) / (blur + inset), 0, 1);
                    var remaining = 1 - progress;
                    // The tail reaches zero with zero slope, including around corners.
                    alpha = color.A * remaining * remaining * remaining * (1 + 3 * progress);
                }
                // Direct2D's MewUI 0.23 gradient spans half the blur radius
                // on either side of the outline, including the corner arcs.
                else if (OperatingSystem.IsWindows())
                    alpha = color.A * Math.Clamp(.5 - distance / blur, 0, 1);
                else if (distance >= 0)
                    alpha = edgeAlpha * Math.Max(0, 1 - distance / feather);
                else if (corner)
                    alpha = edgeAlpha + (color.A - edgeAlpha) * -distance / radius;
                else
                    alpha = color.A;
                var i = (y * width + x) * 4;
                pixels[i] = color.B; pixels[i + 1] = color.G; pixels[i + 2] = color.R;
                pixels[i + 3] = (byte)Math.Round(alpha);
            }
        }
        if (pixels.Length <= 512 * 1024) masks[key] = pixels;
        return new WriteableBitmap(new Bgra32PixelBuffer(width, height, pixels, HasAlpha: true));
    }

    /// <inheritdoc/>
    public void Dispose() { raster?.Dispose(); raster = null; factory = null; }
}
