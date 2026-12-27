using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Filters;

namespace Pookie.App;

// The blur and lens are evaluated in order. Keep their two texture views
// attached to this capture, even across a dialog's height animation. They
// are never leased to another backdrop while draw commands reference them.
internal sealed class GlassFilterContext(DefaultFilterContext source, IImageFilterExecutor executor)
    : IImageFilterContext, IImageFilterExecutor, IDisposable
{
    private readonly ScratchSurfacePool pool = new(source.Factory, source.LogicalToPixelScaleX);
    private readonly List<(ScratchSurfaceLease Lease, IImage View)> targets = [];
    private int next;
    private bool blurReady;
    /// <inheritdoc/>
    public FilterResult Source => source.Source;
    /// <inheritdoc/>
    public Rect SourceBounds => source.SourceBounds;
    /// <inheritdoc/>
    public IGraphicsFactory Factory => source.Factory;
    /// <inheritdoc/>
    public double LogicalToPixelScaleX => source.LogicalToPixelScaleX;
    /// <inheritdoc/>
    public double LogicalToPixelScaleY => source.LogicalToPixelScaleY;
    /// <inheritdoc/>
    public IImageFilterContext WithSource(FilterResult replacement) => source.WithSource(replacement);
    internal int Allocations => targets.Count;
    internal void BeginPass() => next = 0;
    internal void SourceChanged() => blurReady = false;

    // The lens changes shape throughout a reveal. Its first scratch texture
    // contains the same 20 DIP blur until the underlying scene changes.
    // Lease and image stay here. Each pass receives its own disposable view.
    FilterResult IImageFilterExecutor.Execute(ImageFilter filter, IImageFilterContext context)
    {
        if (context != this || next != 0 || !ReferenceEquals(filter, GlassShader.InputBlur))
            return executor.Execute(filter, context);
        if (blurReady) return AcquireScratch(Source.PixelWidth, Source.PixelHeight, Source.Bounds);
        var result = executor.Execute(filter, context);
        blurReady = next == 1 && result is ScratchFilterResult;
        return result;
    }

    /// <inheritdoc/>
    /// <exception cref="NotSupportedException">The filter changed the surface dimensions</exception>
    public ScratchFilterResult AcquireScratch(int pixelWidth, int pixelHeight, Rect bounds)
    {
        if (next == targets.Count)
        {
            var lease = pool.RentLease(pixelWidth, pixelHeight);
            try { targets.Add((lease, Factory.CreateImageView(lease.Surface))); }
            catch { lease.Dispose(); throw; }
        }
        var (target, image) = targets[next++];
        if (target.Surface.PixelWidth != pixelWidth || target.Surface.PixelHeight != pixelHeight)
            throw new NotSupportedException("The glass filter changed its surface dimensions.");
        return new(target, image, bounds, static _ => { }); // Owned until this capture is detached.
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var (lease, image) in targets) { image.Dispose(); lease.Dispose(); }
        targets.Clear();
        pool.Dispose();
    }
}
