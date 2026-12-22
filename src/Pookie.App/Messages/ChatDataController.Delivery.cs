using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App.Messages;

internal sealed partial class ChatDataController
{
    internal ChatOutgoingItem? FindOutgoing(ChatMessage? message) => message == null ? null : Outgoing.Values.FirstOrDefault(x => x.Message.Id == message.Id);

    internal bool WriteCurrent(long account, CancellationToken token) => !app.Disposed() && AccountId == account && app.User()?.Id == account &&
        api.Session != null && !token.IsCancellationRequested && AccountLifetime?.Token == token;

    internal async Task SendPendingAsync(ChatPending pending, long account, SoundCloudUser recipient, CancellationToken token)
    {
        if (!WriteCurrent(account, token)) return;
        if (pending.ClientContent != null && (!ChatEnvelopeHosting.IsReference(pending.Body) || pending.Body.Length > ChatEnvelopeHosting.MaxWireLength))
            throw new InvalidOperationException(UiText.Get("chats.message.invalidCode"));
        var conversation = await api.SendMessageAsync(account, recipient.Id, pending.Body, token);
        if (!WriteCurrent(account, token)) return;
        if (conversation.Recipient.Id != recipient.Id || conversation.LastMessage is not { } confirmed || confirmed.SenderId != account || confirmed.Body != pending.Body)
            throw new SoundCloudException(UiText.Get("chats.send.contentUnconfirmed"));
        if (Recipient?.Id == recipient.Id) delivery.CloseGifs();
        confirmed = confirmed with { ClientContent = pending.ClientContent };
        conversation = conversation with { LastMessage = confirmed };
        Inbox.RemovePending(recipient.Id);
        if (Outgoing.TryGetValue(recipient.Id, out var outgoing))
        {
            outgoing.State = ChatDelivery.Sent;
            outgoing.Error = null;
            outgoing.Message = outgoing.Message with { Body = confirmed.Body, SentAt = confirmed.SentAt };
            delivery.RefreshTimeline();
        }
        Inbox.Upsert(conversation);
        if (Recipient?.Id == recipient.Id)
        {
            // POST last_message and GET messages can have different IDs/serialization.
            // Only the thread endpoint supplies displayed rows; never insert a second representation.
            ThreadRefreshRequested = true;
            await RefreshThreadAsync();
        }
        ui.RenderInbox();
        SaveState();
    }

    internal void ReconcilePending()
    {
        if (Recipient == null || app.User() is not { } user || !Pending.TryGetValue(Recipient.Id, out var pending)) return;
        var beforeSend = Outgoing.GetValueOrDefault(Recipient.Id)?.BeforeSendIds;
        if (Messages.Any(message => Confirms(pending, message, user.Id, beforeSend)))
            CompletePending(Recipient.Id, fromCache: false);
        delivery.RefreshTimeline();
    }

    internal static bool Confirms(ChatPending pending, ChatMessage message, long account, HashSet<string>? beforeSend) =>
        message.SenderId == account && message.Body == pending.Body && message.SentAt >= pending.CreatedAt.AddSeconds(-5) &&
        !(beforeSend?.Contains(message.Id) ?? pending.BeforeIds?.Contains(message.Id) ?? false);

    internal async Task ConfirmCachedPendingAsync()
    {
        if (Recipient == null || History == null || !Pending.TryGetValue(Recipient.Id, out var pending)) return;
        var peer = Recipient.Id;
        var revision = Revision;
        var store = History;
        var proof = await store.FindConfirmationAsync(peer, AccountId, pending, ReadToken());
        if (revision != Revision || History != store || proof == null || Pending.GetValueOrDefault(peer) != pending) return;
        CompletePending(peer, fromCache: true);
        delivery.RefreshTimeline();
        ui.RefreshComposer();
    }

    private void CompletePending(long peer, bool fromCache)
    {
        Inbox.RemovePending(peer);
        Outgoing.Remove(peer);
        Inbox.SetDraft(peer, "");
        if (fromCache) Workspace.Drafts?.Remove(peer);
        delivery.ClearComposer(fromCache);
        if (fromCache) SaveWorkspace();
        SaveState();
    }
}
