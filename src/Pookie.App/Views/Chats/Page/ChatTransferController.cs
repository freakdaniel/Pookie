using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Controls media visibility and saves attachments still bound to the active chat.</summary>
internal sealed class ChatTransferController(ChatPageContext app, ChatPageShell shell, ChatDataController Data,
    ChatMessageList Messages, ChatInboxController Inbox, ChatEmojiController Emoji, ChatMediaController Attachments,
    Func<ChatColumns> columns, ObservableValue<string> ThreadStatus)
{
    internal bool VisibleInThread(ChatMessage message, long peer) =>
        app.Page.Value == Page.Chats && Data.Recipient?.Id == peer && Messages.Rows.Any(row => row.Bound &&
            row.Message?.Id == message.Id && row.Root.Bounds.Bottom > Messages.Viewport.Bounds.Y &&
            row.Root.Bounds.Y < Messages.Viewport.Bounds.Bottom);

    internal bool NeedsPreview(ChatMessage message, long peer)
    {
        if (app.Disposed() || !shell.Workspace().IsVisible || app.Page.Value != Page.Chats) return false;
        if (VisibleInThread(message, peer)) return true;
        return ((FrameworkElement)columns().Children[0]).IsVisible &&
            Inbox.View.Bindings.Any(pair => pair.Value.Recipient.Id == peer && pair.Value.LastMessage?.Id == message.Id &&
                pair.Key.Bounds.Bottom > columns().Bounds.Y && pair.Key.Bounds.Y < columns().Bounds.Bottom) &&
            Attachments.Cache.SummaryFor(message, peer)?.Photos == null;
    }

    internal bool Active() => app.Window().IsActive && app.Page.Value == Page.Chats;

    internal bool AnimationVisible(Image image)
    {
        var viewport = Emoji.GifViewport(image);
        if (viewport == null)
        {
            if (!((FrameworkElement)columns().Children[1]).IsVisible) return false;
            viewport = Messages.Control.FindVisualChild<ScrollViewer>() as ScrollViewer;
        }
        return viewport == null || image.Bounds.Bottom > viewport.Bounds.Y && image.Bounds.Y < viewport.Bounds.Bottom;
    }

    internal async Task SaveAsync(string messageId, int index)
    {
        var message = Messages.Items.FirstOrDefault(m => m.Id == messageId)?.Message;
        var peer = Data.Recipient?.Id;
        if (message != null && peer != null && Attachments.Cache.Find(message) == null)
        {
            await Attachments.EnsureAsync(message, peer.Value);
            if (Data.Recipient?.Id != peer || !Messages.Items.Any(m => m.Id == messageId)) return;
        }
        if (message == null || Attachments.Cache.Find(message) is not { } package || index < 0 || index >= package.Attachments.Length)
        { ThreadStatus.Value = UiText.Get("media.save.reopen"); return; }
        var attachment = package.Attachments[index]; var revision = Data.Revision;
        var destination = await FileDialog.SaveFileAsync(new SaveFileDialogOptions { Owner = app.Window(), Title = UiText.Get("chats.attachment.save"), FileName = attachment.Name }, app.Lifetime);
        if (destination == null || app.Disposed() || revision != Data.Revision || Attachments.Cache.Find(message) != package) return;
        await File.WriteAllBytesAsync(destination, attachment.Data, app.Lifetime);
    }
}
