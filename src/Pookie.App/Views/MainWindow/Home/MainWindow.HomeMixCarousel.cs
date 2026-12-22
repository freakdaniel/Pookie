using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private HomeMixView homeMix = null!;

    private FrameworkElement HomeMixCarouselView()
    {
        homeMix = new(new(covers.ArtworkLayer, covers.StopCardArtwork, LoadMixArtwork),
            item => Run(() => PlayLibraryCollectionAsync(item)), item => Run(() => OpenLibraryItemAsync(item)));
        return homeMix.Root;
    }

    private void LoadMixArtwork(Image artwork, LibraryItem item, Func<bool> currentCard, Action refresh)
    {
        covers.SetCollectionArtwork(artwork, item);
        refresh();
        Run(async () =>
        {
            var source = await artworkLoader.GetCollectionArtworkAsync(item);
            if (disposed || !currentCard()) return;
            covers.SetCollectionArtwork(artwork, item, source, finished: true);
            refresh();
        });
    }

    private void RenderHomeMixCarousel(LibraryItem[] mixes)
    {
        if (!homeMix.Render(mixes, homePending.Contains("mixes"), homeErrors.Contains("mixes"))) return;
        RefreshHomeMixPlayback();
        RefreshHomeMixMotion();
    }

    private void RefreshHomeMixPlayback() =>
        homeMix?.Carousel.UpdatePlayback(current != null ? playbackQueue.Context?.Key : null, isPlaying.Value);

    private void RefreshHomeMixMotion()
    {
        if (homeMix == null) return;
        if (Window?.ClientSize.Width is > 0 and var width) homeMix.Carousel.SetViewportWidth(width);
        homeMix.Carousel.SetMotionActive(!disposed && page.Value == Page.Home && Window is { IsActive: true, WindowState: not WindowState.Minimized } &&
            workspace.IsVisible && fullPlayer?.Host?.IsVisible != true && homeMix.Root.IsVisible && homeMix.Carousel.ActualWidth > 0 &&
            homeMix.Carousel.Bounds.Bottom > startupHeader.Bounds.Bottom && homeMix.Carousel.Bounds.Y < homeScroll.Bounds.Bottom);
    }
}
