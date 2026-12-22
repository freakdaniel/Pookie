using Aprillz.MewUI;

namespace Pookie.App;

internal static class ChatComposerPolicy
{
    internal static string AppendLink(string draft, string url)
    {
        var caption = draft.TrimEnd();
        return caption.Length == 0 ? url : caption + "\n" + url;
    }

    internal static bool ShouldSend(Key key, ModifierKeys modifiers, bool sendOnEnter) =>
        key == Key.Enter && !modifiers.HasFlag(ModifierKeys.Shift) &&
        (sendOnEnter || modifiers.HasFlag(ModifierKeys.Control));
}
