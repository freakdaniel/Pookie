// SPDX-License-Identifier: BSD-3-Clause
using Pookie.SoundCloud;

namespace Pookie.App.Messages;

internal sealed partial class ChatDataController
{
    internal async Task RetryEnvelopeAsync(ChatMessage message, long peer)
    {
        var account = AccountId;
        var store = History;
        var token = ReadToken();
        var resolved = await ResolveEnvelopeAsync(message, account, peer, token, retry: true);
        if (account != AccountId || Recipient?.Id != peer) return;
        if (FindOutgoing(message) is { } outgoing)
        {
            outgoing.Message = resolved;
            if (Pending.TryGetValue(peer, out var pending) && pending.Body == resolved.Body)
                Inbox.SetPending(pending with { ClientContent = resolved.ClientContent });
            SaveState();
            delivery.RefreshTimeline();
            return;
        }
        if (store != null) await store.SavePageAsync(account, peer, new([resolved], null), updateRange: false, token: token);
        if (account != AccountId || Recipient?.Id != peer) return;
        Thread.Resolve(resolved);
        var reactions = store == null ? null : await store.ReactionsAsync(peer, Messages.Select(m => m.Id), token);
        if (account == AccountId && Recipient?.Id == peer)
        {
            if (reactions != null) Thread.Reactions = reactions;
            delivery.RefreshTimeline();
        }
    }

    private async Task<bool> ResolveStoredEnvelopesAsync(ChatHistoryStore store, long account, long peer, CancellationToken token)
    {
        while (true)
        {
            var pending = await store.UnresolvedExtensionsAsync(peer, token);
            if (pending.Length == 0) return true;
            var messages = await Task.WhenAll(pending.Select(message => ResolveEnvelopeAsync(message, account, peer, token)));
            if (History != store || AccountId != account) throw new OperationCanceledException(token);
            var ready = messages.Where(message => ChatProtocol.Project(message, account, peer).EventId != null).ToArray();
            if (ready.Length == 0) return false;
            await store.SavePageAsync(account, peer, new(ready, null), updateRange: false, token: token);
        }
    }
}
