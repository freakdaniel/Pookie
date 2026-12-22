using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed record UserPlaylistActionView(StackPanel Root, Button Like, Button Repost,
    Image Heart, Image Repeat, Button Queue, FrameworkElement Social)
{
    internal required LibraryItem Item { get; set; }
}
