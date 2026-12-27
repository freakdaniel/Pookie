using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

internal sealed partial class StudioPage
{
    internal LibraryLoadingView MetricsLoading { get; private set; } = null!;
    internal LibraryLoadingView HeaderLoading { get; private set; } = null!;

    private static void DrawMetrics(IGraphicsContext context, Rect bounds, LinearGradientBrush brush)
    {
        const double gap = 12;
        var width = (bounds.Width - 3 * gap) / 4;
        if (width <= 82) return;
        ReadOnlySpan<int> labels = [98, 56, 44, 90];
        for (var i = 0; i < labels.Length; i++)
        {
            var x = bounds.X + i * (width + gap);
            var y = bounds.Center.Y;
            context.FillRoundedRectangle(new Rect(x, bounds.Y, width, bounds.Height), 16, 16, TrackButtons.OnPrimary);
            context.FillRoundedRectangle(new Rect(x + 12, y - 24, 48, 48), 12, 12, brush);
            context.FillRoundedRectangle(new Rect(x + 70, y - 19, Math.Min(58, width - 82), 18), 5, 5, brush);
            context.FillRoundedRectangle(new Rect(x + 70, y + 11, Math.Min(labels[i], width - 82), 11), 4, 4, brush);
        }
    }

    private void DrawHeader(IGraphicsContext context, Rect bounds, LinearGradientBrush brush)
    {
        // Use the arranged controls so translations and unlimited plans keep their exact footprint.
        var trigger = Search.Trigger.Bounds;
        var titleWidth = Math.Min(100, trigger.X - bounds.X - 12);
        if (titleWidth > 0)
            context.FillRoundedRectangle(new Rect(bounds.X, bounds.Center.Y - 9, titleWidth, 18), 5, 5, brush);
        context.FillRoundedRectangle(trigger, 18, 18, brush);
        if (QuotaButton.IsVisible) context.FillRoundedRectangle(QuotaButton.Bounds, 14, 14, brush);
        context.FillRoundedRectangle(DraftButton.Bounds, 18, 18, brush);

        var start = bounds.Right - StatColumns.Sum();
        context.FillRoundedRectangle(new Rect(start, bounds.Y, bounds.Right - start, bounds.Height), 18, 18, TrackButtons.OnPrimary);
        ReadOnlySpan<int> labels = [94, 40, 52, 82, 44];
        for (var i = 0; i < StatColumns.Length; i++)
        {
            var left = start + (StatColumns[i] - labels[i]) / 2d;
            context.FillRoundedRectangle(new Rect(left, bounds.Center.Y - 5, labels[i], 10), 4, 4, brush);
            start += StatColumns[i];
        }
    }
}
