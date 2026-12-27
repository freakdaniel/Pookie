using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Reusable grid tile with independent track navigation and cover playback</summary>
internal sealed class LikedTrackTile
{
    /// <summary>Recording currently bound to this reusable control</summary>
    public SoundCloudTrack? Track
    {
        get;
        set
        {
            field = value;
            GoPlusBadge.IsVisible = value?.IsGoPlus == true;
        }
    }
    internal Image GoPlusBadge { get; } = Icons.GoPlus().Top().Right().Margin(8);
    /// <summary>Container presented by the parent items control</summary>
    public Button Root { get; }
    /// <summary>Image control displaying the recording's cover</summary>
    public Image Cover { get; } = new Image().StretchMode(Stretch.UniformToFill);
    /// <summary>Label for the recording title</summary>
    public TextBlock Title { get; } = new TextBlock().FontSize(13).SemiBold().Height(20)
        .TextTrimming(TextTrimming.CharacterEllipsis);
    /// <summary>Label for the uploader or artist</summary>
    public TextBlock Author { get; } = new TextBlock().FontSize(12).SemiBold().Foreground(TextAppearance.Secondary).Height(19)
        .TextTrimming(TextTrimming.CharacterEllipsis);
    private readonly Border artworkFrame;
    private readonly TrackArtworkOverlay overlay;
    private readonly ArtworkHoverZoom zoom;
    private readonly Func<bool>? pauseHover;
    internal Button PlaybackButton => overlay.PlaybackButton!;
    internal bool ShowsPause => overlay.ShowsPause;

    // A bitmap cache on Root would rebuild two offscreen surfaces whenever
    // the play buttons crossfade. Keep their live opacity in the scene.
    internal LikedTrackTile(Func<Image, Grid> artworkLayer, Func<Image, Action, TrackArtworkOverlay> playback,
        Action<SoundCloudTrack> select, Action<SoundCloudTrack> open, string marker, Func<bool>? pauseHover)
    {
        this.pauseHover = pauseHover;
        overlay = playback(Cover, () => { if (Track is { } track) select(track); });
        zoom = new ArtworkHoverZoom(artworkLayer(Cover).Children(overlay, GoPlusBadge));
        artworkFrame = new Border().CornerRadius(TrackRowLayout.CornerRadius).ClipToBounds()
            .Child(zoom);
        Root = new Button().Background(Color.Transparent).BorderBrush(Color.Transparent).BorderThickness(0).Padding(0).Top()
            .Content(new StackPanel().Vertical().Spacing(1).Children(
                artworkFrame,
                new Grid().Columns("14,*").Rows("20").Spacing(4).Margin(0, 7, 0, 0).Children(
                    Icons.View(marker, 13, TextAppearance.MutedIcon).CenterVertical().Column(0), Title.Column(1)),
                Author))
            .OnMouseEnter(_ => RefreshHover())
            .OnMouseLeave(_ => RefreshHover())
            .OnClick(() => { if (Track is { } track) open(track); });
    }

    /// <summary>Updates tile geometry for the current grid</summary>
    /// <param name="size">Tile size in logical units</param>
    public void SetSize(double size)
    {
        Root.Width = size;
        artworkFrame.Width = size; artworkFrame.Height = size;
        Cover.Width = size; Cover.Height = size;
        Author.Width = size;
    }

    /// <summary>Updates the selected track's playback affordance, optionally animating the change</summary>
    /// <param name="selected">Whether this row represents the current recording</param>
    /// <param name="playing">Whether playback is active</param>
    /// <param name="animate">Whether to animate the state change</param>
    public void SetPlaying(bool selected, bool playing, bool animate = true)
    {
        RefreshHover();
        overlay.SetPlaying(selected, playing, animate);
    }
    internal void RefreshHover()
    {
        var scrolling = pauseHover?.Invoke() == true;
        var hovered = Track != null && Root.IsMouseOver && !scrolling;
        overlay.SetHovered(hovered && PlaybackButton.IsEnabled, animate: !scrolling);
        zoom.SetHovered(hovered, animate: !scrolling);
    }
    internal double OverlayOpacity => overlay.Opacity;
    /// <summary>Clears track-specific state before the next binding</summary>
    public void Reset() => overlay.Reset();
}
