using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private sealed class LikedTrackTile
    {
        /// <summary>Recording currently bound to this reusable control.</summary>
        public SoundCloudTrack? Track { get; set; }
        /// <summary>Container presented by the parent items control.</summary>
        public Button Root { get; }
        /// <summary>Image control displaying the recording's cover.</summary>
        public Image Cover { get; } = new Image().StretchMode(Stretch.UniformToFill);
        /// <summary>Label for the recording title.</summary>
        public TextBlock Title { get; } = new TextBlock().FontSize(13).SemiBold().Height(20)
            .TextTrimming(TextTrimming.CharacterEllipsis);
        /// <summary>Label for the uploader or artist.</summary>
        public TextBlock Author { get; } = new TextBlock().FontSize(12).SemiBold().Foreground(Muted).Height(19)
            .TextTrimming(TextTrimming.CharacterEllipsis);
        private readonly Border artworkFrame;
        private readonly TrackArtworkOverlay overlay;
        private readonly ArtworkHoverZoom zoom;
        private readonly Func<bool>? pauseHover;
        internal Button PlaybackButton => overlay.PlaybackButton!;
        internal bool ShowsPause => overlay.ShowsPause;

        // A bitmap cache on Root would rebuild two offscreen surfaces whenever
        // the play buttons crossfade. Keep their live opacity in the scene.
        public LikedTrackTile(MainWindow owner, Action<SoundCloudTrack> select, Action<SoundCloudTrack> open, string marker = "heart-filled",
            Func<bool>? pauseHover = null)
        {
            this.pauseHover = pauseHover;
            overlay = owner.CreateCoverPlayback(Cover, () => { if (Track is { } track) select(track); });
            zoom = new ArtworkHoverZoom(owner.ArtworkLayer(Cover).Children(overlay));
            artworkFrame = new Border().CornerRadius(TrackRowLayout.CornerRadius).ClipToBounds()
                .Child(zoom);
            Root = new Button().Background(Color.Transparent).BorderBrush(Color.Transparent).BorderThickness(0).Padding(0).Top()
                .Content(new StackPanel().Vertical().Spacing(1).Children(
                    artworkFrame,
                    new Grid().Columns("14,*").Rows("20").Spacing(4).Margin(0, 7, 0, 0).Children(
                        Icons.View(marker, 13, MutedIcon).CenterVertical().Column(0), Title.Column(1)),
                    Author))
                .OnMouseEnter(_ => RefreshHover())
                .OnMouseLeave(_ => RefreshHover())
                .OnClick(() => { if (Track is { } track) open(track); });
            owner.AttachUserLink(Author, () => Track?.User);
        }

        /// <summary>Updates tile geometry for the current grid.</summary>
        public void SetSize(double size)
        {
            Root.Width = size;
            artworkFrame.Width = size; artworkFrame.Height = size;
            Cover.Width = size; Cover.Height = size;
            Author.Width = size;
        }

        /// <summary>Updates the selected track's playback affordance, optionally animating the change.</summary>
        public void SetPlaying(bool selected, bool playing, bool animate = true)
        {
            RefreshHover();
            overlay.SetPlaying(selected, playing, animate);
        }
        internal void RefreshHover()
        {
            var scrolling = pauseHover?.Invoke() == true;
            var hovered = Track != null && Root.IsMouseOver && !scrolling;
            overlay.SetHovered(hovered, animate: !scrolling);
            zoom.SetHovered(hovered, animate: !scrolling);
        }
        internal double OverlayOpacity => overlay.Opacity;
        /// <summary>Clears track-specific state before the next binding.</summary>
        public void Reset() => overlay.Reset();
    }
}
