using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

/// <summary>Shared shell colours, default width and viewport list styling.</summary>
internal static class ShellAppearance
{
    internal const double DefaultWindowWidth = 1280;
    internal static readonly Color Muted = TextAppearance.Secondary;
    internal static readonly Color MutedIcon = TextAppearance.MutedIcon;
    internal static readonly Color Surface = PopupAppearance.AppBackground;
    internal static readonly Color HeaderSurface = Surface;
    internal static readonly Color Raised = PopupAppearance.Raised;
    internal static readonly Color Edge = Color.FromRgb(61, 61, 61);
    internal static readonly Color NavInk = Color.FromRgb(200, 200, 204);
    internal static readonly Color NavHover = Color.FromRgb(230, 230, 234);
    internal static readonly Color NavText = Color.FromArgb(196, 255, 255, 255);
    internal static readonly Color NavTextHover = Color.FromArgb(228, 255, 255, 255);

    // The title selector still supplies accessibility text. These rows have
    // an explicit viewport width, so measuring every title cannot change it.
    internal static ItemsControl ViewportList() => new() { PookieUseViewportWidth = true };
}
