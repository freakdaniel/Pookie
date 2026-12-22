using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Animation;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Owns the mixes carousel, animated caption and section loading states.</summary>
internal sealed class HomeMixView
{
    internal StackPanel Root { get; }
    internal MixCarousel Carousel { get; }
    private readonly TextBlock homeMixStatus;
    private readonly TransitionContentControl homeMixCaption;
    private readonly Border captionViewport;

    internal HomeMixView(MixArtwork artwork, Action<LibraryItem> play, Action<LibraryItem> open)
    {
        Carousel = new MixCarousel(artwork, play, open, SetHomeMixCaption);
        homeMixCaption = new TransitionContentControl
        {
            Transition = ContentTransition.CreateSlide(SlideDirection.Up, durationMs: 220, easing: Easing.CubicBezier(.2, 0, 0, 1))
        };
        captionViewport = new Border().Height(46).BorderThickness(0).ClipToBounds().Child(homeMixCaption);
        homeMixStatus = new TextBlock().FontSize(13).Foreground(TextAppearance.Secondary).CenterHorizontal().IsVisible(false);
        var stage = new Grid().Columns("*").Rows("Auto").Children(
            Carousel.Top().Margin(0, 2, 0, 0),
            new TextBlock().Text(UiText.Get("home.mixesForYou")).FontSize(26).Bold().CenterHorizontal().Top().IsHitTestVisible(false));
        // Composite the projected covers together when the page moves.
        // Changes to the carousel pose or artwork invalidate the stage.
        if (OperatingSystem.IsLinux()) stage.CacheMode = new BitmapCache();
        Root = new StackPanel().Vertical().Spacing(5).Children(
            stage, captionViewport, homeMixStatus).IsVisible(false);
    }

    internal bool Render(LibraryItem[] mixes, bool loading, bool failed)
    {
        var hasMixes = mixes.Length > 0;
        var status = hasMixes ? "" : loading ? UiText.Get("mixes.loading") :
            failed ? UiText.Get("mixes.loadFailed") : "";
        homeMixStatus.Text = status;
        homeMixStatus.IsVisible = status.Length > 0;
        Root.IsVisible = hasMixes || homeMixStatus.IsVisible;
        Carousel.IsVisible = hasMixes;
        captionViewport.IsVisible = hasMixes;
        return Carousel.SetItems(mixes);
    }

    private void SetHomeMixCaption(LibraryItem? mix)
    {
        homeMixCaption.Content = mix == null ? null : new StackPanel().Vertical().Spacing(3).CenterVertical().Children(
            new TextBlock().Text(mix.Title).FontSize(18).SemiBold().CenterHorizontal().TextTrimming(TextTrimming.CharacterEllipsis),
            new TextBlock().Text(mix.Playlist?.ShortDescription ?? "").FontSize(13).Foreground(TextAppearance.Secondary)
                .CenterHorizontal().TextTrimming(TextTrimming.CharacterEllipsis).IsVisible(!string.IsNullOrWhiteSpace(mix.Playlist?.ShortDescription)));
    }
}
