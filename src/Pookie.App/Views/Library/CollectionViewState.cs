using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed class CollectionViewState
{
    internal FrameworkElement CollectionSocialActions { get; set; } = null!;
    internal bool LibraryHoverSuspended;
    internal bool PlaybackViewportMoving { get; set; }
}
