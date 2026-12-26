using Aprillz.MewUI.Controls;
using Pookie.Localization;

namespace Pookie.App;

/// <summary>Comment actions and ordering choices for the track detail page.</summary>
internal static class CommentMenus
{
    internal static void Attach(Button more, Action copyText, Action openWeb, bool own, Action confirmDelete, Func<bool> canDelete)
    {
        var menu = PopupAppearance.CreateMenu(MenuPlacement.Below);
        var copy = PopupAppearance.MenuCommand("pookie.comment.copy", UiText.Get("clipboard.copyText"), "copy");
        more.Commands.Register(copy, copyText);
        menu.Item(copy);
        var open = PopupAppearance.MenuCommand("pookie.comment.open", UiText.Get("links.openInSoundCloud"), "arrow-square-out");
        more.Commands.Register(open, openWeb); menu.Item(open);
        if (own)
        {
            var delete = PopupAppearance.MenuCommand("pookie.comment.delete", UiText.Get("common.delete"), "trash");
            more.Commands.Register(delete, confirmDelete, canDelete);
            menu.Item(delete);
        }
        more.OnClick(() => menu.Toggle(more)); PopupAppearance.Attach(more, menu);
    }

    internal static void AttachSort(Button button, Action<string> changeSort, Func<bool> enabled)
    {
        var menu = PopupAppearance.CreateMenu(MenuPlacement.Below);
        foreach (var (sort, icon) in new[] { ("NEWEST", "clock-counter-clockwise"), ("OLDEST", "clock"), ("TIMESTAMP", "waveform") })
        {
            var command = PopupAppearance.MenuCommand("pookie.comments.sort." + sort, CommentSortLabel(sort), icon);
            button.Commands.Register(command, () => changeSort(sort), enabled);
            menu.Item(command);
        }
        PopupAppearance.Attach(button, menu); button.OnClick(() => menu.Toggle(button));
    }

    internal static string CommentSortLabel(string sort) => sort switch
    { "OLDEST" => UiText.Get("comments.sort.oldest"), "TIMESTAMP" => UiText.Get("comments.sort.trackTime"), _ => UiText.Get("comments.sort.newest") };
}
