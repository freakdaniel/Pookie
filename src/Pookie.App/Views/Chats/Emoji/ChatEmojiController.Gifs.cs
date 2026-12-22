using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ChatEmojiController
{
    private const int TileHeight = 104;

    // Preload one row above and below the visible GIFs.
    internal static bool ShouldLoadPreview(double height, Rect tile, Rect viewport) =>
        height > 0 && tile.Bottom >= viewport.Y - TileHeight && tile.Y <= viewport.Bottom + TileHeight;

    private void ClearGifResults()
    {
        GifsOpen.Value = false; GifLoading?.Cancel(); GifLoading?.Dispose(); GifLoading = null;
        GifPreviewQueue.Clear();
        if (GifResults != null) { MediaView.StopAnimations(GifResults); StopGifSkeletons(); GifResults.Clear(); }
    }

    internal readonly List<(Button Button, Image Image, KlipyGif Gif, long Generation)> GifPreviewQueue = [];
    internal async Task SearchGifsAsync()
    {
        if (!app.Settings().KlipyEnabled || !Popup.IsOpen || !GifsOpen.Value || !ui.Klipy().Available || Data.Recipient == null) return;
        ClearGifResults(); GifsOpen.Value = true;
        GifLoading = CancellationTokenSource.CreateLinkedTokenSource(app.Lifetime);
        var token = GifLoading.Token; var generation = ++GifGeneration; var recipient = Data.Recipient.Id; var account = app.User()?.Id;
        GifStatus.IsVisible = GifRetry.IsVisible = false;
        // Reserve the real grid while metadata is in flight; no status row pushes
        // the results down or flashes between the search field and the artwork.
        for (var index = 0; index < 9; index++)
        {
            var skeleton = new ChatMediaSkeleton(() => GifsOpen.Value && app.Window().IsActive).Height(TileHeight);
            skeleton.SetActive(true); GifResults.Add(skeleton);
        }
        try
        {
            var gifs = await ui.Klipy().SearchAsync(Search.Text, token);
            if (!app.Settings().KlipyEnabled || !Popup.IsOpen || app.Disposed() || token.IsCancellationRequested || generation != GifGeneration || Data.Recipient?.Id != recipient || app.User()?.Id != account) return;
            StopGifSkeletons(); GifResults.Clear();
            GifStatus.Text = gifs.Length == 0 ? UiText.Get("chats.gifs.empty") : ""; GifStatus.IsVisible = gifs.Length == 0;
            foreach (var gif in gifs)
            {
                var image = new Image { Opacity = 0 }.Height(TileHeight).StretchMode(Stretch.UniformToFill);
                image.Transitions = [Transition.Create(UIElement.OpacityProperty, 180)];
                var skeleton = new ChatMediaSkeleton(() => GifsOpen.Value && app.Window().IsActive); skeleton.SetActive(true);
                var button = TrackButtons.Action(new Border().CornerRadius(6).ClipToBounds().Child(new Grid().Columns("*").Rows("104").Children(skeleton, image)), () =>
                {
                    if (!app.Settings().KlipyEnabled || Data.Recipient?.Id != recipient || app.User()?.Id != account) return;
                    Composer.AttachGif(gif);
                }, TrackButtons.Text, TileHeight).Padding(0).CornerRadius(6);
                GifResults.Add(button); GifPreviewQueue.Add((button, image, gif, generation));
            }
            GifResults.InvalidateMeasure();
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!app.Disposed() && generation == GifGeneration && !token.IsCancellationRequested)
            {
                StopGifSkeletons(); GifResults.Clear();
                GifStatus.IsVisible = GifRetry.IsVisible = true; GifStatus.Text = UiText.Get("chats.gifs.loadFailed");
            }
        }
    }

    internal void StopGifSkeletons() => VisualTree.Visit(GifResults,
        element => { if (element is ChatMediaSkeleton skeleton) skeleton.SetActive(false); });
    internal void QueueVisiblePreviews()
    {
        if (!GifsOpen.Value || GifLoading == null || !Popup.IsOpen) return;
        foreach (var entry in GifPreviewQueue.ToArray())
        {
            if (!ShouldLoadPreview(entry.Button.ActualHeight, entry.Button.Bounds, GifScroll.Bounds)) continue;
            GifPreviewQueue.Remove(entry); var token = GifLoading.Token;
            app.Run(() => LoadGifPreviewAsync(entry.Image, entry.Gif.PreviewUrl, entry.Generation, token));
        }
    }

    private async Task LoadGifPreviewAsync(Image image, string url, long generation, CancellationToken token)
    {
        try
        {
            var (source, bytes) = await Attachments.GifPreviewAsync(url, token);
            if (app.Settings().KlipyEnabled && !app.Disposed() && !token.IsCancellationRequested && generation == GifGeneration && GifsOpen.Value)
            {
                image.Source = source; image.Opacity = 1;
                if (image.Parent is Grid grid) foreach (var skeleton in grid.Children.OfType<ChatMediaSkeleton>()) { skeleton.SetActive(false); skeleton.IsVisible = false; }
                MediaView.StartAnimation(image, bytes);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (token.IsCancellationRequested || generation != GifGeneration) return;
            if (image.Parent is Grid grid) foreach (var skeleton in grid.Children.OfType<ChatMediaSkeleton>()) skeleton.SetActive(false);
        }
    }

    internal ScrollViewer? GifViewport(Image image) =>
        GifsOpen.Value && GifResults.IsAncestorOf(image) ? GifScroll : null;
}
