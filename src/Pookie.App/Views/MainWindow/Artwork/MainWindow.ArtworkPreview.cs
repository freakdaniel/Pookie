using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private Button ArtworkPreviewButton(Image cover, Func<string?> title, Func<string?> url, out AnimatedContextMenu menu, bool flipCanvas = false)
    {
        var button = new Button().Background(Color.Transparent).BorderThickness(0).Padding(0)
            .CornerRadius(10).Hint(UiText.Get("artwork.view"));
        var front = new Border().CornerRadius(10).ClipToBounds().Child(covers.ArtworkLayer(cover));
        button.Content = flipCanvas
            ? new Grid().Columns("*").Rows("*").Children(front, trackCoverFlip = new TrackCoverFlip(button, front, cover))
            : front;
        button.Cursor = CursorType.Hand;
        ArtworkMenuImage? Current() => cover.Source is ImageSource source
            ? new(source, title() ?? UiText.Get("artwork.label"), ArtworkLoader.TryArtworkUri(url(), out var uri) ? uri : null) : null;
        menu = artworkMenu.Attach(button, Current, showPreview: flipCanvas);
        button.OnClick(() =>
        {
            if (flipCanvas && trackCoverFlip.TryFlip()) return;
            // Placeholders and unfinished downloads are not full-size artwork.
            if (Current() is { } artwork) chats.Viewer.OpenArtwork(artwork.Source, artwork.Title, button, artwork.Link);
        });
        return button;
    }
}
