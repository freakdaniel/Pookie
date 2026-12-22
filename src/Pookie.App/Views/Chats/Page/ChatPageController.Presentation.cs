using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    private bool chatPresentationDirty = true;
    private (Rect Bounds, double Offset, double Maximum, int Loads) chatPresentationGeometry;
    internal sealed class ChatMessageItem(ChatMessage message)
    {
        internal readonly string Key = message.Id;
        internal ChatMessage Message = message;
        internal string Id => Message.Id;
        internal string Body => Message.Body;
        internal DateTimeOffset SentAt => Message.SentAt;
    }

    private readonly HashSet<string> chatMessageEntrances = [];

    private bool ChatStartsDay(ChatMessage message)
    {
        var index = chatMessageItems.ToList().FindIndex(item => item.Id == message.Id);
        return index <= 0 || chatMessageItems[index - 1].SentAt.ToLocalTime().Date != message.SentAt.ToLocalTime().Date;
    }

    internal void RefreshChatTimeline()
    {
        chatPresentationDirty = true;
        var rows = Data.Thread.Visible(Data.AccountId, Data.Recipient?.Id ?? 0);
        if (Data.Recipient != null && Data.Outgoing.TryGetValue(Data.Recipient.Id, out var outgoing) && !ChatProtocol.Project(outgoing.Message, Data.AccountId, Data.Recipient.Id).IsReaction) rows.Add(outgoing.Message);
        var current = chatMessageItems.ToDictionary(item => item.Id);
        var desired = rows.Select(message =>
        {
            if (!current.TryGetValue(message.Id, out var item)) return new ChatMessageItem(message);
            item.Message = message; return item;
        }).ToArray();
        ChatPageItems.Apply(chatMessageItems, desired, item => item.Key);
        foreach (var row in ChatRows)
        {
            if (row.Bound && row.Message != null && desired.FirstOrDefault(item => item.Key == row.ItemKey) is { } item) { row.Bind(item.Message); row.ItemKey = item.Key; }
            else { row.RefreshDelivery(); row.RefreshDate(); }
            if (row.Bound && row.Message is { } message && Data.Recipient != null && Data.FindOutgoing(message) == null && ChatMediaReference.Parse(message.Body) != null && Attachments.Cache.Find(message) == null &&
                !Attachments.IsRequested(ChatMediaCache.Key(message, Data.Recipient.Id)))
                Attachments.QueuePreview(message, Data.Recipient.Id);
        }
        inboxView.Refresh();
        RefreshChatLoading();
    }

    private void RestoreChatOutbox()
    {
        foreach (var pending in Data.Pending.Values)
            Data.Outgoing[pending.RecipientId] = new(new ChatMessage($"pending:{pending.RecipientId}:{pending.CreatedAt.UtcTicks}", Data.AccountId, pending.Body, pending.CreatedAt) { ClientContent = pending.ClientContent },
                Data.Drafts.GetValueOrDefault(pending.RecipientId, pending.Body), [], null)
            { State = ChatDelivery.Failed, Error = UiText.Get("chats.send.unconfirmedHint"), BeforeSendIds = pending.BeforeIds?.ToHashSet() ?? [] };
    }

    private InboxPreview DescribeInboxRow(ChatConversation conversation)
    {
        var peer = conversation.Recipient.Id;
        var local = Data.Outgoing.GetValueOrDefault(peer);
        var last = local?.Message ?? conversation.LastMessage;
        return new(Data.Workspace.Pins.Contains(peer), Data.Recipient?.Id == peer,
            Data.Unread.Badge(peer), last?.SentAt, last?.SenderId == app.User()?.Id, local?.State, InboxMessage(peer, last, local));
    }

    private InboxContent InboxMessage(long peer, ChatMessage? last, ChatOutgoingItem? local)
    {
        if (local == null && Data.Drafts.GetValueOrDefault(peer) is { Length: > 0 } draft)
            return new(UiText.Compose($"{UiText.Get("chats.draft.prefix")}{ChatPresentation.MessagePreview(draft)}"), Accent: true);
        if (last == null) return new(UiText.Get("chats.actions.startConversation"));
        if (ChatProtocol.Project(last, Data.AccountId, peer) is { EventId: not null } projection)
            return new(ChatPresentation.MessagePreview(projection.Text));
        if (ChatMediaReference.Parse(last.Body) != null || local?.HasMedia == true)
        {
            var summary = Attachments.Cache.SummaryFor(last, peer);
            var caption = ChatPresentation.Preview(local?.Draft ?? summary?.Caption ?? "");
            if (ChatMediaReference.Parse(caption) != null) caption = "";
            var files = summary?.Files ?? local?.Files.Select(path =>
                new MediaFile(Path.GetFileName(path), ChatAttachmentDraft.MediaType(path), 0, local.Documents.Contains(path))).ToArray();
            var document = files?.Any(f => f.AsFile || !f.Type.StartsWith("image/", StringComparison.Ordinal) &&
                !f.Type.StartsWith("video/", StringComparison.Ordinal)) == true;
            var music = document && files!.All(f => !f.AsFile && f.Type.StartsWith("audio/", StringComparison.Ordinal));
            var label = summary?.Label ?? (local?.Gif != null ? "GIF" :
                local?.Files.FirstOrDefault() is { } path && ChatAttachmentDraft.MediaType(path).StartsWith("image/", StringComparison.Ordinal)
                    ? UiText.Get("chats.media.photo") : UiText.Get("chats.attachment.label"));
            if (summary == null && local == null) Attachments.QueuePreview(last, peer);
            return new(caption.Length > 0 ? caption : label, caption.Length == 0,
                document ? null : summary?.Thumbnail ?? local?.Thumbnail, document ? music ? "music-notes" : "file" : null);
        }
        return Music.Preview(last.Body);
    }

    private void RefreshChatLoading()
    {
        chatInboxLoading.SetLoading(Data.InboxBusy && !Data.ListLoaded && Data.Conversations.Count == 0 && !Search.Filtering);
        chatThreadLoading.SetLoading(Data.ThreadBusy && !Data.ThreadLoaded && Data.Messages.Count == 0 && Data.Outgoing.GetValueOrDefault(Data.Recipient?.Id ?? 0) == null);
    }

    private void RefreshChatDateOverlay()
    {
        if (Data.Recipient == null || chatMessageItems.Count == 0 || chatMessagesView.FindVisualChild<ScrollViewer>() is not ScrollViewer viewer)
        { chatDateLayer.ResetOverlay(); return; }
        var top = viewer.Bounds.Y;
        var rows = ChatRows.Where(r => r.Bound && r.Message != null && r.Root.ActualHeight > 0).OrderBy(r => r.Root.Bounds.Y).ToArray();
        foreach (var row in rows) row.DateBadge.Opacity = 1;
        var visible = rows.FirstOrDefault(r => r.Root.Bounds.Bottom > top + 30 && r.Root.Bounds.Y < viewer.Bounds.Bottom);
        if (visible?.Message == null) { chatDateLayer.ResetOverlay(); return; }
        var day = visible.Message.SentAt.ToLocalTime().Date;
        var original = rows.FirstOrDefault(r => r.Message!.SentAt.ToLocalTime().Date == day && r.DateBadge.IsVisible);
        var pinned = viewer.VerticalOffset > 24 && (original == null || original.DateBadge.Bounds.Y < top + 8);
        var y = original != null && !pinned ? original.DateBadge.Bounds.Y - chatDateLayer.Bounds.Y : top - chatDateLayer.Bounds.Y + 8;
        var next = rows.FirstOrDefault(r => r.DateBadge.IsVisible && r.Message!.SentAt.ToLocalTime().Date > day && r.DateBadge.Bounds.Y > top);
        if (next != null) y = Math.Min(y, next.DateBadge.Bounds.Y - chatDateLayer.Bounds.Y - Math.Max(26, chatFloatingDate.DesiredSize.Height) - 6);
        chatFloatingDateText.Text = ChatPresentation.Day(visible.Message.SentAt);
        chatDateLayer.Place(visible.Root.Bounds.X + visible.Root.ActualWidth / 2 - chatDateLayer.Bounds.X, y, pinned);
        if (original != null && chatFloatingDate.IsVisible && original.DateBadge.Bounds.Bottom > top)
            original.DateBadge.Opacity = 1 - chatFloatingDate.Opacity;
    }

    private (bool Previous, bool Next) ChatMessageGroup(ChatMessage message)
    {
        var index = chatMessageItems.ToList().FindIndex(m => m.Id == message.Id);
        static bool Connected(ChatMessage a, ChatMessage b) => a.SenderId == b.SenderId &&
            a.SentAt.ToLocalTime().Date == b.SentAt.ToLocalTime().Date && Math.Abs((b.SentAt - a.SentAt).TotalSeconds) <= 120;
        return (index > 0 && Connected(chatMessageItems[index - 1].Message, message), index >= 0 && index + 1 < chatMessageItems.Count && Connected(message, chatMessageItems[index + 1].Message));
    }
}
