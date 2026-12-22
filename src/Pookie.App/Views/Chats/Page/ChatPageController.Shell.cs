using Aprillz.MewUI;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    internal ShareMessageSender CreateShareSender() => new(app.Api, Data.Inbox, new(
        EnsureAccountAsync: Data.EnsureAccountAsync, AccountToken: () => Data.AccountLifetime?.Token,
        Store: () => Data.LocalStore, SaveDrafts: () => app.Settings().ChatSaveDrafts,
        Peer: () => Data.Recipient?.Id, Messages: () => Data.Messages,
        RefreshComposer: Composer.Refresh, CacheMusic: Music.Remember, SaveState: Data.SaveState,
        Confirmed: OnShareMessageConfirmed));

    private void OnShareMessageConfirmed(long recipient)
    {
        Data.SaveState();
        RenderChatInbox();
        if (Data.Recipient?.Id != recipient) return;
        Data.ThreadRefreshRequested = true;
        if (app.Page.Value == Page.Chats) app.Run(() => Data.RefreshThreadAsync());
    }

    internal bool BlocksShortcuts => Music.Dialog.IsOpen || Viewer.Open.Value || Emoji.Popup.IsOpen ||
        MessageMenu.Layer.IsOpen || Composer.AttachMenu.IsOpen || Emoji.GifsOpen.Value;

    internal bool HandleOverlayKey(Key key)
    {
        if (Viewer.HandleImageKey(key)) return true;
        if (key != Key.Escape) return false;
        if (Emoji.Popup.IsOpen) { Emoji.Close(); Composer.Input.Focus(); }
        else if (MessageMenu.Layer.IsOpen) { MessageMenu.Close(); Composer.Input.Focus(); }
        else if (app.Page.Value == Page.Chats && Search.ThreadSearchOpen) Search.CloseThread();
        else if (app.Page.Value == Page.Chats && Columns.DetailsOpen) Info.Close();
        else if (Selected.Count > 0) ClearChatSelection();
        else return false;
        return true;
    }

    // Global menus have priority over the attachment picker and the video viewer.
    internal bool HandleMediaKey(Key key)
    {
        if (key == Key.Escape && Composer.AttachMenu.IsOpen) { Composer.CloseAttachMenu(); return true; }
        if (Viewer.HandleKey(key)) return true;
        if (key != Key.Escape || !Emoji.GifsOpen.Value) return false;
        Emoji.Close();
        return true;
    }

    internal void Deactivate()
    {
        Composer.CloseAttachMenu(true);
        if (!app.Settings().ChatBackgroundRefresh) Data.Polling.Cancel();
    }

    internal void ClosePopups()
    {
        Emoji.Close();
        MessageMenu.Close(true);
    }
}
