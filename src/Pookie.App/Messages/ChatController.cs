using Pookie.SoundCloud;

namespace Pookie.App.Messages;

/// <summary>Maintains one account's inbox, pagination, unread counts and read receipts.</summary>
internal sealed class ChatController(TimeProvider clock)
{
    internal sealed record Update(bool UnreadChanged, ChatMessagePage? SelectedPage, Exception? SelectedError);

    private readonly List<ChatConversation> dialogs = [];
    private readonly Dictionary<long, string> drafts = [];
    private readonly Dictionary<long, ChatPending> pending = [];
    internal IReadOnlyDictionary<long, string> Drafts => drafts;
    internal IReadOnlyDictionary<long, ChatPending> Pending => pending;
    private readonly Dictionary<long, DateTimeOffset> retryAfter = [];
    private readonly HashSet<long> markingRead = [];
    private long generation;

    internal ChatUnreadTracker Unread { get; } = new();
    internal IReadOnlyList<ChatConversation> Conversations => dialogs;
    internal bool Loaded { get; private set; }
    internal string? Cursor { get; private set; }

    internal void Reset()
    {
        ++generation;
        drafts.Clear();
        pending.Clear();
        dialogs.Clear();
        Unread.States.Clear();
        retryAfter.Clear();
        markingRead.Clear();
        Loaded = false;
        Cursor = null;
    }

    internal void RestoreLocal(ChatLocalState state, bool restoreDrafts)
    {
        if (state.Unread != null)
            foreach (var pair in state.Unread) Unread.States[pair.Key] = pair.Value;
        if (restoreDrafts)
            foreach (var pair in state.Drafts) SetDraft(pair.Key, pair.Value);
        foreach (var item in state.Pending) pending[item.RecipientId] = item with { Uncertain = true };
    }

    internal ChatLocalState Snapshot() =>
        new(drafts.ToDictionary(), pending.Values.ToArray(), Unread.States.TakeLast(500).ToDictionary());

    internal void SetDraft(long peer, string text)
    {
        if (text.Length == 0) drafts.Remove(peer);
        else drafts[peer] = text.Length <= ChatRequest.MaxBodyLength ? text : text[..ChatRequest.MaxBodyLength];
    }

    internal void ClearDrafts() => drafts.Clear();
    internal void RemovePending(long peer) => pending.Remove(peer);
    internal void SetPending(ChatPending item) => pending[item.RecipientId] = item;

    // A missing acknowledgement must never cause an automatic retry after restart.
    internal async Task StageAsync(ChatPending item, ChatLocalStore store, bool saveDrafts)
    {
        SetPending(item);
        try { await store.SaveAsync(Snapshot(), saveDrafts); }
        catch
        {
            if (ReferenceEquals(pending.GetValueOrDefault(item.RecipientId), item)) RemovePending(item.RecipientId);
            throw;
        }
    }

    internal ChatConversation[] Ordered(long[] pins)
    {
        int PinPosition(ChatConversation dialog)
        {
            var index = Array.IndexOf(pins, dialog.Recipient.Id);
            return index < 0 ? int.MaxValue : index;
        }

        return dialogs.OrderBy(PinPosition).ThenByDescending(c => c.LastMessage?.SentAt).ToArray();
    }

    internal ChatConversation[] Matching(string query) => dialogs
        .Where(c => c.Recipient.Username.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();

    internal ChatConversation[] CombineRecipients(long account, ChatConversation[] local, IEnumerable<SoundCloudUser> people)
    {
        var remote = people.Where(user => user.Id > 0 && user.Id != account)
            .Select(user => dialogs.FirstOrDefault(c => c.Recipient.Id == user.Id)
                ?? new ChatConversation($"new:{user.Id}", user, null, true));
        return local.Concat(remote).DistinctBy(c => c.Recipient.Id).ToArray();
    }

    internal void ReplaceDialogs(IEnumerable<ChatConversation> snapshot)
    {
        dialogs.Clear();
        dialogs.AddRange(snapshot);
    }

    internal void Restore(IEnumerable<ChatConversation> saved)
    {
        var peers = dialogs.Select(c => c.Recipient.Id).ToHashSet();
        dialogs.AddRange(saved.Where(c => peers.Add(c.Recipient.Id)));
    }

    internal void AddMissing(ChatConversation dialog)
    {
        if (!dialogs.Any(c => c.Id == dialog.Id)) dialogs.Add(dialog);
    }

    internal void EnsureRecipient(long account, SoundCloudUser recipient)
    {
        if (dialogs.Any(c => c.Recipient.Id == recipient.Id)) return;
        dialogs.Insert(0, new($"{Math.Min(account, recipient.Id)}:{Math.Max(account, recipient.Id)}", recipient, null, true));
    }

    internal void Upsert(ChatConversation conversation)
    {
        var index = dialogs.FindIndex(c => c.Recipient.Id == conversation.Recipient.Id);
        if (index >= 0) dialogs[index] = conversation;
        else dialogs.Insert(0, conversation);
        dialogs.Sort((a, b) => Nullable.Compare(b.LastMessage?.SentAt, a.LastMessage?.SentAt));
    }

    internal bool UpdateLatest(long peer, ChatMessage message)
    {
        var previous = dialogs.FirstOrDefault(c => c.Recipient.Id == peer);
        if (previous == null || previous.LastMessage == message) return false;
        Upsert(previous with { LastMessage = message });
        return true;
    }

    internal bool Append(ChatConversationPage page, long account)
    {
        var changed = false;
        foreach (var dialog in page.Conversations)
        {
            changed |= Unread.Observe(dialog, account);
            AddMissing(dialog);
        }
        Cursor = page.NextHref == Cursor ? null : page.NextHref;
        return changed;
    }

    internal async Task<Update?> RefreshAsync(ChatConversationPage result, long account, long? selected,
        Func<long, CancellationToken, Task<ChatMessagePage>> readThread, Action badgeChanged,
        Func<bool> current, CancellationToken token)
    {
        var owner = generation;
        ChatMessagePage? selectedPage = null;
        Exception? selectedError = null;
        if (!current() || token.IsCancellationRequested) return null;
        // Publish all inbox changes before any optional thread reads. A failed
        // read leaves a lower bound, and a concurrent mark-read takes precedence.
        var unreadChanged = false;
        var refinements = new List<(ChatConversation Conversation, ChatUnreadState Before, ChatUnreadState Provisional)>();
        foreach (var conversation in result.Conversations)
        {
            var peer = conversation.Recipient.Id;
            var before = Unread.States.GetValueOrDefault(peer);
            var refine = Unread.NeedsMessages(conversation);
            unreadChanged |= Unread.Observe(conversation, account);
            if (refine && before != null) refinements.Add((conversation, before, Unread.States[peer]));
        }
        // Publish the dialog and its unread watermark together. A receipt can
        // complete while optional thread reads are still refining the counts.
        var merged = result.Conversations.Concat(dialogs).DistinctBy(c => c.Id)
            .OrderByDescending(c => c.LastMessage?.SentAt).ToArray();
        ReplaceDialogs(merged);
        if (unreadChanged) badgeChanged();
        foreach (var (conversation, before, provisional) in refinements)
        {
            var peer = conversation.Recipient.Id;
            if (!ReferenceEquals(Unread.States.GetValueOrDefault(peer), provisional)) continue;
            try
            {
                var recent = await readThread(peer, token);
                if (generation != owner || !current() || token.IsCancellationRequested) return null;
                if (selected == peer) selectedPage = recent;
                if (ReferenceEquals(Unread.States.GetValueOrDefault(peer), provisional))
                    Unread.Observe(conversation, account, recent.Messages, before);
            }
            catch (Exception error) when (error is HttpRequestException or System.Text.Json.JsonException ||
                error is SoundCloudException { SessionRejected: false, RequiresBrowserVerification: false, StatusCode: not (401 or 403 or 429) })
            {
                if (generation != owner || !current() || token.IsCancellationRequested) return null;
                if (selected == peer) selectedError = error;
            }
        }

        if (!Loaded)
        {
            Cursor = result.NextHref;
            Loaded = true;
        }
        return new(unreadChanged, selectedPage, selectedError);
    }

    internal async Task<bool> MarkReadAsync(long peer, Func<Task> send, Func<bool> current,
        Func<string, bool>? displayed = null)
    {
        var dialog = dialogs.FirstOrDefault(c => c.Recipient.Id == peer);
        if (dialog is not { Read: false, LastMessage: { } last } ||
            retryAfter.GetValueOrDefault(peer) > clock.GetUtcNow()) return false;
        var owner = generation;
        var unread = Unread.States.GetValueOrDefault(peer);
        // The inbox and thread can finish in either order. The read endpoint
        // covers the entire conversation, including a newer inbox preview.
        bool CanMark() => current() && (displayed == null || displayed(last.Id) &&
            (unread is not { Count: > 0 } || unread.LastId == last.Id || displayed(unread.LastId)));
        if (!CanMark() || !markingRead.Add(peer)) return false;
        int CurrentIndex()
        {
            if (generation != owner || !CanMark() ||
                Unread.States.GetValueOrDefault(peer)?.LastId != unread?.LastId) return -1;
            return dialogs.FindIndex(c => c.Recipient.Id == peer && !c.Read && c.LastMessage?.Id == last.Id);
        }
        try
        {
            await send();
            var index = CurrentIndex();
            if (index < 0) return false;
            dialogs[index] = dialogs[index] with { Read = true };
            Unread.Clear(peer);
            retryAfter.Remove(peer);
            return true;
        }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or OperationCanceledException)
        {
            if (error is not OperationCanceledException && CurrentIndex() >= 0)
                retryAfter[peer] = clock.GetUtcNow().AddMinutes(error is SoundCloudException { StatusCode: 400 or 403 } ? 5 : 1);
            return false;
        }
        finally { if (owner == generation) markingRead.Remove(peer); }
    }
}
