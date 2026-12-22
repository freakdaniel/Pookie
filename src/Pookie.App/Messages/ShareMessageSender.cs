using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App.Messages;

internal sealed record ShareChatBindings(Func<Task> EnsureAccountAsync, Func<CancellationToken?> AccountToken,
    Func<ChatLocalStore?> Store, Func<bool> SaveDrafts, Func<long?> Peer, Func<IReadOnlyList<ChatMessage>> Messages,
    Action RefreshComposer, Action<string, LibraryItem> CacheMusic, Action SaveState, Action<long> Confirmed);

internal readonly record struct ShareDelivery(bool Sent, Exception? Error = null, bool Uncertain = false, bool Pending = false);

/// <summary>Stages outgoing shares before sending. Unconfirmed writes stay pending for chat reconciliation.</summary>
internal sealed class ShareMessageSender(SoundCloudWebClient api, ChatController controller, ShareChatBindings chat)
{
    internal IReadOnlyList<ChatConversation> Conversations => controller.Conversations;
    internal IReadOnlyDictionary<long, ChatPending> Pending => controller.Pending;

    internal void RefreshComposer() => chat.RefreshComposer();

    internal async Task<ShareDelivery> SendAsync(long account, SoundCloudUser recipient, string body, string link,
        LibraryItem? item, Func<bool> currentAccount, CancellationToken token)
    {
        var posted = false;
        ChatPending? pending = null;
        try
        {
            await chat.EnsureAccountAsync();
            if (!currentAccount() || chat.AccountToken() is not { } accountToken || chat.Store() is not { } store) return default;
            token = accountToken;
            if (Pending.ContainsKey(recipient.Id))
            {
                return new(false, Pending: true);
            }
            var before = chat.Peer() == recipient.Id ? chat.Messages().Select(message => message.Id).TakeLast(64).ToArray()
                : Conversations.FirstOrDefault(conversation => conversation.Recipient.Id == recipient.Id)?.LastMessage is { } last ? [last.Id] : Array.Empty<string>();
            pending = new(recipient.Id, body, ChatProtocol.Clip(body, 255), DateTimeOffset.UtcNow, true, before);
            var staged = controller.StageAsync(pending, store, chat.SaveDrafts());
            chat.RefreshComposer();
            await staged;
            token.ThrowIfCancellationRequested();
            if (!currentAccount()) return default;
            if (item != null) chat.CacheMusic(link, item);
            posted = true;
            var conversation = await api.SendMessageAsync(account, recipient.Id, body, token);
            if (!currentAccount() || token.IsCancellationRequested) return default;
            if (conversation.Recipient.Id != recipient.Id || conversation.LastMessage is not { } confirmed ||
                confirmed.SenderId != account || confirmed.Body != body)
                throw new SoundCloudException(UiText.Get("chats.send.contentUnconfirmed"));
            if (Pending.GetValueOrDefault(recipient.Id) == pending) controller.RemovePending(recipient.Id);
            controller.Upsert(conversation);
            chat.Confirmed(recipient.Id);
            return new(true);
        }
        catch (OperationCanceledException) when (!currentAccount() || token.IsCancellationRequested) { return default; }
        catch (Exception error)
        {
            if (!currentAccount()) return default;
            var uncertain = posted && error is not SoundCloudException { StatusCode: >= 400 and < 500 and not 408 };
            if (!uncertain && pending != null && Pending.GetValueOrDefault(recipient.Id) == pending)
            { controller.RemovePending(recipient.Id); chat.SaveState(); }
            return new(false, error, uncertain);
        }
    }
}
