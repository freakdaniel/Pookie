using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Filters;
using System.Runtime.CompilerServices;

namespace Pookie.App;

// Device-local, bounded captures. Filter scratch is reused for the transition
// and released with the dialog; no frame is read back to managed pixel arrays.
internal sealed class DialogSnapshot : IDisposable
{
    private readonly IGraphicsFactory graphics;
    private readonly IImageFilterExecutor executor;
    private readonly IRenderSurface surface;
    private readonly IGraphicsContext renderer;
    private readonly bool reduceBlur;
    private IImage? image;
    private DefaultFilterContext? filters;
    private FilterResult? blurred;
    private double radius = -1;
    internal Rect Bounds { get; }
    internal double Scale { get; }
    internal IImage Image => blurred?.AsImage() ?? image!;
    internal Rect ImageBounds => blurred?.Bounds ?? Bounds;
    private GlassFilterContext? glass;
    internal int GlassAllocations => glass?.Allocations ?? 0;

    internal IImage PaintGlass(ShaderFilter filter)
    {
        using var scope = graphics.AcquireBackgroundRenderScope();
        using var state = new OpenGlBackdropCopy.FilterScope(OperatingSystem.IsLinux());
        glass ??= new(filters!);
        glass.BeginPass();
        using var result = executor.Execute(filter, glass);
        return result.AsImage(); // GlassFilterContext keeps both images alive.
    }

    internal DialogSnapshot(IGraphicsFactory graphics, Rect bounds, double scale, bool reduceBlur = false)
    {
        using var scope = graphics.AcquireBackgroundRenderScope();
        this.graphics = graphics; this.reduceBlur = reduceBlur; Bounds = bounds; Scale = scale;
        surface = graphics.CreateSurface(RenderSurfaceDescriptor.FilterIntermediate(
            Math.Max(1, (int)Math.Ceiling(bounds.Width * scale)), Math.Max(1, (int)Math.Ceiling(bounds.Height * scale)), scale,
            debugName: "DialogSnapshot"));
        renderer = graphics.CreateContext(surface);
        executor = graphics.CreateImageFilterExecutor();
    }

    internal void Capture(Action<IGraphicsContext> draw, Color clear)
    {
        using var scope = graphics.AcquireBackgroundRenderScope();
        renderer.BeginFrame(surface);
        renderer.Save();
        using var viewport = WindowPresentation.CaptureViewport(surface);
        try { renderer.ResetTransform(); renderer.Clear(clear); renderer.Translate(-Bounds.X, -Bounds.Y); draw(renderer); }
        finally { renderer.Restore(); renderer.EndFrame(); }
        FinishCapture();
    }

    internal bool CopyBackdrop(IGraphicsContext context, Rect pixelRegion)
    {
        if (!OpenGlBackdropCopy.TryCopy(context, surface, pixelRegion)) return false;
        FinishCapture();
        return true;
    }

    private void FinishCapture()
    {
        if (image == null)
        {
            image = graphics.CreateImageView(surface);
            filters = new(surface, image, Bounds, graphics, Scale, Scale);
            if (reduceBlur) ReduceBlur(filters) = true;
        }
        radius = -1;
    }

    // MewUI applies the reduced kernel only while the blur is wide. The
    // snapshot and the final sharp frame still use their native pixel grid.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<ReducesBlur>k__BackingField")]
    private static extern ref bool ReduceBlur(DefaultFilterContext context);

    internal void Blur(double next)
    {
        next = Math.Max(0, next);
        if (Math.Abs(radius - next) < .001) return;
        using var scope = graphics.AcquireBackgroundRenderScope();
        using var state = new OpenGlBackdropCopy.FilterScope(OperatingSystem.IsLinux() && next > .01);
        var result = next > .01 ? executor.Execute(new BlurFilter(next), filters!) : null;
        var previous = blurred; blurred = result; previous?.Dispose(); radius = next;
    }

    public void Dispose()
    {
        glass?.Dispose(); glass = null;
        blurred?.Dispose(); blurred = null; filters?.Dispose();
        image?.Dispose(); renderer.Dispose(); surface.Dispose();
    }
}
