using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ProfilePresentation
{
    internal void AttachUserLink(UIElement target, Func<SoundCloudUser?> user)
    {
        target.Cursor = CursorType.Hand;
        if (target is TextBlock text)
            TextLinkEffects.AttachHover(text, colour => colour.Lerp(Color.White, .4), () => user() is { Id: > 0 });
        target.MouseDown += args =>
        {
            if (args.Button != MouseButton.Left || user() is not { Id: > 0 } profile) return;
            args.Handled = true; Ui.Runtime.Run(() => OpenUserProfileAsync(profile));
        };
    }
}
