using Aprillz.MewUI;

namespace Pookie.App;

internal static class WindowShortcutPolicy
{
    // Keep cursor movement, clipboard shortcuts, AltGr and printable text in the editor.
    internal static bool AllowedInEditor(ShortcutAction action, Key key, bool primary, bool alt) =>
        primary && !alt && action is ShortcutAction.Search or ShortcutAction.Find or ShortcutAction.Settings &&
        key is not (Key.A or Key.C or Key.V or Key.X or Key.Y or Key.Z or Key.Left or Key.Right or Key.Up or
            Key.Down or Key.Home or Key.End or Key.Backspace or Key.Delete);

    internal static bool Repeatable(ShortcutAction action) =>
        action is ShortcutAction.SeekBack or ShortcutAction.SeekForward or ShortcutAction.VolumeUp or ShortcutAction.VolumeDown;
}
