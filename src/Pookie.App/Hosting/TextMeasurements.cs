#if WINDOWS
using System.Runtime.CompilerServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Rendering.Direct2D;

namespace Pookie.App.Hosting;

// Layout and caret placement can ask DirectWrite for the same sizes and
// UTF-16 advances several times before a frame. Never retain line breaks,
// selection, native handles or a reference to the caller's rented buffer.
internal sealed class TextMeasurements : IDisposable
{
    private readonly Window window;
    private readonly int uiThread = Environment.CurrentManagedThreadId;
    private readonly Entry[] entries = new Entry[128];
    private readonly char[] characters = new char[4096];
    private readonly double[] advances = new double[4096];
    private int used;
    private int fallbackVersion, registryVersion;
    private Entry large;
    private string? largeText;
    private double[]? largeAdvances;

    private readonly record struct Entry(object Font, float Scale, double Spacing, int Start, int Length);

    private readonly SizeEntry[] sizes = new SizeEntry[256];
    private readonly char[] labels = new char[8192];
    private int usedLabels;
    private readonly record struct SizeEntry(object Font, float Scale, Size Value, int Start, int Length);

    internal TextMeasurements(Window owner)
    {
        window = owner;
        window.FrameRendered += Clear;
        Direct2DGraphicsFactory.PookieTextAdvances = Access;
        Direct2DGraphicsFactory.PookieTextSize = Measure;
    }

    private bool CanAccess(int fallback, int registry, bool write)
    {
        if (Environment.CurrentManagedThreadId != uiThread) return false;
        if (fallback == fallbackVersion && registry == registryVersion) return true;
        Clear();
        fallbackVersion = fallback;
        registryVersion = registry;
        return !write; // Do not store a result if font mappings changed during the call.
    }

    // Only unconstrained, untrimmed single-line sizes. The hook passes
    // Size.Empty to look up a measurement and ignores empty results.
    private Size Measure(object font, float scale, int fallback, int registry, ReadOnlySpan<char> text, Size value)
    {
        if (text.IsEmpty || text.Length > 256 || !CanAccess(fallback, registry, !value.IsEmpty)) return Size.Empty;
        ref var entry = ref sizes[(string.GetHashCode(text) ^ RuntimeHelpers.GetHashCode(font)) & (sizes.Length - 1)];
        if (value.IsEmpty)
            return ReferenceEquals(entry.Font, font) && entry.Scale == scale && entry.Length == text.Length &&
                text.SequenceEqual(labels.AsSpan(entry.Start, entry.Length)) ? entry.Value : Size.Empty;
        if (usedLabels + text.Length <= labels.Length)
        {
            text.CopyTo(labels.AsSpan(usedLabels));
            entry = new(font, scale, value, usedLabels, text.Length);
            usedLabels += text.Length;
        }
        return Size.Empty;
    }

    private bool Access(object font, float scale, double spacing, int fallback, int registry,
        ReadOnlySpan<char> text, Span<double> widths, bool write)
    {
        if (widths.Length != text.Length || text.IsEmpty || text.Length > 32768 ||
            !CanAccess(fallback, registry, write)) return false;

        // A large editor paragraph gets one separate slot, so a paste
        // cannot evict labels or grow the normal scratch buffers.
        var longRun = text.Length > 512;
        ref var entry = ref (longRun ? ref large :
            ref entries[(string.GetHashCode(text) ^ RuntimeHelpers.GetHashCode(font)) & (entries.Length - 1)]);
        if (!write)
        {
            if (!ReferenceEquals(entry.Font, font) || entry.Scale != scale || entry.Spacing != spacing ||
                entry.Length != text.Length) return false;
            if (!text.SequenceEqual(longRun ? largeText.AsSpan() : characters.AsSpan(entry.Start, entry.Length)))
                return false;
            (longRun ? largeAdvances.AsSpan() : advances.AsSpan(entry.Start, entry.Length)).CopyTo(widths);
            return true;
        }

        if (longRun)
        {
            largeText = text.ToString();
            largeAdvances = widths.ToArray();
            entry = new(font, scale, spacing, 0, text.Length);
        }
        else if (used + text.Length <= characters.Length)
        {
            text.CopyTo(characters.AsSpan(used));
            widths.CopyTo(advances.AsSpan(used));
            entry = new(font, scale, spacing, used, text.Length);
            used += text.Length;
        }
        return false;
    }

    private void Clear()
    {
        if (used > 0)
        {
            Array.Clear(entries);
            characters.AsSpan(0, used).Clear();
            used = 0;
        }
        if (usedLabels != 0)
        {
            Array.Clear(sizes);
            labels.AsSpan(0, usedLabels).Clear();
            usedLabels = 0;
        }
        large = default;
        largeText = null;
        largeAdvances = null;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Direct2DGraphicsFactory.PookieTextAdvances = null!;
        Direct2DGraphicsFactory.PookieTextSize = null!;
        window.FrameRendered -= Clear;
        Clear();
    }
}
#endif
