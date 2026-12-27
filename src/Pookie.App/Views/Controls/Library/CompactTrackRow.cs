using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Compact track layout shared by the queue, playlists, chat attachments and search</summary>
internal sealed record CompactTrackRow(Grid Root, Image Cover, TrackArtworkOverlay Overlay, Button Like,
    Image Heart, TextBlock Title, TextBlock Author, TextBlock Duration, InkBorder HoverFill, Button OpenButton)
{
    /// <summary>Recording currently bound to this reusable control</summary>
    public SoundCloudTrack? Track { get; set; }
    /// <summary>Whether the pointer is over the current row</summary>
    public bool Hovered { get; set; }
    /// <summary>Queue occurrence ID, distinguishing repeated tracks</summary>
    public long? EntryId { get; set; }
    /// <summary>Whether to use the collection-specific row layout</summary>
    public bool CollectionRow { get; init; }
    /// <summary>Position of this occurrence in the source collection</summary>
    public int SourceIndex { get; set; }
    /// <summary>Optional button opening the row action menu</summary>
    public Button? More { get; set; }
    /// <summary>Menu item reflecting the current repost state</summary>
    public MenuItem? RepostMenu { get; set; }
    /// <summary>Play or pause control on the cover overlay</summary>
    public Button PlaybackButton => Overlay.PlaybackButton!;
    /// <summary>Container for track metadata</summary>
    public InkBorder Summary { get; init; } = null!;
    /// <summary>Container for row actions</summary>
    public InkBorder Actions { get; init; } = null!;
    /// <summary>Layout for the controls at the end of the row</summary>
    public CompactTrackTail Trailing { get; init; } = null!;
    /// <summary>Optional panel for context-specific actions</summary>
    public StackPanel? ExtraActions { get; set; }
    /// <summary>Container for the play count and its icon</summary>
    public StackPanel PlayCountLine { get; init; } = null!;
    /// <summary>Formatted play count label</summary>
    public TextBlock Plays { get; init; } = null!;
    /// <summary>Optional inline repost action</summary>
    public Button? Repost { get; set; }
    /// <summary>Image reflecting the current repost state</summary>
    public Image? RepostIcon { get; set; }
    /// <summary>Enables the smallest compact layout</summary>
    public bool Miniature { get; init; }
    /// <summary>Buttons participating in row action visibility changes</summary>
    public Button[] ActionButtons { get; set; } = [];
    /// <summary>Image address, fallback and target size for the latest cover request</summary>
    public (string? Url, string Fallback, int Side)? ArtworkRequest { get; set; }
    /// <summary>Version used to discard outdated artwork callbacks</summary>
    public long ArtworkGeneration { get; set; }

    internal Image GoPlusBadge { get; init; } = null!;

    internal const int CoverSize = 44;

    internal static StackPanel CreatePlayCountLine(TextBlock count, double iconSize, Color color) =>
        new StackPanel().Horizontal().Spacing(3).Right().CenterVertical().Children(
            Icons.View("play-solid", iconSize, color).Opacity(color.A / 255d).CenterVertical(), count.CenterVertical());

    internal static CompactTrackRow Create(Func<Image, Grid> artworkLayer, Func<Image, Action, TrackArtworkOverlay> playback,
        Action<SoundCloudTrack> select, Color? secondary, bool collectionRow, bool dense, bool miniature)
    {
        var coverSize = miniature ? 20 : dense ? 32 : CoverSize;
        var cover = new Image().Width(coverSize).Height(coverSize).StretchMode(Stretch.UniformToFill);
        CompactTrackRow row = null!;
        var overlay = playback(cover, () => { if (row.Track is { } track) select(track); })
            .Width(coverSize).Height(coverSize);
        var frame = new Border().Width(coverSize).Height(coverSize).CornerRadius(5).ClipToBounds()
            .Child(artworkLayer(cover).Children(overlay));
        var badge = Icons.GoPlus();
        var title = new TextBlock().FontSize(dense ? 12 : 14).SemiBold().Left().Height(dense ? 18 : 21).TextTrimming(TextTrimming.CharacterEllipsis);
        var author = new TextBlock().FontSize(dense ? 11 : 12).Foreground(secondary ?? TextAppearance.Secondary).Height(dense ? 16 : 19).TextTrimming(TextTrimming.CharacterEllipsis).IsVisible(!miniature);
        var duration = new TextBlock { TextAlignment = TextAlignment.Right }.Width(CompactTrackTail.StatisticsWidth).FontSize(12).Foreground(secondary ?? TextAppearance.Secondary).Right();
        var plays = new TextBlock().FontSize(10).Foreground(secondary ?? TextAppearance.Secondary).Right();
        var playLine = CreatePlayCountLine(plays, 10, secondary ?? TextAppearance.MutedIcon).IsVisible(!miniature);
        var statistics = new StackPanel().Vertical().Spacing(2).Right().CenterVertical().Children(duration, playLine);
        var heart = Icons.View("heart", 17, TextAppearance.MutedIcon).CenterHorizontal().CenterVertical();
        var like = TrackButtons.Icon(heart, () => { }, TrackButtons.Text, 32).CenterVertical().IsVisible(!miniature);
        if (collectionRow && OperatingSystem.IsWindows() && like is MaterialTrackButton material) material.BakeGlyphOpacity = true;
        // These are opacity layers, not rounded surfaces: avoid a mask per row.
        var summary = new InkBorder().CornerRadius(0).Background(Color.Transparent).Content(statistics);
        var actions = new InkBorder().CornerRadius(0).Background(Color.Transparent);
        actions.Strength = 0; actions.IsHitTestVisible = false;
        var trailing = new CompactTrackTail(like, summary, actions, miniature);
        actions.IsVisible = !miniature; like.IsVisible = !miniature;
        var action = new Button().Background(Color.Transparent).BorderThickness(0).Padding(0)
            .Content(new Grid().Columns($"{coverSize},*").Rows("*").Spacing(12).Children(frame.Column(0).CenterVertical(),
                new StackPanel().Vertical().CenterVertical().Column(1).Children(Icons.WithGoPlus(badge, title), author)));
        ((FrameworkElement)action.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
        var verticalPadding = miniature ? 0 : 6;
        const int highlightInset = 2;
        var root = new ViewportGrid().Columns("*,Auto").Rows("*")
            .Spacing(miniature ? 4 : 8).Padding(miniature ? 0 : 8, verticalPadding).Height(miniature ? 24 : dense ? 48 : 64);
        var hoverFill = new InkBorder().CornerRadius(10).Background(Color.FromArgb(22, 255, 255, 255))
            .BorderThickness(0).Padding(0).Margin(miniature ? 0 : -8, highlightInset - verticalPadding).Column(0).ColumnSpan(2);
        hoverFill.Strength = 0;
        hoverFill.Transitions = [Transition.Create(InkBorder.StrengthProperty, 150)];
        hoverFill.IsHitTestVisible = false;
        root.Children(hoverFill, action.Column(0), trailing.Column(1));
        if (collectionRow && OperatingSystem.IsLinux()) root.CacheMode = new BitmapCache();
        row = new CompactTrackRow(root, cover, overlay, like, heart, title, author, duration, hoverFill, action)
        { CollectionRow = collectionRow, Summary = summary, Actions = actions, Trailing = trailing,
            Plays = plays, PlayCountLine = playLine, Miniature = miniature, GoPlusBadge = badge };
        row.ShowActions(false, animate: false);
        root.SizeChanged += e =>
        {
            var wide = !miniature && e.NewSize.Width >= CompactTrackTail.FullActionsThreshold;
            if (row.ExtraActions is { } extras) extras.IsVisible = wide;
            trailing.Width = miniature ? 48 : wide ? CompactTrackTail.FullWidth : CompactTrackTail.CompactWidth;
        };
        return row;
    }

    internal void ShowMetadata(SoundCloudTrack track)
    {
        GoPlusBadge.IsVisible = track.IsGoPlus;
        Title.Text = track.Title; Author.Text = track.Author; Duration.Text = TrackText.FormatTime(track.DurationSeconds);
        Plays.Text = track.PlaybackCount is { } count ? TrackText.ShortCount(count) : "—";
        PlayCountLine.IsVisible = !Miniature && track.Id > 0;
        Like.IsVisible = !Miniature && track.Id > 0;
        Actions.IsVisible = !Miniature && track.Id > 0;
    }

    internal void ShowActions(bool show, bool animate = true)
    {
        show &= !Miniature && Track is { Id: > 0 };
        Trailing.SetExpanded(show, animate);
        foreach (var button in ActionButtons) button.IsTabStop = show;
    }
}
