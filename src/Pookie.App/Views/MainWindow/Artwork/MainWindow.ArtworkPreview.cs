using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private ArtworkMenuImage? previewArtwork;

    private Button ArtworkPreviewButton(Image cover, Func<string?> title, Func<string?> url, out AnimatedContextMenu menu, bool flipCanvas = false)
    {
        var button = new Button().Background(Color.Transparent).BorderThickness(0).Padding(0)
            .CornerRadius(10).Hint(UiText.Get("artwork.view"));
        var front = new Border().CornerRadius(10).ClipToBounds().Child(ArtworkLayer(cover));
        button.Content = flipCanvas
            ? new Grid().Columns("*").Rows("*").Children(front, trackCoverFlip = new TrackCoverFlip(button, front, cover))
            : front;
        button.Cursor = CursorType.Hand;
        ArtworkMenuImage? Current() => cover.Source is ImageSource source
            ? new(source, title() ?? UiText.Get("artwork.label"), TryArtworkUri(url(), out var uri) ? uri : null) : null;
        menu = AttachArtworkMenu(button, Current, showPreview: flipCanvas);
        button.OnClick(() =>
        {
            if (flipCanvas && trackCoverFlip.TryFlip()) return;
            // Placeholders and unfinished downloads are not full-size artwork.
            if (Current() is { } artwork) OpenArtworkPreview(artwork.Source, artwork.Title, button, artwork.Link);
        });
        return button;
    }

    private void OpenArtworkPreview(ImageSource source, string title, UIElement returnFocus, Uri? link = null)
    {
        var keyboard = returnFocus is Control control && KeyboardFocusFeedback.IsVisible(control);
        var replacingVideo = chatVideoOpen.Value && !chatVideoShowingImage;
        CloseChatVideo(true, replacing: true);
        if (replacingVideo) RestoreMusicAfterChatVideo();
        chatVideoShowingImage = true; chatVideoReturnFocus = returnFocus;
        previewArtwork = new(source, title, link);
        chatVideoReturnFocusKeyboard = keyboard;
        chatVideoLayout.ImageMode = true; chatVideoControls.IsVisible = false;
        chatVideoPrevious.IsVisible = chatVideoNext.IsVisible = false;
        SetChatVideoExpanded(false, immediate: true);
        chatVideoImage.Source = source;
        chatVideoTitle.Text = title; chatVideoStatus.Text = "";
        chatVideoOpen.Value = true;
        _ = chatVideoSurface.SetOpen(true);
        chatVideoSurface.InvalidateMeasure(); Window.PerformLayout();
        Window.InvalidateVisual(); chatVideoClose.Focus();
    }
}
