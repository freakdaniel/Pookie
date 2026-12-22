using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.App.Platform;

namespace Pookie.App;

internal sealed class ShellControls
{
    internal GtkClipboardService? NativeClipboard;
    internal LinuxWindowClipboard? WindowClipboard;
    internal ContentEdgeFade ContentBottomFade { get; set; } = null!;
    internal Border ContentFrame { get; set; } = null!;
    internal Border ContentSurface { get; set; } = null!;
    internal Border PlayerChrome = null!;
    internal Border PlayerContentFrame = null!;
    internal ShellPageScroll ShellPageScroll { get; set; } = null!;
    internal ScrollViewer ShellScroll { get; set; } = null!;
    internal Border StartupBackdrop { get; set; } = null!;
    internal FrameworkElement StartupContent { get; set; } = null!;
    internal ShellHeader StartupHeader { get; set; } = null!;
    internal HeaderSearchField TopSearchBar { get; set; } = null!;
    internal ShellMenus Menus { get; set; } = null!;
    internal readonly ObservableValue<bool> ProfileOpen = new(false);
    internal Button QueueButton = null!;
    internal readonly ObservableValue<bool> Searching = new(false);
    internal MaterialTooltipLayer TooltipLayer { get; set; } = null!;
}
