using Pookie.App.Storage;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App.Messages;

internal sealed partial class ChatDataController
{
    internal async Task RestoreHistoryAsync()
    {
        if (DiskRestored || History == null) return;
        DiskRestored = true;
        var account = AccountId; var store = History; var token = AccountLifetime!.Token;
        try
        {
            var dialogs = await store.LoadDialogsAsync(token);
            if (History != store || AccountId != account) return;
            Inbox.Restore(dialogs);
            ui.RenderInbox();
            if (Recipient == null && Workspace.LastPeer is { } peer && Conversations.FirstOrDefault(c => c.Recipient.Id == peer) is { } last)
            {
                var position = Workspace.Positions.GetValueOrDefault(peer);
                var window = await store.LoadWindowAsync(peer, position is { Bottom: false } ? position.MessageId : null, token: token);
                var reactions = await store.ReactionsAsync(peer, token, window.Messages.Select(m => m.Id));
                var newer = window.Messages.Length > 0 && (await store.AfterAsync(peer, window.Messages[^1], 1, token)).Length > 0;
                if (History != store || AccountId != account) return;
                if (Recipient != null) return;
                if (window.Messages.Length > 0)
                    ThreadCache.Remember(peer, new(window.Messages, [], window.Cursor, window.Cursor, 0,
                        position?.Bottom ?? true, position?.MessageId, position?.Y ?? 0, reactions, newer));
                await SelectAsync(last.Recipient);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or System.IO.IOException or InvalidOperationException)
        { if (History == store) RetireHistory(); ui.InboxStatus.Value = UiText.Get("chats.history.cacheFallback"); }
    }

    private async Task RestoreWindowAsync(SoundCloudUser peer)
    {
        if (History == null) return;
        var store = History; var revision = Revision; var token = ReadToken();
        try
        {
            var position = Workspace.Positions.GetValueOrDefault(peer.Id);
            var window = await store.LoadWindowAsync(peer.Id, position is { Bottom: false } ? position.MessageId : null, token: token);
            var reactions = await store.ReactionsAsync(peer.Id, token, window.Messages.Select(m => m.Id));
            if (History != store || Revision != revision || Recipient?.Id != peer.Id) return;
            if (window.Messages.Length == 0) return;
            var newer = (await store.AfterAsync(peer.Id, window.Messages[^1], 1, token)).Length > 0;
            if (Revision != revision || History != store) return;
            Thread.Restore(new(window.Messages, [], window.Cursor, window.Cursor, 0,
                position?.Bottom ?? true, position?.MessageId, position?.Y ?? 0, reactions, newer));
            if (position is { Bottom: false, MessageId: not null })
                ui.RestoreAnchor(position.MessageId, position.Y, 0);
            else ui.RequestBottom();
        }
        catch (OperationCanceledException) { }
        catch (Microsoft.Data.Sqlite.SqliteException) { }
    }

    internal async Task CachePageAsync(long account, long peer, ChatMessagePage result, string? cursor, CancellationToken token)
    {
        if (History is not { } store) return;
        try
        {
            await store.SavePageAsync(account, peer, result, cursor, token);
            if (History == store && Recipient?.Id == peer) OlderCacheBoundary = null;
            var reactions = await store.ReactionsAsync(peer, token, Messages.Concat(result.Messages).Where(m => !ChatProtocol.Project(m, account, peer).IsReaction).Select(m => m.Id).Distinct().TakeLast(200));
            if (History == store && Recipient?.Id == peer) Thread.Reactions = reactions;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or System.IO.IOException or InvalidOperationException)
        { if (History == store) RetireHistory(); ui.ThreadStatus.Value = UiText.Get("chats.cache.historyUnavailable"); }
    }

    internal async Task<ChatMessage> ResolveEnvelopeAsync(ChatMessage message, long account, long peer, CancellationToken token, bool retry = false)
    {
        if (!ChatEnvelopeHosting.IsReference(message.Body) || AccountId != account) return message;
        var host = app.Media(); var resolver = Envelopes; var history = History;
        var content = message.SenderId != account ? null :
            Pending.GetValueOrDefault(peer) is { } pending && pending.Body == message.Body ? pending.ClientContent :
            Outgoing.GetValueOrDefault(peer)?.Message is { } outgoing && outgoing.Body == message.Body ? outgoing.ClientContent : null;
        if (content == null && Recipient?.Id == peer)
            content = Messages.FirstOrDefault(m => m.SenderId == message.SenderId && m.Body == message.Body)?.ClientContent;
        content ??= Conversations.FirstOrDefault(c => c.Recipient.Id == peer)?.LastMessage is { } last && last.SenderId == message.SenderId && last.Body == message.Body ? last.ClientContent : null;
        if (content != null) message = message with { ClientContent = content };
        if (message.ClientContent == null && history != null)
        {
            var saved = await history.FindMessageAsync(peer, message.Id, token);
            if (saved?.Body == message.Body && saved.SenderId == message.SenderId) message = message with { ClientContent = saved.ClientContent };
        }
        return await resolver.ResolveAsync(host, message, account, peer, token, retry);
    }

    internal async Task<ChatMessagePage> GetMessagesAsync(long account, long peer, string? cursor = null, CancellationToken token = default)
    {
        var page = await api.GetMessagesAsync(account, peer, cursor, token);
        return page with { Messages = await Task.WhenAll(page.Messages.Select(message => ResolveEnvelopeAsync(message, account, peer, token))) };
    }

    internal async Task<ChatConversationPage> GetConversationsAsync(long account, string? cursor = null, CancellationToken token = default)
    {
        var page = await api.GetConversationsAsync(account, cursor, token);
        return page with
        {
            Conversations = await Task.WhenAll(page.Conversations.Select(async dialog => dialog.LastMessage is { } last
            ? dialog with { LastMessage = await ResolveEnvelopeAsync(last, account, dialog.Recipient.Id, token) } : dialog))
        };
    }

    // A scan can be scoped to one recipient or include conversations outside the visible inbox.
    internal async Task<bool> ScanHistoryAsync(ChatHistoryStore store, long account, long? scope, CancellationToken token,
        Func<int, Task> pageLoaded, Func<Task> peerLoaded)
    {
        void CheckAccount()
        {
            token.ThrowIfCancellationRequested();
            if (History != store || AccountId != account) throw new OperationCanceledException(token);
        }

        var peers = Conversations.Select(c => c.Recipient.Id).Where(p => scope == null || p == scope).ToHashSet();
        if (scope != null) peers.Add(scope.Value);
        else
        {
            var listCursor = ListCursor;
            var listed = new HashSet<string>();
            while (listCursor != null && listed.Add(listCursor))
            {
                CheckAccount();
                var dialogs = await GetConversationsAsync(account, listCursor, token);
                await store.SaveDialogsAsync(dialogs.Conversations, token);
                CheckAccount();
                foreach (var dialog in dialogs.Conversations)
                {
                    peers.Add(dialog.Recipient.Id);
                    Inbox.AddMissing(dialog);
                }
                listCursor = dialogs.NextHref;
            }
        }

        var total = 0;
        var incomplete = false;
        foreach (var peer in peers)
        {
            CheckAccount();
            var cached = await store.LoadWindowAsync(peer, token: token);
            if (!cached.Complete)
            {
                var cursor = cached.Cursor;
                var visited = new HashSet<string>();
                do
                {
                    CheckAccount();
                    var page = await GetMessagesAsync(account, peer, cursor, token);
                    await store.SavePageAsync(account, peer, page, cursor, token);
                    CheckAccount();
                    total += page.Messages.Length;
                    await pageLoaded(total);
                    cursor = page.NextHref;
                } while (cursor != null && visited.Add(cursor));
            }
            incomplete |= !await ResolveStoredEnvelopesAsync(store, account, peer, token);
            CheckAccount();
            await peerLoaded();
        }
        return incomplete;
    }
}
