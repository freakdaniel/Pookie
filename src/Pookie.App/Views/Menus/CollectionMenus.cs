using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Builds menus for playlist cards, the collection header and editable track occurrences.</summary>
internal static class CollectionMenus
{
    internal static AnimatedContextMenu Card(CollectionCardView card, Func<string?, Uri?> trackLink,
        Action<LibraryItem> open, Action<LibraryItem> play, Action<LibraryItem> enqueue, Func<bool> canQueue,
        Action<LibraryItem> share, Action<string> copy, Action<string?> openWeb)
    {
        var menu = PopupAppearance.CreateMenu();
        menu.HideUnavailableItems = true;
        Uri? Link() => trackLink(card.Item?.Playlist?.PermalinkUrl);
        void Item(string id, string label, string icon, Action<LibraryItem> action, Func<bool>? enabled = null)
        {
            var command = PopupAppearance.MenuCommand("pookie.collection.card." + id, label, icon);
            card.Root.Commands.Register(command,
                () => { if (card.Item is { Playlist: not null } item) action(item); },
                () => card.Item?.Playlist != null && (enabled?.Invoke() ?? true));
            menu.Item(command);
        }
        Item("open", UiText.Get("collection.openPage"), "books", open);
        Item("play", UiText.Get("collection.actions.play"), "play", play);
        Item("queue", UiText.Get("queue.actions.addCollection"), "queue", enqueue, canQueue);
        Item("share", UiText.Get("common.share"), "arrow-square-out", share);
        Item("copy", UiText.Get("share.link.copy"), "copy", _ => { if (Link() is { } link) copy(link.AbsoluteUri); }, () => Link() != null);
        Item("soundcloud", UiText.Get("links.openInSoundCloud"), "globe", item => openWeb(item.Playlist?.PermalinkUrl), () => Link() != null);
        return menu;
    }

    internal static void AttachHeader(Button more, Action enqueue, Func<bool> canQueue, Action edit,
        Action changeArtwork, Func<bool> canEdit, Func<(string Title, Action Delete)?> deletion,
        Action openWeb, Func<bool> canOpen)
    {
        var menu = PopupAppearance.CreateMenu(MenuPlacement.Below);
        menu.HideUnavailableItems = true;
        void MenuItem(string id, string label, string icon, Action execute, Func<bool> enabled)
        {
            var command = PopupAppearance.MenuCommand("pookie.collection." + id, label, icon);
            more.Commands.Register(command, execute, enabled); menu.Item(command);
        }
        MenuItem("queue", UiText.Get("queue.actions.add"), "queue", enqueue, canQueue);
        MenuItem("edit", UiText.Get("playlist.edit.action"), "text-align-left", edit, canEdit);
        MenuItem("artwork", UiText.Get("playlist.actions.changeArtwork"), "image", changeArtwork, canEdit);
        var delete = PopupAppearance.MenuCommand("pookie.collection.delete", UiText.Get("playlist.delete.action"), "trash");
        menu.ConfirmationCommand = delete;
        more.Commands.Register(delete, () =>
        {
            if (!canEdit() || deletion() is not { } selected) return;
            menu.ShowConfirmation(UiText.Get("common.confirmation"), UiText.Format("playlist.delete.confirmation", selected.Title), UiText.Get("common.delete"),
                selected.Delete);
        }, canEdit);
        menu.Item(delete);
        MenuItem("open", UiText.Get("links.openInSoundCloud"), "arrow-square-out", openWeb, canOpen);
        PopupAppearance.Attach(more, menu); more.OnClick(() => menu.Toggle(more));
    }

    internal static void AttachEdits(FrameworkElement root, Func<SoundCloudTrack?> track, Func<int> position,
        Func<bool> canEdit, Func<int> count, Action<SoundCloudTrack, int, int> edit)
    {
        if (root.ContextMenu is not { } menu) return;
        PopupAppearance.MenuFor(root).HideUnavailableItems = true;
        void Item(string id, string label, string icon, int direction, Func<bool> allowed)
        {
            var command = PopupAppearance.MenuCommand("pookie.playlist." + id, label, icon);
            root.Commands.Register(command,
                () => { if (track() is { } selected) edit(selected, position(), direction); },
                () => track() != null && canEdit() && allowed());
            menu.Item(command);
        }

        Item("remove", UiText.Get("playlist.edit.removeTrack"), "x", 0, () => true);
        Item("up", UiText.Get("playlist.actions.moveUp"), "caret-up", -1, () => position() > 0);
        Item("down", UiText.Get("playlist.actions.moveDown"), "caret-down", 1,
            () => position() >= 0 && position() < count() - 1);
    }
}
