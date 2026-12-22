using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class ArtworkPresentation
{
    internal Button ArtworkPreviewButton(Image cover, Func<string?> title, Func<string?> url, out AnimatedContextMenu menu, bool flipCanvas = false)
    {
        var button = new Button().Background(Color.Transparent).BorderThickness(0).Padding(0)
            .CornerRadius(10).Hint(UiText.Get("artwork.view"));
        var front = new Border().CornerRadius(10).ClipToBounds().Child(Covers.ArtworkLayer(cover));
        button.Content = flipCanvas
            ? new Grid().Columns("*").Rows("*").Children(front, Ui.Canvas.TrackCoverFlip = new TrackCoverFlip(button, front, cover))
            : front;
        button.Cursor = CursorType.Hand;
        ArtworkMenuImage? Current() => cover.Source is ImageSource source
            ? new(source, title() ?? UiText.Get("artwork.label"), ArtworkLoader.TryArtworkUri(url(), out var uri) ? uri : null) : null;
        menu = ArtworkMenu.Attach(button, Current, showPreview: flipCanvas);
        button.OnClick(() =>
        {
            if (flipCanvas && Ui.Canvas.TrackCoverFlip.TryFlip()) return;
            // Placeholders and unfinished downloads are not full-size artwork.
            if (Current() is { } artwork) Ui.GetViewer().OpenArtwork(artwork.Source, artwork.Title, button, artwork.Link);
        });
        return button;
    }
}
