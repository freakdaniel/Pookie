using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

internal sealed class LibraryLoadingView : IDisposable
{
    /// <summary>Container that switches between the library and its loading preview</summary>
    public Grid Root { get; }
    /// <summary>Placeholder renderer used while items are loading</summary>
    public LibrarySkeleton Skeleton { get; } = new();
    internal bool FadeInSkeleton { get; set; }
    /// <summary>Whether the placeholder view is currently active</summary>
    public bool Loading { get; private set; }
    internal event Action? ContentRevealed;
    private readonly FrameworkElement content;
    private readonly AnimationClock fade;
    private double previewHeight, skeletonFrom;

    /// <summary>Wraps library content in a loading transition</summary>
    /// <param name="content">Library view to reveal after loading</param>
    /// <param name="preview">Whether to use the preview layout</param>
    public LibraryLoadingView(FrameworkElement content, bool preview = false)
    {
        this.content = content;
        Skeleton.Preview = preview;
        Skeleton.IsVisible = false;
        Root = new Grid().Columns("*").Rows(preview ? "Auto" : "*").Children(content, Skeleton);
        fade = new AnimationClock(TimeSpan.FromMilliseconds(300), Easing.CubicBezier(.2, 0, 0, 1))
        {
            TickCallback = value =>
            {
                if (Loading)
                {
                    Skeleton.Opacity = skeletonFrom + (1 - skeletonFrom) * value;
                    return;
                }
                content.Opacity = value; Skeleton.Opacity = skeletonFrom * (1 - value);
                if (preview && Root.ActualWidth > 0)
                {
                    // Empty/short responses shrink their reserved slot gradually, preserving neighboring sections.
                    content.Measure(new Size(Root.ActualWidth, double.PositiveInfinity));
                    Skeleton.Height = previewHeight + (content.DesiredSize.Height - previewHeight) * value;
                }
            },
            CompletedCallback = () =>
            {
                if (Loading) { Skeleton.Opacity = 1; return; }
                FinishReveal();
            }
        };
    }

    private void FinishReveal()
    {
        if (Loading || !Skeleton.IsVisible) return;
        fade.Stop();
        content.Opacity = 1;
        Skeleton.IsVisible = false;
        Skeleton.Height = double.NaN;
        Skeleton.SetActive(false);
        ContentRevealed?.Invoke();
    }

    /// <summary>Switches between placeholders and loaded content</summary>
    /// <param name="loading">Whether to show placeholders</param>
    /// <param name="animateReveal">Whether to animate the transition to loaded content</param>
    public void SetLoading(bool loading, bool animateReveal = true)
    {
        if (Loading == loading)
        {
            if (!loading && !animateReveal) FinishReveal();
            return;
        }
        Loading = loading;
        fade.Stop();
        content.IsHitTestVisible = !loading;
        if (loading)
        {
            Skeleton.Height = double.NaN;
            skeletonFrom = Skeleton.IsVisible ? Skeleton.Opacity : 0;
            if (!FadeInSkeleton) skeletonFrom = 1;
            content.Opacity = 0; Skeleton.Opacity = skeletonFrom;
            Skeleton.IsVisible = true; Skeleton.SetActive(true);
            if (skeletonFrom < 1) fade.Start();
        }
        else if (animateReveal) { previewHeight = Skeleton.ActualHeight; skeletonFrom = Skeleton.Opacity; fade.Start(); }
        else FinishReveal();
    }

    /// <inheritdoc/>
    public void Dispose() { fade.Stop(); Skeleton.SetActive(false); }
}

internal sealed class LibrarySkeleton : Control
{
    private static readonly GradientStop[] GrayShimmer = [
        new(0, Color.FromRgb(37, 37, 37)), new(.5, Color.FromRgb(53, 53, 53)), new(1, Color.FromRgb(37, 37, 37))];
    private static readonly GradientStop[] WhiteShimmer = [
        new(0, Color.FromArgb(18, 255, 255, 255)), new(.5, Color.FromArgb(40, 255, 255, 255)), new(1, Color.FromArgb(18, 255, 255, 255))];
    internal bool Running => shimmer.IsRunning;
    /// <summary>Uses the condensed preview layout</summary>
    public bool Preview { get; set; }
    /// <summary>Number of preview items represented by the skeleton</summary>
    public int PreviewItems { get; set; } = 6;
    /// <summary>Reserved space below preview artwork</summary>
    public int PreviewCardFooter { get; set; } = 90;
    /// <summary>Vertical gap between preview card rows</summary>
    public int PreviewCardRowGap { get; set; }
    /// <summary>Uses list rows instead of a card grid</summary>
    public bool ListView { get; set; }
    /// <summary>Uses the reduced-height list layout</summary>
    public bool CompactList { get; set; }
    internal IReadOnlyList<int>? StatColumns { get; set; }
    internal int MaxCompactRows { get; set; } = int.MaxValue;
    /// <summary>Enables playlist-specific row placeholders</summary>
    public bool PlaylistRows { get; set; }
    /// <summary>Gap between compact placeholder rows</summary>
    public int CompactRowSpacing { get; set; }
    /// <summary>Restricts the placeholder to the artwork area</summary>
    public bool ArtworkOnly { get; set; }
    internal bool Translucent { get; set; }
    internal Action<IGraphicsContext, Rect, LinearGradientBrush>? DrawPlaceholder { get; set; }
    /// <summary>Uses circular profile placeholders in the leading strip</summary>
    public bool AvatarStrip { get; set; }
    /// <summary>Draws text placeholders without cover images</summary>
    public bool TextOnly { get; set; }
    /// <summary>Uses the layout for comment placeholders</summary>
    public bool CommentRows { get; set; }
    private LoadingRowStyle? loadingRowStyle;
    private double artworkSize = 176;
    private int columns = 6;
    private double phase;
    private bool active;
    private readonly AnimationClock shimmer;

    /// <summary>Creates a placeholder matching the library layout</summary>
    public LibrarySkeleton()
    {
        IsHitTestVisible = false;
        shimmer = new AnimationClock(TimeSpan.FromMilliseconds(1600), Easing.Linear)
        {
            RepeatCount = -1,
            TickCallback = value => { phase = value; InvalidateVisual(); }
        };
    }

    /// <summary>Updates placeholder dimensions and count for the selected layout</summary>
    /// <param name="size">Size of the placeholder in logical units</param>
    /// <param name="count">Number of items</param>
    /// <param name="listView">Whether to use the compact list layout</param>
    public void SetGeometry(double size, int count, bool listView)
    {
        if (artworkSize == size && columns == count && ListView == listView) return;
        artworkSize = size; columns = count; ListView = listView;
        InvalidateMeasure(); InvalidateVisual();
    }

    /// <summary>Applies the placeholder size, count and row style for a paged result</summary>
    /// <param name="size">Size of the placeholder in logical units</param>
    /// <param name="count">Number of items</param>
    /// <param name="style">Layout used for loading rows</param>
    public void ConfigureLoadingRow(double size, int count, LoadingRowStyle style)
    {
        var rowColumns = style == LoadingRowStyle.Card ? 1 : count;
        if (loadingRowStyle == style && artworkSize == size && columns == rowColumns && !double.IsNaN(Height)) return;
        loadingRowStyle = style;
        SetGeometry(size, rowColumns, style == LoadingRowStyle.Waveform);
        Height = style switch { LoadingRowStyle.Compact => 64, LoadingRowStyle.Waveform => TrackRowLayout.Stride, _ => size + 90 };
    }

    /// <summary>Controls animation while the skeleton is visible</summary>
    /// <param name="active">Whether the animation should run</param>
    public void SetActive(bool active)
    {
        this.active = active;
        RefreshAnimation();
    }

    /// <inheritdoc/>
    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);
        // Infinite clocks retain their callbacks. A discarded loading card must stop its clock,
        // even if navigation prevents the image request from publishing its completion.
        RefreshAnimation();
    }

    private void RefreshAnimation()
    {
        if (active && FindVisualRoot() is Window) shimmer.Start(); else shimmer.Stop();
    }
    private double PreviewCardStride => artworkSize + PreviewCardFooter + PreviewCardRowGap;
    private bool CompactRows => StatColumns != null || loadingRowStyle == LoadingRowStyle.Compact || CompactList && ListView;

    /// <inheritdoc/>
    protected override Size MeasureContent(Size availableSize) => new(0,
        !Preview ? 0 : CompactRows
            ? Math.Max(0, PreviewItems * (64 + CompactRowSpacing) - CompactRowSpacing)
            : Math.Max(0, Math.Ceiling(PreviewItems / (double)columns) * PreviewCardStride - PreviewCardRowGap));

    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        var bounds = Bounds;
        if (bounds.IsEmpty) return;
        // The moving gradient extends past both edges. Keep its ink inside the
        // loading slot even during a partial repaint or a shrinking preview.
        context.Save();
        try
        {
            context.IntersectClip(bounds);
            DrawSkeleton(context, bounds);
        }
        finally { context.Restore(); }
    }

    private void DrawSkeleton(IGraphicsContext context, Rect bounds)
    {
        var band = Math.Max(180, bounds.Width * .35);
        var x = bounds.X - band + phase * (bounds.Width + 2 * band);
        var brush = new LinearGradientBrush(new Point(x, bounds.Y), new Point(x + band, bounds.Y + 80),
            Translucent ? WhiteShimmer : GrayShimmer);
        if (DrawPlaceholder != null) { DrawPlaceholder(context, bounds, brush); return; }
        if (ArtworkOnly) { context.FillRectangle(bounds, brush); return; }
        void Block(double left, double top, double width, double height, double radius = 4)
        {
            var rect = new Rect(bounds.X + left, bounds.Y + top, Math.Max(0, width), Math.Min(height, bounds.Height - top));
            if (rect.Width > 0 && rect.Height > 0) context.FillRoundedRectangle(rect, radius, radius, brush);
        }
        if (PlaylistRows)
        {
            for (var y = 0d; y + 64 <= bounds.Height; y += 72)
            {
                Block(8, y + 10, 44, 44, 6);
                Block(64, y + 17, Math.Max(0, Math.Min(220, bounds.Width - 90)), 12);
                Block(64, y + 39, Math.Max(0, Math.Min(90, bounds.Width - 90)), 9);
            }
            return;
        }
        if (AvatarStrip)
        {
            var size = AvatarGroup.AvatarSize;
            var stride = size - AvatarGroup.Overlap;
            var count = Math.Clamp((int)((bounds.Width - size) / stride) + 1, 0, 7);
            for (var index = count - 1; index >= 0; index--)
            {
                var rect = new Rect(bounds.X + index * stride, bounds.Y + AvatarGroup.TopInset, size, size);
                context.FillEllipse(rect, PopupAppearance.AppBackground);
                Block(index * stride + 3, AvatarGroup.TopInset + 3, size - 6, size - 6, (size - 6) / 2);
            }
            return;
        }
        if (CommentRows)
        {
            for (var y = 0d; y + 44 <= bounds.Height; y += 90)
            {
                Block(0, y, 44, 44, 22);
                Block(60, y + 3, Math.Min(140, bounds.Width * .25), 12);
                Block(60, y + 27, Math.Max(0, bounds.Width - 80), 10);
                Block(60, y + 47, Math.Max(0, bounds.Width * .55 - 60), 10);
            }
            return;
        }
        if (TextOnly)
        {
            for (var y = 0d; y < bounds.Height; y += 88)
            {
                Block(0, y + 3, bounds.Width * .72, 12);
                Block(0, y + 26, bounds.Width * .96, 10);
                Block(0, y + 44, bounds.Width * .6, 10);
            }
            return;
        }
        if (CompactRows)
        {
            var rowWidth = bounds.Width - (StatColumns?.Sum() ?? 0);
            for (var i = 0; i < MaxCompactRows; i++)
            {
                var y = i * (64d + CompactRowSpacing);
                if (y >= bounds.Height) break;
                Block(8, y + 10, 44, 44, 5);
                Block(64, y + 17, Math.Min(240, rowWidth * .45), 12);
                Block(64, y + 38, Math.Min(130, rowWidth * .3), 10);
                Block(rowWidth - 50, y + 26, 38, 10);
                if (StatColumns == null) continue;
                var xOffset = rowWidth;
                for (var column = 0; column < StatColumns.Count; column++)
                {
                    var width = column == StatColumns.Count - 1 ? 68 : 30;
                    Block(xOffset + (StatColumns[column] - width) / 2d, y + 27, width, 10);
                    xOffset += StatColumns[column];
                }
            }
            return;
        }
        var rowHeight = ListView ? TrackRowLayout.Stride : PreviewCardStride;
        var rows = Preview ? (int)Math.Ceiling(PreviewItems / (double)columns) : (int)Math.Ceiling(bounds.Height / rowHeight);
        for (var row = 0; row < rows; row++)
        {
            var y = row * rowHeight;
            if (ListView)
            {
                var content = TrackRowLayout.CoverSize + TrackRowLayout.ColumnGap + TrackRowLayout.ContentInset;
                Block(0, y, TrackRowLayout.CoverSize, TrackRowLayout.CoverSize, TrackRowLayout.CornerRadius);
                Block(content, y + TrackRowLayout.VerticalInset, TrackRowLayout.ActionSize, TrackRowLayout.ActionSize, 18);
                Block(content + 46, y + 14, 130, 10); Block(content + 46, y + 33, Math.Min(280, bounds.Width - content - 64), 13);
                Block(content, y + 64, bounds.Width - content - TrackRowLayout.ContentInset, TrackRowLayout.WaveformHeight);
                Block(content, y + 136, 84, TrackRowLayout.ActionSize, 18); Block(content + 96, y + 136, TrackRowLayout.ActionSize, TrackRowLayout.ActionSize, 18);
            }
            else for (var column = 0; column < columns; column++)
            {
                if (Preview && row * columns + column >= PreviewItems) break;
                var left = column * (artworkSize + 24);
                Block(left, y, artworkSize, artworkSize, 6);
                Block(left, y + artworkSize + 11, artworkSize * .76, 12);
                Block(left, y + artworkSize + 34, artworkSize * .5, 10);
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnDispose() { shimmer.Stop(); base.OnDispose(); }
}
