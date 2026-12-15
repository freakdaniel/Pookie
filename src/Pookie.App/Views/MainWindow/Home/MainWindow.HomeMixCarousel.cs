using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Animation;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private StackPanel homeMixSection = null!;
    private MixCarousel homeMixCarousel = null!;
    private TextBlock homeMixStatus = null!;
    private TransitionContentControl homeMixCaption = null!;

    private FrameworkElement HomeMixCarouselView()
    {
        homeMixCarousel = new MixCarousel(this);
        homeMixCaption = new TransitionContentControl
        {
            Transition = ContentTransition.CreateSlide(SlideDirection.Up, durationMs: 220, easing: Easing.CubicBezier(.2, 0, 0, 1))
        };
        var captionViewport = new Border().Height(46).BorderThickness(0).ClipToBounds().Child(homeMixCaption);
        homeMixStatus = new TextBlock().FontSize(13).Foreground(Muted).CenterHorizontal().IsVisible(false);
        var stage = new Grid().Columns("*").Rows("Auto").Children(
            homeMixCarousel.Top().Margin(0, 2, 0, 0),
            new TextBlock().Text(UiText.Get("home.mixesForYou")).FontSize(26).Bold().CenterHorizontal().Top().IsHitTestVisible(false));
        // Composite the projected covers together when the page moves.
        // Changes to the carousel pose or artwork invalidate the stage.
        if (OperatingSystem.IsLinux()) stage.CacheMode = new BitmapCache();
        return homeMixSection = new StackPanel().Vertical().Spacing(5).Children(
            stage, captionViewport, homeMixStatus).IsVisible(false);
    }

    private void RenderHomeMixCarousel(LibraryItem[] mixes)
    {
        var hasMixes = mixes.Length > 0;
        var status = hasMixes ? "" : homePending.Contains("mixes") ? UiText.Get("mixes.loading") :
            homeErrors.Contains("mixes") ? UiText.Get("mixes.loadFailed") : "";
        homeMixStatus.Text = status;
        homeMixStatus.IsVisible = status.Length > 0;
        homeMixSection.IsVisible = hasMixes || homeMixStatus.IsVisible;
        homeMixCarousel.IsVisible = hasMixes;
        if (homeMixCaption.Parent is Border captionViewport) captionViewport.IsVisible = hasMixes;
        if (!homeMixCarousel.SetItems(mixes)) return;
        RefreshHomeMixPlayback();
        RefreshHomeMixMotion();
    }

    private void SetHomeMixCaption(LibraryItem? mix)
    {
        homeMixCaption.Content = mix == null ? null : new StackPanel().Vertical().Spacing(3).CenterVertical().Children(
            new TextBlock().Text(mix.Title).FontSize(18).SemiBold().CenterHorizontal().TextTrimming(TextTrimming.CharacterEllipsis),
            new TextBlock().Text(mix.Playlist?.ShortDescription ?? "").FontSize(13).Foreground(Muted)
                .CenterHorizontal().TextTrimming(TextTrimming.CharacterEllipsis).IsVisible(!string.IsNullOrWhiteSpace(mix.Playlist?.ShortDescription)));
    }

    private void RefreshHomeMixPlayback() =>
        homeMixCarousel?.UpdatePlayback(current != null ? playbackQueue.Context?.Key : null, isPlaying.Value);

    private void RefreshHomeMixMotion()
    {
        if (homeMixCarousel == null) return;
        if (Window?.ClientSize.Width is > 0 and var width) homeMixCarousel.SetViewportWidth(width);
        homeMixCarousel.SetMotionActive(!disposed && page.Value == Page.Home && Window is { IsActive: true, WindowState: not WindowState.Minimized } &&
            workspace.IsVisible && expandedHost?.IsVisible != true && homeMixSection.IsVisible && homeMixCarousel.ActualWidth > 0 &&
            homeMixCarousel.Bounds.Bottom > startupHeader.Bounds.Bottom && homeMixCarousel.Bounds.Y < homeScroll.Bounds.Bottom);
    }
}
