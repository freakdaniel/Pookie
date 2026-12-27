using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

// Align button edges with the URL row; captions keep their natural width.
internal sealed class ShareDestinationsRow : Panel
{
    private const double ButtonSize = 56;
    internal ShareDestinationsRow() { Height = 80; CacheMode = new BitmapCache(); }

    /// <inheritdoc/>
    protected override Size MeasureContent(Size availableSize)
    {
        var width = 0d;
        foreach (var child in Children)
        {
            child.Measure(new(double.PositiveInfinity, availableSize.Height));
            width += Math.Max(ButtonSize, child.DesiredSize.Width) + 8;
        }
        return new(double.IsFinite(availableSize.Width) ? availableSize.Width : Math.Max(0, width - 8), Height);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var count = Children.Count;
        var scale = GetDpi() / 96d;
        var button = Math.Round(ButtonSize * scale);
        var step = count > 1 ? Math.Max(0, Math.Round(finalSize.Width * scale) - button) / (count - 1) : 0;
        for (var index = 0; index < count; index++)
        {
            var child = Children[index];
            // Snap the button first. Give an odd-width caption equal whole
            // pixel outsets so it cannot shift the button by a second pixel.
            var outset = Math.Max(0, Math.Ceiling((child.DesiredSize.Width * scale - button) / 2));
            child.Arrange(new(Bounds.X + (Math.Round(step * index) - outset) / scale,
                Bounds.Y, (button + 2 * outset) / scale, child.DesiredSize.Height));
        }
        return finalSize;
    }
}
