using Aprillz.MewUI;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    private ChatMessageMenu CreateMessageMenu() =>
        new(BubbleBindings.Data, BubbleBindings.Actions, () => Columns.Bounds,
            () => app.Page.Value == Page.Chats, peer => Data.Pending.ContainsKey(peer),
            id => chatMessageItems.Any(item => item.Id == id),
            () => { Emoji.Close(); Composer.CloseAttachMenu(); shell.Menus.CloseAll(); },
            () => Composer.Input.Focus(), app.Run, Emoji.OpenReactionAsync);

    internal void ObserveChatPopups()
    {
        if (Emoji.Popup == null || MessageMenu.Layer == null) return;
        if (!app.Window().IsActive || app.Page.Value != Page.Chats || audio.Expanded())
        { if (Emoji.Popup.IsOpen) Emoji.Close(); MessageMenu.Close(); return; }
        Emoji.ObserveFocus();
        MessageMenu.DismissUnfocused();
        Emoji.QueueVisiblePreviews();
    }
}
