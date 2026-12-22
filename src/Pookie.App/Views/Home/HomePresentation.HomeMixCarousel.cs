using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class HomePresentation
{
    internal HomeMixView HomeMix { get; private set; } = null!;

    private FrameworkElement HomeMixCarouselView()
    {
        HomeMix = new(new(Ui.Artwork.Covers.ArtworkLayer, Ui.Artwork.Covers.StopCardArtwork, LoadMixArtwork),
            item => Ui.Runtime.Run(() => Ui.Library.PlayLibraryCollectionAsync(item)), item => Ui.Runtime.Run(() => Ui.Library.OpenLibraryItemAsync(item)));
        return HomeMix.Root;
    }

    private void LoadMixArtwork(Image artwork, LibraryItem item, Func<bool> currentCard, Action refresh)
    {
        Ui.Artwork.Covers.SetCollectionArtwork(artwork, item);
        refresh();
        Ui.Runtime.Run(async () =>
        {
            var source = await Ui.Artwork.Loader.GetCollectionArtworkAsync(item);
            if (Ui.Runtime.IsDisposed || !currentCard()) return;
            Ui.Artwork.Covers.SetCollectionArtwork(artwork, item, source, finished: true);
            refresh();
        });
    }

    private void RenderHomeMixCarousel(LibraryItem[] mixes)
    {
        if (!HomeMix.Render(mixes, HomePending.Contains("mixes"), HomeErrors.Contains("mixes"))) return;
        RefreshHomeMixPlayback();
        RefreshHomeMixMotion();
    }

    internal void RefreshHomeMixPlayback() =>
        HomeMix?.Carousel.UpdatePlayback(Ui.PlaybackState.CurrentTrack != null ? Ui.Queue.State.Context?.Key : null, Ui.PlaybackState.IsPlaying.Value);

    internal void RefreshHomeMixMotion()
    {
        if (HomeMix == null) return;
        if (Ui.Runtime.Window?.ClientSize.Width is > 0 and var width) HomeMix.Carousel.SetViewportWidth(width);
        HomeMix.Carousel.SetMotionActive(!Ui.Runtime.IsDisposed && Ui.Navigation.CurrentPage.Value == Page.Home && Ui.Runtime.Window is { IsActive: true, WindowState: not WindowState.Minimized } &&
            Ui.Identity.Workspace.IsVisible && Ui.PlayerControls.Expanded?.Host?.IsVisible != true && HomeMix.Root.IsVisible && HomeMix.Carousel.ActualWidth > 0 &&
            HomeMix.Carousel.Bounds.Bottom > Ui.ShellControls.StartupHeader.Bounds.Bottom && HomeMix.Carousel.Bounds.Y < HomeScroll.Bounds.Bottom);
    }
}
