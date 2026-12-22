using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal static class ArtworkTransition
{
    private static readonly ContentTransition Fade = ContentTransition.CreateFade(240);

    internal static void Show(TransitionContentControl fade, Border cover, Image outgoing, IImageSource previous, Color background)
    {
        outgoing.Source = previous;
        cover.Background = previous is ImageSource { HasAlpha: false } ? Color.Transparent : background;
        fade.Transition = ContentTransition.CreateNone();
        fade.Content = cover;
        fade.Transition = Fade;
        fade.Content = null;
    }
}
