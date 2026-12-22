using System.Numerics;
using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Pookie.App.Messages;

namespace Pookie.App;

// Keep the decoded frame for the track cover and a small blurred texture
// for the backdrop and queue edges. Both belong to this layer.
internal sealed class CanvasBackdrop : IDisposable
{
    private const int BlurSize = 64;
    private int blurWidth, blurHeight;
    private WriteableBitmap? pixels;
    private BackdropBlur? blur;
    private IGraphicsFactory? factory;
    private bool blended;
    internal double Amount { get; private set; }
    internal event Action? Changed;

    internal WriteableBitmap? UpdateFrame(ChatVideoSession session, ref long version, bool notify = true)
    {
        var previous = pixels;
        if (!session.CopyFrame(ref pixels, ref version)) return null;
        var graphics = Application.Current.GraphicsFactory;
        if (previous != pixels || graphics != factory)
        {
            blur?.Dispose();
            // Bound the long edge for either orientation. Drawing and queue
            // sampling must use the same crop of this texture.
            var scale = (double)BlurSize / Math.Max(pixels!.PixelWidth, pixels.PixelHeight);
            blurWidth = Math.Max(1, (int)Math.Round(pixels.PixelWidth * scale));
            blurHeight = Math.Max(1, (int)Math.Round(pixels.PixelHeight * scale));
            blur = new BackdropBlur(graphics, blurWidth, blurHeight, opaque: true);
            factory = graphics;
        }
        blur!.UpdateVideo(pixels!);
        blended = false;
        if (notify) Changed?.Invoke();
        return pixels;
    }

    internal void SetAmount(double value)
    {
        if (Amount == value) return;
        Amount = value;
        Changed?.Invoke();
    }

    internal void DrawBackground(IGraphicsContext context, Rect bounds, double opacity, PlayerGradient gradient)
    {
        if (blur == null || Amount <= 0 || bounds.IsEmpty) return;
        if (Amount < 1 || blended)
        {
            blur.BlendVideo(gradient, Amount);
            blended = Amount < 1;
        }
        DrawFrame(context, bounds, opacity);
    }

    internal void DrawFrame(IGraphicsContext context, Rect bounds, double opacity)
    {
        if (blur == null || bounds.IsEmpty) return;
        var image = blur.Image;
        var scale = Math.Max(bounds.Width / image.PixelWidth, bounds.Height / image.PixelHeight);
        var w = bounds.Width / scale;
        var h = bounds.Height / scale;
        var alpha = context.GlobalAlpha;
        try
        {
            context.GlobalAlpha = alpha * (float)opacity;
            context.DrawImage(image, bounds, new Rect((image.PixelWidth - w) / 2, (image.PixelHeight - h) / 2, w, h));
        }
        finally { context.GlobalAlpha = alpha; }
    }

    // The top and bottom of the queue have different colours over video.
    internal Vector3 Sample(Rect bounds, double x, double y)
    {
        // Match DrawImage's linear filtering at texel centres, including the
        // half-pixel offset. Nearest sampling leaves blocks at the panel edges.
        var scale = Math.Max(bounds.Width / blurWidth, bounds.Height / blurHeight);
        var sx = Math.Clamp((x - bounds.Center.X) / scale + (blurWidth - 1) * .5, 0, blurWidth - 1);
        var sy = Math.Clamp((y - bounds.Center.Y) / scale + (blurHeight - 1) * .5, 0, blurHeight - 1);
        var left = (int)sx;
        var top = (int)sy;
        var right = Math.Min(blurWidth - 1, left + 1);
        var bottom = Math.Min(blurHeight - 1, top + 1);
        return Vector3.Lerp(Row(top), Row(bottom), (float)(sy - top));

        Vector3 Row(int row) => Vector3.Lerp(Read(left, row), Read(right, row), (float)(sx - left));
        Vector3 Read(int column, int row)
        {
            var i = (row * blurWidth + column) * 4;
            var data = blur!.Pixels;
            return new(data[i + 2], data[i + 1], data[i]);
        }
    }

    internal void ReleaseFrame()
    {
        SetAmount(0);
        blur?.Dispose(); blur = null;
        pixels?.Dispose(); pixels = null;
        factory = null;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        ReleaseFrame();
        Changed = null;
    }
}
