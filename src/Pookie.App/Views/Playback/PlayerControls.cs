using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;

namespace Pookie.App;

internal sealed class PlayerControls
{
    internal readonly PlayerBackdrop Backdrop = new();
    internal readonly TransitionContentControl MiniArtworkFade = new() { IsHitTestVisible = false };
    internal readonly Image OutgoingMiniArtwork = new Image().StretchMode(Stretch.UniformToFill);
    internal Border OutgoingMiniCover { get; set; } = null!;
    internal Button PlayerPlayButton { get; set; } = null!;
    internal (IImageSource Source, long Generation)? QueuedMiniArtwork;
    internal Slider VolumeSlider { get; set; } = null!;
    internal readonly List<HoverReveal> HoverReveals = [];
    internal ExpandedPlayerController Expanded { get; set; } = null!;
    internal readonly ObservableValue<string> Artist = new(UiText.Get("player.soundcloudMusic"));
    internal Image Artwork { get; set; } = null!;
    internal readonly ObservableValue<string> CurrentTime = new("0:00");
    internal readonly ObservableValue<bool> IsMuted = new(false);
    internal LyricsPanelController Lyrics { get; set; } = null!;
    internal readonly ObservableValue<bool> PlayerVisible = new(false);
    internal double PreviousVolume = 70;
    internal Slider Progress => Timeline.Slider;
    internal PlaybackTimeline Timeline { get; set; } = null!;
    internal readonly ObservableValue<string> Title = new(UiText.Get("player.chooseTrack"));
    internal readonly ObservableValue<string> TotalTime = new("0:00");
    internal readonly ObservableValue<double> Volume = new(70);
}
