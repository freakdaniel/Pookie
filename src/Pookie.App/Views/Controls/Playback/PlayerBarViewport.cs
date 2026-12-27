using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

/// <summary>Centers the transport controls and limits the space used by the track caption</summary>
internal sealed class PlayerBarViewport : Panel
{
    internal const int ControlsWidth = 380;
    private readonly Border frame;
    private readonly FrameworkElement trackInfo;

    internal PlayerBarViewport(Border frame, FrameworkElement trackInfo)
    {
        this.frame = frame;
        this.trackInfo = trackInfo;
        Add(frame);
    }

    /// <inheritdoc/>
    protected override Size MeasureContent(Size availableSize)
    {
        var width = Math.Min(1440, availableSize.Width);
        var sideWidth = (width - 72 - ControlsWidth - 24) / 2;
        trackInfo.MaxWidth = Math.Clamp(sideWidth - 48 - 30 - 28 - 28 - 24 - 4, 60, 180);
        frame.Measure(new Size(width, availableSize.Height));
        return new Size(width, frame.DesiredSize.Height);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = Math.Min(1440, finalSize.Width);
        frame.Arrange(new Rect(Bounds.X + (finalSize.Width - width) / 2, Bounds.Y, width, finalSize.Height));
        return finalSize;
    }
}
