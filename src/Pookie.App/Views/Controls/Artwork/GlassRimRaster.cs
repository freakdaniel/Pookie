using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Resources;
using Vector = System.Numerics.Vector;

namespace Pookie.App;

// Sample the curved corners once, then copy constant straight-edge runs and
// interior rows. Retain one image: movement and hover opacity never repaint it,
// and the renderer submits one image draw rather than nine slices per control.
internal sealed class GlassRimRaster : IDisposable
{
    // Buttons recur across virtualized rows and page instances. Share only
    // immutable pixels, including the exact subpixel phase in the key. Each
    // control still owns its image and can release it independently.
    private readonly record struct Key(GlassRasterGrid Grid, Size Size, CornerRadius Corners, Color? Pigment);
    private static readonly Storage.ResourceCache<Key, byte[]> templates =
        new(192, new Storage.CacheBudget(4 * 1024 * 1024), static pixels => pixels.Length);
    private DecorationRaster? raster;
    private IGraphicsFactory? factory;
    private Size paintedSize;
    private CornerRadius paintedCorners;
    private Color? paintedPigment;
    private double paintedScale;
    private Rect tile;
    internal int Rasterizations { get; private set; }
    internal long PixelBytes => raster?.PixelBytes ?? 0;

    // Warm both the analytic corners and the wide interior on the loader
    // thread. OSR of a nested pixel loop can otherwise compile repeatedly
    // on the UI thread during a single high-DPI resize.
    internal static void Prepare()
    {
        if (!RuntimeFeature.IsDynamicCodeCompiled) return;
        const int width = 128, height = 48;
        Fill(GC.AllocateUninitializedArray<byte>(width * height * 4), width, height,
            new Size(width - 3, height - 3), new CornerRadius(16), new Rect(-1, -1, width, height), null, true);
    }

    internal void Draw(IGraphicsContext context, Rect bounds, CornerRadius corners, double minimumScale,
        Color? pigment = null, double opacity = 1, bool reuseHeight = false)
    {
        if (bounds.IsEmpty) return;
        var graphics = Application.Current.GraphicsFactory;
        var scale = Math.Max(context.DpiScale, minimumScale);
        if (reuseHeight && raster != null && factory == graphics && paintedSize.Width == bounds.Width &&
            paintedCorners == corners && paintedScale == scale && paintedPigment == pigment)
        {
            var previousAlpha = context.GlobalAlpha;
            context.GlobalAlpha = previousAlpha * (float)opacity;
            try
            {
                var target = new Rect(bounds.X + tile.X, bounds.Y + tile.Y, tile.Width,
                    tile.Height + bounds.Height - paintedSize.Height);
                var edge = Math.Max(Math.Max(corners.TopLeft, corners.TopRight), Math.Max(corners.BottomLeft, corners.BottomRight)) + 2;
                VerticalRasterStretch.Draw(context, raster.Image, target, edge);
            }
            finally { context.GlobalAlpha = previousAlpha; }
            return;
        }
        if (raster == null || factory != graphics || paintedSize != bounds.Size || paintedCorners != corners ||
            paintedScale != scale || paintedPigment != pigment)
        {
            var grid = GlassRasterGrid.For(context, bounds, minimumScale);
            var premultiplied = OperatingSystem.IsWindows() && pigment == null;
            var key = new Key(grid, bounds.Size, corners, pigment);
            var length = checked(grid.Width * grid.Height * 4);
            // A single large panel should not displace a page of small controls.
            var cacheable = length <= RimPixels.Minimum;
            DecorationRaster next;
            if (premultiplied && !cacheable && length <= RimPixels.Maximum)
            {
                var source = new RimPixels(grid.Width, grid.Height);
                try
                {
                    Fill(source.Buffer, grid.Width, grid.Height, bounds.Size, corners, grid.Tile, null, true);
                    next = new DecorationRaster(graphics, source);
                }
                catch { source.Dispose(); throw; }
            }
            else
            {
                if (!cacheable || !templates.TryGetValue(key, out var pixels))
                {
                    pixels = GC.AllocateUninitializedArray<byte>(length);
                    Fill(pixels, grid.Width, grid.Height, bounds.Size, corners, grid.Tile, pigment, premultiplied);
                    if (cacheable) templates[key] = pixels;
                }
                var bitmap = new WriteableBitmap(new Bgra32PixelBuffer(grid.Width, grid.Height, pixels, HasAlpha: true));
                next = new DecorationRaster(graphics, bitmap, premultiplied);
            }
            raster?.Dispose(); raster = next; factory = graphics;
            paintedSize = bounds.Size; paintedCorners = corners; paintedPigment = pigment; paintedScale = scale;
            tile = grid.Tile; Rasterizations++;
        }
        var alpha = context.GlobalAlpha;
        context.GlobalAlpha = alpha * (float)opacity;
        try
        {
            var destination = new Rect(bounds.X + tile.X, bounds.Y + tile.Y, tile.Width, tile.Height);
            if (OperatingSystem.IsWindows() && scale == context.DpiScale)
            {
                // Direct2D snaps the destination. Move the sample within the
                // transparent padding so a retained rim follows fractional motion.
                var transform = context.GetTransform();
                var x = (destination.X + transform.M31) * scale;
                var y = (destination.Y + transform.M32) * scale;
                var dx = Math.Ceiling(x - .00001) - x;
                var dy = Math.Ceiling(y - .00001) - y;
                var source = new Rect(Math.Max(0, dx), Math.Max(0, dy),
                    raster.Image.PixelWidth - 1, raster.Image.PixelHeight - 1);
                context.DrawImage(raster.Image, new Rect(destination.X + dx / scale, destination.Y + dy / scale,
                    source.Width / scale, source.Height / scale), source);
            }
            else context.DrawImage(raster.Image, destination);
        }
        finally { context.GlobalAlpha = alpha; }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void Fill(Span<byte> pixels, int width, int height, Size size, CornerRadius corners, Rect tile, Color? pigment,
        bool premultiplied = false)
    {
        var radius = Math.Min(size.Width, size.Height) / 2;
        corners = new CornerRadius(Math.Clamp(corners.TopLeft, 0, radius), Math.Clamp(corners.TopRight, 0, radius),
            Math.Clamp(corners.BottomRight, 0, radius), Math.Clamp(corners.BottomLeft, 0, radius));
        var pixelWidth = tile.Width / width; var pixelHeight = tile.Height / height;
        // A copied run must lie wholly outside every corner's bounding square,
        // including the sample footprint on fractional pixel boundaries.
        int Start(double value, double origin, double step, int limit) => Math.Clamp((int)Math.Ceiling((value - origin) / step), 0, limit);
        int End(double value, double origin, double step, int limit) => Math.Clamp((int)Math.Floor((value - origin) / step), 0, limit);
        var left = Start(Math.Max(corners.TopLeft, corners.BottomLeft), tile.X, pixelWidth, width);
        var right = Math.Max(left, End(size.Width - Math.Max(corners.TopRight, corners.BottomRight), tile.X, pixelWidth, width));
        var top = Start(Math.Max(corners.TopLeft, corners.TopRight), tile.Y, pixelHeight, height);
        var bottom = Math.Max(top, End(size.Height - Math.Max(corners.BottomLeft, corners.BottomRight), tile.Y, pixelHeight, height));
        var words = MemoryMarshal.Cast<byte, uint>(pixels);
        for (var row = 0; row < height; row++)
        {
            var target = words.Slice(row * width, width);
            if (row > top && row < bottom)
            {
                var source = words.Slice(top * width, width);
                if (pigment == null && premultiplied && Vector.IsHardwareAccelerated &&
                    right - left >= 64 && source[left] == 0x00ff0000)
                {
                    // FillInterior overwrites the flat run. Retain the
                    // coverage sentinel and at most one scalar vector tail.
                    source[..(left + 1)].CopyTo(target);
                    var tail = right - Vector<uint>.Count;
                    source[tail..].CopyTo(target[tail..]);
                }
                else source.CopyTo(target);
                continue;
            }
            var y = tile.Y + (row + .5) * pixelHeight;
            for (var x = 0; x < left; x++)
                target[x] = Pixel(tile.X + (x + .5) * pixelWidth, y, pixelWidth, pixelHeight, size, corners, pigment);
            if (right > left)
            {
                var middle = Pixel(size.Width / 2, y, pixelWidth, pixelHeight, size, corners, pigment);
                target.Slice(left, right - left).Fill(middle);
            }
            for (var x = right; x < width; x++)
                target[x] = Pixel(tile.X + (x + .5) * pixelWidth, y, pixelWidth, pixelHeight, size, corners, pigment);
        }
        if (pigment == null)
        {
            // Bake the very faint broad sheen once as well. During motion the
            // whole reflection is composed with alpha, with no extra path draw.
            var denominator = size.Width * size.Width + size.Height * size.Height;
            var step = pixelWidth * size.Width / denominator;
            // Between the corner rows the sides are identical. Find the
            // exact flat span once so even large radii leave only a handful
            // of scalar edge pixels per row. Scan before the first write.
            var vectorize = premultiplied && Vector.IsHardwareAccelerated;
            var innerLeft = left;
            var innerRight = right;
            if (vectorize && top < bottom && right > left)
            {
                var stripe = words.Slice(top * width, width);
                if (stripe[left] == 0x00ff0000)
                {
                    innerLeft = stripe[..left].LastIndexOfAnyExcept(0x00ff0000u) + 1;
                    var edge = stripe[right..].IndexOfAnyExcept(0x00ff0000u);
                    innerRight = edge < 0 ? width : right + edge;
                }
            }
            for (var y = 0; y < height; y++)
            {
                var position = ((tile.X + pixelWidth / 2) * size.Width +
                    (tile.Y + (y + .5) * pixelHeight) * size.Height) / denominator;
                var row = words.Slice(y * width, width);
                // This entire run was filled from one sample above. Only a
                // fully covered, reflection-free interior can skip the edge math.
                var stripeRow = y >= top && y < bottom;
                var start = stripeRow ? innerLeft : left;
                var end = stripeRow ? innerRight : right;
                var flat = vectorize && end - start >= 64 && row[start] == 0x00ff0000;
                for (var x = 0; x < width; x++, position += step)
                {
                    if (flat && x == start)
                    {
                        var count = FillInterior(row[start..end], x, y, position, step);
                        position += step * (count - 1);
                        x += count - 1;
                        continue;
                    }
                    var value = row[x];
                    var coverage = (value >> 16) & 255;
                    if (coverage == 0) { row[x] = 0; continue; }
                    var ambient = position < .45 ? 4 * (1 - position / .45) + position / .45
                        : 1 - .5 * (position - .45) / .55;
                    // Keep the fractional broad sheen when quantizing alpha.
                    // Stable one-level dither avoids long flat bands without
                    // adding animation work or rerasterizing retained controls.
                    var alpha = (uint)Math.Clamp((value >> 24) + ambient * coverage / 255 + PlayerGradient.Noise(x, y), 0, 255);
                    // A white highlight has four identical premultiplied bytes.
                    // Write them here so the first D2D upload needs no second bitmap.
                    row[x] = premultiplied ? alpha * 0x01010101u : alpha << 24 | 0x00ffffff;
                }
            }
        }
    }

    // Keep the full 24-bit noise and extra precision through the ramp evaluation.
    // The two linear pieces of the ramp meet at .45, with the larger value
    // winning on either side. Process complete vectors and leave the tail to Fill.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int FillInterior(Span<uint> row, int x, int y, double position, double step)
    {
        var seed = (Vector<uint>.Indices + new Vector<uint>((uint)x)) * 0x9e3779b9u +
            new Vector<uint>(unchecked((uint)y * 0x85ebca6bu));
        var advance = new Vector<uint>(unchecked((uint)Vector<uint>.Count * 0x9e3779b9u));
        // Noise is a 24-bit fraction. Advance both linear ramps with
        // 32 more fractional bits and add the integer noise before truncation.
        const long scale = 1L << 56;
        var coarse = new Vector<uint>(0xffffff);
        var step1 = (long)Math.Round(-step * (3 / .45) * scale);
        var step2 = (long)Math.Round(-step * (.5 / .55) * scale);
        var first = new Vector<long>((long)(scale * (4 - position * (3 / .45)))) + Vector<long>.Indices * step1;
        var second = new Vector<long>((long)(scale * (1 - (position - .45) * (.5 / .55)))) + Vector<long>.Indices * step2;
        var advance1 = new Vector<long>(step1 * Vector<long>.Count);
        var advance2 = new Vector<long>(step2 * Vector<long>.Count);
        var i = 0;
        for (; i <= row.Length - Vector<uint>.Count; i += Vector<uint>.Count)
        {
            var hash = seed;
            seed += advance;
            hash = (hash ^ (hash >> 16)) * 0x7feb352du;
            hash = (hash ^ (hash >> 15)) * 0x846ca68bu;
            hash ^= hash >> 16;
            var a = Vector.Narrow(first >> 32, (first + advance1) >> 32);
            var b = Vector.Narrow(second >> 32, (second + advance2) >> 32);
            first += advance1 + advance1;
            second += advance2 + advance2;
            var total = Vector.AsVectorUInt32(Vector.Max(a, b)) + (hash & coarse);
            var result = (total >> 24) * 0x01010101u;
            result.CopyTo(row[i..]);
        }
        return i;
    }

    private static uint Pixel(double x, double y, double pixelWidth, double pixelHeight, Size size, CornerRadius corners, Color? pigment)
    {
        var rim = GlassRim.SamplePixel(x, y, pixelWidth, pixelHeight, size, corners, pigment.HasValue ? .35 : 1);
        if (rim.Coverage == 0) return 0;
        if (pigment is not { } color)
        {
            var alpha = (uint)Math.Clamp(Math.Round(255 * rim.Reflection * GlassSheen.ReflectionOpacity), 0, 255);
            // Temporarily retain silhouette coverage for the cheap ambient
            // pass; no second optical sample is needed for the interior.
            return alpha << 24 | (uint)Math.Round(rim.Coverage * 255) << 16;
        }
        byte Channel(byte value) => (byte)Math.Clamp(Math.Round(value + (255 - value) * rim.Reflection / rim.Coverage), 0, 255);
        var coverage = (uint)Math.Clamp(Math.Round(color.A * (rim.Coverage - rim.Transmission)), 0, 255);
        return coverage << 24 | (uint)Channel(color.R) << 16 | (uint)Channel(color.G) << 8 | Channel(color.B);
    }

    /// <inheritdoc/>
    public void Dispose() { raster?.Dispose(); raster = null; factory = null; }
}
