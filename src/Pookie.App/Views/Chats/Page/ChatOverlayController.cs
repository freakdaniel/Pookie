using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Routes popup focus, keyboard dismissal and activation changes in the chat workspace.</summary>
internal sealed class ChatOverlayController(ChatPageContext app, ChatPageShell shell, ChatPagePlayback audio,
    ChatDataController Data, ChatMessageList Messages, ChatBubbleBindings BubbleBindings,
    ChatComposerController Composer, ChatEmojiController Emoji, ChatMusicController Music, ChatSearchController Search,
    ChatInfoController Info, ChatSelectionController Selection, ChatMediaViewer Viewer, Func<ChatColumns> columns)
{
    internal readonly ChatMessageMenu Menu =
        new(BubbleBindings.Data, BubbleBindings.Actions, () => columns().Bounds,
            () => app.Page.Value == Page.Chats, peer => Data.Pending.ContainsKey(peer),
            id => Messages.Items.Any(item => item.Id == id),
            () => { Emoji.Close(); Composer.CloseAttachMenu(); shell.Menus.CloseAll(); },
            () => Composer.Input.Focus(), app.Run, Emoji.OpenReactionAsync);

    internal void Observe()
    {
        if (Emoji.Popup == null || Menu.Layer == null) return;
        if (!app.Window().IsActive || app.Page.Value != Page.Chats || audio.Expanded())
        { if (Emoji.Popup.IsOpen) Emoji.Close(); Menu.Close(); return; }
        Emoji.ObserveFocus();
        Menu.DismissUnfocused();
        Emoji.QueueVisiblePreviews();
    }

    internal bool BlocksShortcuts => Music.Dialog.IsOpen || Viewer.Open.Value || Emoji.Popup.IsOpen ||
        Menu.Layer.IsOpen || Composer.AttachMenu.IsOpen || Emoji.GifsOpen.Value;

    internal bool HandleOverlayKey(Key key)
    {
        if (Viewer.HandleImageKey(key)) return true;
        if (key != Key.Escape) return false;
        if (Emoji.Popup.IsOpen) { Emoji.Close(); Composer.Input.Focus(); }
        else if (Menu.Layer.IsOpen) { Menu.Close(); Composer.Input.Focus(); }
        else if (app.Page.Value == Page.Chats && Search.ThreadSearchOpen) Search.CloseThread();
        else if (app.Page.Value == Page.Chats && columns().DetailsOpen) Info.Close();
        else if (Selection.Ids.Count > 0) Selection.Clear();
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

    internal void CloseMedia()
    {
        Composer.CloseAttachMenu();
        Music.ClosePicker();
        Viewer.Close(true);
    }

    internal void LeaveThread()
    {
        Selection.Clear();
        Composer.ClearReply();
        Info.Close();
        Search.LeaveThread();
    }

    internal void CloseDetails()
    {
        Info.Close();
        Search.CloseThread();
    }

    internal void ResetDetails()
    {
        columns().ResetDetails();
        Info.Reset();
        Search.Reset();
        Selection.Clear();
        Composer.ClearReply();
    }

    internal void ClosePopups()
    {
        Emoji.Close();
        Menu.Close(true);
    }
}
