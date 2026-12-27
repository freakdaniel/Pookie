using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed record ChatMusicGroup(string[] Urls, string Key, string? Name);

/// <summary>Sizes a track in a multi-link message while keeping the message footer visible</summary>
internal sealed class ChatCompactMusicView(CompactTrackRow row, ChatMusicGroup group, string url) : Panel, IChatMusicFooter
{
    internal readonly CompactTrackRow Row = row;
    internal readonly ChatMusicLoading Loading = new(row.Root, compact: true);
    internal readonly ChatMusicGroup Group = group;
    internal readonly string Url = url;
    internal LibraryItem? Item;
    internal Func<bool> IsCurrent = () => false;
    private double footerReserve;
    /// <inheritdoc/>
    public void ReserveFooter(double width) { footerReserve = width; Row.Root.Padding = new Thickness(8, 6, 8 + width, 6); }
    internal ChatCompactMusicView Initialize() { Add(Loading); return this; }
    /// <inheritdoc/>
    protected override Size MeasureContent(Size availableSize)
    {
        Row.Title.Measure(new(double.PositiveInfinity, 21)); Row.Author.Measure(new(double.PositiveInfinity, 19));
        Row.Duration.Measure(new(double.PositiveInfinity, 24));
        var natural = Math.Max(Row.Title.DesiredSize.Width, Row.Author.DesiredSize.Width) + 120 + Row.Duration.DesiredSize.Width + footerReserve;
        var width = Math.Min(double.IsFinite(availableSize.Width) ? availableSize.Width : 460, Math.Clamp(natural, 300, 460));
        Loading.Measure(new(width, 64)); return new(width, 64);
    }
    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    { Loading.Arrange(new(Bounds.X, Bounds.Y, finalSize.Width, finalSize.Height)); return finalSize; }
}

/// <summary>Fits a single shared track and its loading state to the width of the conversation</summary>
internal sealed class ChatMusicView(LikedTrackRow row) : Panel, IChatMusicFooter
{
    internal readonly LikedTrackRow Row = row;
    internal readonly ChatMusicLoading Loading = new(row.Root, compact: false);
    internal Task WaveformLoad = Task.CompletedTask;
    internal LibraryItem? Item;
    internal SoundCloudTrack? PreviewTrack;
    internal ChatMusicGroup Group = null!;
    internal Func<bool> IsCurrent = () => false;
    /// <inheritdoc/>
    public void ReserveFooter(double width) => Row.ReserveFooter(width);
    internal ChatMusicView Initialize() { Add(Loading); return this; }
    /// <inheritdoc/>
    protected override Size MeasureContent(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? Math.Min(560, availableSize.Width) : 560;
        Row.FitEmbedded(width); Loading.Measure(new Size(width, TrackRowLayout.EmbeddedHeight));
        return new(width, TrackRowLayout.EmbeddedHeight);
    }
    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    { Loading.Arrange(new Rect(Bounds.X, Bounds.Y, finalSize.Width, finalSize.Height)); return finalSize; }
}

// A backdrop fills the card but never participates in its desired size.
internal sealed class ChatMusicSurface(FrameworkElement content, Image backdrop, ChatBubbleContent body) : Panel
{
    private readonly Border scrim = new Border().Background(ArtworkBackdrop.CardScrim).IsHitTestVisible(false);
    private readonly Border caption = new Border().IsHitTestVisible(false);
    internal ChatMusicSurface Initialize() { Add(backdrop); Add(scrim); Add(caption); Add(content); return this; }
    /// <inheritdoc/>
    protected override Size MeasureContent(Size availableSize)
    {
        content.Measure(availableSize); backdrop.Measure(content.DesiredSize); scrim.Measure(content.DesiredSize);
        return content.DesiredSize;
    }
    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var area = new Rect(Bounds.X, Bounds.Y, finalSize.Width, finalSize.Height);
        backdrop.Arrange(area); scrim.Arrange(area); content.Arrange(area);
        caption.Background = body.CaptionBackground;
        var top = body.MusicCaptionTop;
        caption.Arrange(new Rect(Bounds.X, top, finalSize.Width, Math.Max(0, Bounds.Bottom - top)));
        return finalSize;
    }
}
