using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Platform;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatImagePreviewAsync(ChatFixtureTransport transport, ChatFixtureMediaHandler media)
    {
        var body = media.Add(new(90, 42, "Фото для просмотра", [
            new("original.png", "image/png", PhotoFixture(960)),
            new("second.png", "image/png", PhotoFixture(240))]));
        transport.AddIncoming(body); await chats.Data.RefreshAsync(); chats.RequestChatBottom();
        await WaitForLikedLayoutAsync(() => !chats.chatScroll.ToBottom && chats.ChatRows.Any(row => row.Bound && row.Message?.Body == body &&
            row.MediaResolved && !row.Content.IsResizing && row.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: ImageSource }));
        var row = chats.ChatRows.First(row => row.Bound && row.Message?.Body == body);
        var image = (ChatPhotoFrame)row.Attachments.Children[0].FindVisualChild<ChatPhotoFrame>()!;
        // Reveal the first photo of a multi-image message without moving the account's history.
        var scrollViewer = (ScrollViewer)chats.chatMessagesView.FindVisualChild<ScrollViewer>()!;
        chats.BeginChatUserScroll(); chats.chatScroll.CancelRestoration();
        scrollViewer.SetScrollOffsets(0, Math.Max(0, scrollViewer.VerticalOffset + image.Bounds.Y - scrollViewer.Bounds.Y));
        await WaitForLoginFrameAsync();
        var audio = (paused, videoMusicGain, videoMusicPaused, videoMusicGeneration);
        RouteWaveformClick(image.Bounds.Center);
        await WaitForLikedLayoutAsync(() => chats.Viewer.ShowingImage && chats.Viewer.Surface.Reveal > .999);
        if (chats.Viewer.Current != (row.Message!.Id, 0) || chats.Viewer.Image.Source is not ImageSource { PixelWidth: 960, PixelHeight: 960 } ||
            chats.Viewer.Session != null || chats.Viewer.Controls.IsVisible || chats.Viewer.Title.Text != "original.png" ||
            audio != (paused, videoMusicGain, videoMusicPaused, videoMusicGeneration) || !chats.Viewer.Next.IsVisible)
            throw new InvalidOperationException("Chat photo did not open its original pixels in the shared image viewer or changed audio.");
        CaptureUiPreview("chats-image-preview", chats.Viewer.Surface);
        await VerifyArtworkMenuActionsAsync(chats.Viewer.ArtworkMenu, chats.Viewer.PictureBounds().Center, (ImageSource)chats.Viewer.Image.Source!, null);
        await chats.Viewer.NavigateAsync(1);
        if (chats.Viewer.Current != (row.Message.Id, 1) || chats.Viewer.Image.Source is not ImageSource { PixelWidth: 240 } || chats.Viewer.Title.Text != "second.png")
            throw new InvalidOperationException("Chat gallery did not navigate to the next image attachment.");
        await chats.Viewer.NavigateAsync(-1);
        RouteShareKey(Key.Escape); await chats.Viewer.Closing;
        if (chats.Viewer.Open.Value || chats.Viewer.Image.Source != null || chats.Viewer.Surface.IsVisible ||
            Window.FocusManager.FocusedElement != image)
            throw new InvalidOperationException("Closing chat image preview retained pixels or lost the thumbnail focus.");
        image.Focus(); RouteSettingsKey(Key.Enter);
        await WaitForLikedLayoutAsync(() => chats.Viewer.ShowingImage && chats.Viewer.Surface.Reveal > .999);
        RouteWaveformClick(chats.Viewer.CloseButton.Bounds.Center); await chats.Viewer.Closing;
        if (chats.Viewer.Open.Value || chats.Viewer.Image.Source != null)
            throw new InvalidOperationException("Keyboard-opened chat image did not close with the close button.");
        Console.WriteLine("CHAT_IMAGE_PREVIEW_OK: original resolution, routed/keyboard opening, gallery navigation, shared save menu, unchanged audio and focus/resource cleanup");
        static byte[] PhotoFixture(int size)
        {
            var source = ImageSource.FromBytes(ArtworkFixtureBitmap(size));
            var pixels = new byte[size * size * 4]; source.CopyPixels(pixels, size * 4);
            return ImageClipboard.EncodePng(pixels, size, size);
        }
    }
}
