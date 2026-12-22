using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed record ArtworkMenuImage(ImageSource Source, string Title, Uri? Link);
/// <summary>Captures the artwork under the pointer until the chosen command has run.</summary>
internal sealed class ArtworkContextMenu(Func<Window> window, Action<ArtworkMenuImage, UIElement> preview,
    Action<ImageSource> copyImage, Action<string> copyLink, Action<ArtworkMenuImage> saveImage)
{
    internal AnimatedContextMenu Attach(FrameworkElement owner, Func<ArtworkMenuImage?> current,
        Func<Point, bool>? contains = null, bool showPreview = false)
    {
        var menu = PopupAppearance.CreateMenu();
        ArtworkMenuImage? selected = null;
        if (showPreview)
        {
            var view = PopupAppearance.MenuCommand("pookie.cover.view", UiText.Get("artwork.view"), "image");
            owner.Commands.Register(view, () =>
            {
                if (selected is { } artwork) preview(artwork, owner);
            }, () => selected != null);
            menu.Item(view, opensDialog: true);
        }
        var image = PopupAppearance.MenuCommand("pookie.cover.copy-image", UiText.Get("clipboard.copyImage"), "copy");
        var link = PopupAppearance.MenuCommand("pookie.cover.copy-link", UiText.Get("share.link.copy"), "link");
        var save = PopupAppearance.MenuCommand("pookie.cover.save-as", UiText.Get("files.saveAs"), "download-simple");
        owner.Commands.Register(image, () => { if (selected is { } artwork) copyImage(artwork.Source); }, () => selected != null);
        owner.Commands.Register(link, () => { if (selected?.Link is { } uri) copyLink(uri.AbsoluteUri); }, () => selected?.Link != null);
        owner.Commands.Register(save, () => { if (selected is { } artwork) saveImage(artwork); }, () => selected != null);
        menu.Item(image); menu.Item(link); menu.Item(save);
        owner.MouseDown += args =>
        {
            if (args.Button != MouseButton.Right) return;
            var point = args.GetPosition(window());
            if (contains != null && !contains(point)) return;
            args.Handled = true;
            selected = current();
            if (selected != null) menu.Toggle(owner, point);
        };
        return menu;
    }
}
