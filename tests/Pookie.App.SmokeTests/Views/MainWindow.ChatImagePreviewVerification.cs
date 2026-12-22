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
        transport.AddIncoming(body); await _chat.Page.Data.RefreshAsync(); _chat.Page.Scroll.RequestBottom();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Scroll.State.ToBottom && _chat.Page.Messages.Rows.Any(row => row.Bound && row.Message?.Body == body &&
            row.MediaResolved && !row.Content.IsResizing && row.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: ImageSource }));
        var row = _chat.Page.Messages.Rows.First(row => row.Bound && row.Message?.Body == body);
        var image = (ChatPhotoFrame)row.Attachments.Children[0].FindVisualChild<ChatPhotoFrame>()!;
        // Reveal the first photo of a multi-image message without moving the account's history.
        var scrollViewer = (ScrollViewer)_chat.Page.Messages.Control.FindVisualChild<ScrollViewer>()!;
        _chat.Page.Scroll.BeginUserScroll(); _chat.Page.Scroll.State.CancelRestoration();
        scrollViewer.SetScrollOffsets(0, Math.Max(0, scrollViewer.VerticalOffset + image.Bounds.Y - scrollViewer.Bounds.Y));
        await WaitForLoginFrameAsync();
        var audio = (_playbackState.Paused, _playback.VideoMusicGain, _playback.VideoMusicPaused, _playback.VideoMusicGeneration);
        RouteWaveformClick(image.Bounds.Center);
        await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.ShowingImage && _chat.Page.Viewer.Surface.Reveal > .999);
        if (_chat.Page.Viewer.Current != (row.Message!.Id, 0) || _chat.Page.Viewer.Image.Source is not ImageSource { PixelWidth: 960, PixelHeight: 960 } ||
            _chat.Page.Viewer.Session != null || _chat.Page.Viewer.Controls.IsVisible || _chat.Page.Viewer.Title.Text != "original.png" ||
            audio != (_playbackState.Paused, _playback.VideoMusicGain, _playback.VideoMusicPaused, _playback.VideoMusicGeneration) || !_chat.Page.Viewer.Next.IsVisible)
            throw new InvalidOperationException("Chat photo did not open its original pixels in the shared image viewer or changed audio.");
        CaptureUiPreview("chats-image-preview", _chat.Page.Viewer.Surface);
        await VerifyArtworkMenuActionsAsync(_chat.Page.Viewer.ArtworkMenu, _chat.Page.Viewer.PictureBounds().Center, (ImageSource)_chat.Page.Viewer.Image.Source!, null);
        await _chat.Page.Viewer.NavigateAsync(1);
        if (_chat.Page.Viewer.Current != (row.Message.Id, 1) || _chat.Page.Viewer.Image.Source is not ImageSource { PixelWidth: 240 } || _chat.Page.Viewer.Title.Text != "second.png")
            throw new InvalidOperationException("Chat gallery did not navigate to the next image attachment.");
        await _chat.Page.Viewer.NavigateAsync(-1);
        RouteShareKey(Key.Escape); await _chat.Page.Viewer.Closing;
        if (_chat.Page.Viewer.Open.Value || _chat.Page.Viewer.Image.Source != null || _chat.Page.Viewer.Surface.IsVisible ||
            Window.FocusManager.FocusedElement != image)
            throw new InvalidOperationException("Closing chat image preview retained pixels or lost the thumbnail focus.");
        image.Focus(); RouteSettingsKey(Key.Enter);
        await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.ShowingImage && _chat.Page.Viewer.Surface.Reveal > .999);
        RouteWaveformClick(_chat.Page.Viewer.CloseButton.Bounds.Center); await _chat.Page.Viewer.Closing;
        if (_chat.Page.Viewer.Open.Value || _chat.Page.Viewer.Image.Source != null)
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
