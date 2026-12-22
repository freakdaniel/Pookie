using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Resources;
using System.Numerics;

namespace Pookie.App;

// Three sliding box passes approximate a Gaussian in linear time. The small
// backdrop strips must never wait on ThreadPool work while owning a GL context:
// vector-image workers in that same pool can be waiting for that context.
internal sealed class BackdropBlur : IDisposable
{
    private readonly WriteableBitmap bitmap;
    private readonly byte[] first, second;
    // Cover blur is prepared on a worker. Until Upload, the lens must see the
    // previous sharp pixels together with the previous blurred bitmap.
    private byte[]? capturedSharp, publishedSharp;
    private LensPixels? lensPixels;
    private readonly int width, height;
    private BackdropDownsample? downsample;
    internal IImage Image { get; }
    internal bool Ready { get; private set; }
    internal ReadOnlySpan<byte> Pixels => first;
    internal int Version => bitmap.Version;
    internal ReadOnlySpan<byte> SharpPixels => publishedSharp;
    internal PixelBufferLock LockPublishedPixels() => ((IPixelBufferSource)bitmap).Lock();
    internal sealed record LensPixels(byte[] Sharp, byte[] Blurred, int Width, int Height);

    internal LensPixels SnapshotForLenses()
    {
        if (lensPixels != null) return lensPixels;
        using var pixels = LockPublishedPixels();
        return lensPixels = new(SharpPixels.ToArray(), pixels.Buffer.ToArray(), width, height);
    }

    internal BackdropBlur(IGraphicsFactory factory, int width, int height, bool preserveSharp = false, bool opaque = false)
    {
        this.width = width; this.height = height;
        first = new byte[width * height * 4]; second = new byte[first.Length];
        if (preserveSharp)
        {
            capturedSharp = new byte[first.Length];
            publishedSharp = new byte[first.Length];
        }
        bitmap = new WriteableBitmap(width, height, clear: false, hasAlpha: !opaque);
        Image = ((IImageSource)bitmap).CreateImage(factory);
    }

    internal void Update(ICpuPixelSurface source, double sigma)
    {
        Capture(source);
        Process(sigma); Upload();
    }
    internal void UpdateReduced(ICpuPixelSurface source, double sigma)
    {
        downsample ??= new BackdropDownsample();
        downsample.Resize(source.GetReadOnlyPixelSpan(), source.PixelWidth, source.PixelHeight, source.StrideBytes, first, width, height);
        if (capturedSharp != null) first.CopyTo(capturedSharp, 0);
        Process(sigma); Upload();
    }

    // Sample four points per texel, darkening before the blur. The cost depends
    // on the small destination (not the video resolution or window size).
    internal void UpdateVideo(WriteableBitmap source)
    {
        using var read = source.LockForWrite(markDirtyOnDispose: false);
        var pixels = read.PixelsBgra32;
        var stride = source.StrideBytes;
        for (var y = 0; y < height; y++)
        {
            var top = ((y * 4 + 1) * source.PixelHeight / (4 * height)) * stride;
            var bottom = ((y * 4 + 3) * source.PixelHeight / (4 * height)) * stride;
            for (var x = 0; x < width; x++)
            {
                var left = ((x * 4 + 1) * source.PixelWidth / (4 * width)) * 4;
                var right = ((x * 4 + 3) * source.PixelWidth / (4 * width)) * 4;
                var index = (y * width + x) * 4;
                for (var c = 0; c < 3; c++)
                    first[index + c] = (byte)((pixels[top + left + c] + pixels[top + right + c] +
                        pixels[bottom + left + c] + pixels[bottom + right + c]) / 10);
                first[index + 3] = 255;
            }
        }
        Process(2.8);
        Upload();
    }
    internal void CaptureCenter(ImageSource source, int cropWidth, int cropHeight)
    {
        var stride = source.PixelWidth * 4;
        var pixels = System.Buffers.ArrayPool<byte>.Shared.Rent(stride * source.PixelHeight);
        try
        {
            source.CopyPixels(pixels, stride);
            var start = (source.PixelHeight - cropHeight) / 2 * stride + (source.PixelWidth - cropWidth) / 2 * 4;
            downsample ??= new BackdropDownsample();
            downsample.Resize(pixels.AsSpan(start), cropWidth, cropHeight, stride, first, width, height);
            if (capturedSharp != null) first.CopyTo(capturedSharp, 0);
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(pixels); }
    }

    // Capture while the render scope is current; process after it is released.
    // Only one job may own these scratch arrays at a time.
    internal void Capture(ICpuPixelSurface source)
    {
        var pixels = source.GetReadOnlyPixelSpan();
        for (var y = 0; y < height; y++) pixels.Slice(y * source.StrideBytes,width * 4).CopyTo(first.AsSpan(y * width * 4));
        if (capturedSharp != null) first.CopyTo(capturedSharp, 0);
    }
    internal void Process(double sigma)
    {
        var lower = Math.Max(1, (int)Math.Floor(Math.Sqrt(4 * sigma * sigma + 1)) | 1);
        if (lower > Math.Sqrt(4 * sigma * sigma + 1)) lower = Math.Max(1, lower - 2);
        var count = (int)Math.Round((12 * sigma * sigma - 3 * lower * lower - 12 * lower - 9) / (-4d * lower - 4));
        for (var pass = 0; pass < 3; pass++)
        {
            var radius = ((pass < count ? lower : lower + 2) - 1) / 2;
            Box(first, second, radius, horizontal: true);
            Box(second, first, radius, horizontal: false);
        }
    }
    internal void Upload()
    {
        using var write = bitmap.LockForWrite();
        first.CopyTo(write.PixelsBgra32);
        (publishedSharp, capturedSharp) = (capturedSharp, publishedSharp);
        lensPixels = null;
        Ready = true;
    }

    // Blend in texture space. The unmodified blur remains in 'first' so even
    // a paused clip can finish fading without another frame from the decoder.
    internal void BlendVideo(PlayerGradient gradient, double amount)
    {
        using var write = bitmap.LockForWrite();
        var target = write.PixelsBgra32;
        if (amount >= 1)
        {
            first.CopyTo(target);
            return;
        }
        for (var x = 0; x < width; x++)
        {
            var color = gradient.Sample((x + .5) / width) * (float)(1 - amount);
            for (var i = x * 4; i < first.Length; i += width * 4)
            {
                target[i] = (byte)(color.Z + first[i] * amount + .5);
                target[i + 1] = (byte)(color.Y + first[i + 1] * amount + .5);
                target[i + 2] = (byte)(color.X + first[i + 2] * amount + .5);
                target[i + 3] = 255;
            }
        }
    }

    private void Box(byte[] input, byte[] output, int radius, bool horizontal)
    {
        var length = horizontal ? width : height;
        var lines = horizontal ? height : width;
        var stride = horizontal ? 4 : width * 4;
        var diameter = radius * 2 + 1;
        for (var line = 0; line < lines; line++)
        {
            var start = horizontal ? line * width * 4 : line * 4;
            var sum = Read(input, start) * (radius + 1);
            for (var i = 1; i <= radius; i++) sum += Read(input, start + Math.Min(length - 1, i) * stride);
            for (var i = 0; i < length; i++)
            {
                var index = start + i * stride;
                var value = (sum + new Vector4(diameter / 2)) / diameter;
                output[index] = (byte)value.X; output[index + 1] = (byte)value.Y;
                output[index + 2] = (byte)value.Z; output[index + 3] = (byte)value.W;
                sum += Read(input, start + Math.Min(length - 1, i + radius + 1) * stride) - Read(input, start + Math.Max(0, i - radius) * stride);
            }
        }
    }

    private static Vector4 Read(byte[] pixels, int index) =>
        new(pixels[index], pixels[index + 1], pixels[index + 2], pixels[index + 3]);

    /// <inheritdoc/>
    public void Dispose() { Image.Dispose(); bitmap.Dispose(); }
}
