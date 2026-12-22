using Aprillz.MewUI.Resources;

namespace Pookie.App;

// A panel changing height would otherwise allocate a large array every
// animation frame. Keep one spare per size on the render thread, at most
// 4224 KiB total. Never lend buffers to cached templates or straight-alpha
// uploads, which can read the entire array instead of its active rectangle.
internal sealed class RimPixels : IPixelBufferSource, IDisposable
{
    private const int Step = 128 * 1024;
    internal const int Minimum = 2 * Step;
    internal const int Maximum = 8 * Step;
    [ThreadStatic] private static byte[]?[]? spares;
    private readonly int slot;
    private byte[]? pixels;

    internal RimPixels(int width, int height)
    {
        PixelWidth = width;
        PixelHeight = height;
        var length = checked(width * height * 4);
        if (length <= Minimum || length > Maximum) throw new ArgumentOutOfRangeException(nameof(width));
        slot = (length - Minimum - 1) / Step;
        var pool = spares ??= new byte[(Maximum - Minimum) / Step][];
        pixels = pool[slot] ?? GC.AllocateUninitializedArray<byte>(Minimum + (slot + 1) * Step);
        pool[slot] = null;
    }

    internal byte[] Buffer => pixels ?? throw new ObjectDisposedException(nameof(RimPixels));
    /// <inheritdoc/>
    public int PixelWidth { get; }
    /// <inheritdoc/>
    public int PixelHeight { get; }
    /// <inheritdoc/>
    public int Version => 0;
    /// <inheritdoc/>
    public int StrideBytes => PixelWidth * 4;
    /// <inheritdoc/>
    public bool IsPremultiplied => true;
    /// <inheritdoc/>
    public PixelBufferLock Lock() => new(Buffer, PixelWidth, PixelHeight, StrideBytes, 0, null, null);

    // Direct2D holds on to this array after Lock.Dispose. The owning image
    // must release it before the backing store can re-enter the pool.
    /// <inheritdoc/>
    public void Dispose()
    {
        if (pixels == null) return;
        if (spares != null) spares[slot] = pixels;
        pixels = null;
    }
}
