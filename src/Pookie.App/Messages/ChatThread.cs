using Pookie.SoundCloud;

namespace Pookie.App.Messages;

/// <summary>One conversation's bounded reading window, delivery ordering and history cursors.</summary>
internal sealed class ChatThread
{
    internal const int Limit = 200;
    internal sealed record Outgoing(ChatMessage Message, HashSet<string> BeforeSendIds, DateTimeOffset DisplayOrder);
    internal sealed record Change(ChatMessage[] Added, ChatMessage? Confirmed, ChatMessage? Latest);

    private readonly List<ChatMessage> messages = [];
    private readonly Dictionary<string, DateTimeOffset> order = [];
    internal IReadOnlyList<ChatMessage> Messages => messages;
    internal Dictionary<string, Dictionary<long, string>> Reactions { get; set; } = [];
    internal string? Cursor { get; private set; }
    internal string? LatestCursor { get; private set; }
    internal bool Loaded { get; private set; }
    internal bool HasNewer { get; private set; }

    internal DateTimeOffset Order(ChatMessage message) => order.GetValueOrDefault(message.Id, message.SentAt);

    internal List<ChatMessage> Visible(long account, long peer)
    {
        var result = new List<ChatMessage>();
        var seen = new HashSet<(long, string)>();
        foreach (var message in messages.OrderBy(Order))
        {
            var content = ChatProtocol.Project(message, account, peer);
            if (!content.IsReaction && seen.Add((message.SenderId, content.EventId ?? message.Id))) result.Add(message);
        }
        return result;
    }

    internal void Resolve(ChatMessage resolved)
    {
        var index = messages.FindIndex(m => m.Id == resolved.Id && m.Body == resolved.Body);
        if (index >= 0) messages[index] = resolved;
    }

    internal void MarkLoaded() => Loaded = true;
    internal void ReachedLatest() => HasNewer = false;

    internal void Replace(IEnumerable<ChatMessage> window, string? cursor, bool hasNewer)
    {
        var replacement = window.ToArray();
        messages.Clear();
        messages.AddRange(replacement);
        Cursor = cursor;
        HasNewer = hasNewer;
    }

    internal void Restore(ChatThreadSnapshot snapshot)
    {
        Replace(snapshot.Messages, snapshot.Cursor, snapshot.HasNewer);
        Loaded = true;
        LatestCursor = snapshot.LatestCursor;
        order.Clear();
        foreach (var entry in snapshot.Order) order.Add(entry.Key, entry.Value);
        Reactions = snapshot.Reactions;
    }

    internal ChatThreadSnapshot Snapshot(double offset, bool atBottom, string? anchorId, double anchorY)
    {
        var trimmed = messages.Count > Limit;
        var retained = messages.TakeLast(trimmed ? 30 : Limit).ToArray();
        var ids = retained.Select(message => message.Id).ToHashSet();
        return new(retained, order.Where(pair => ids.Contains(pair.Key)).ToDictionary(),
            trimmed ? LatestCursor : Cursor, LatestCursor, trimmed ? 0 : offset, trimmed || atBottom,
            trimmed ? null : anchorId, anchorY, Reactions.Where(pair => ids.Contains(pair.Key))
                .ToDictionary(pair => pair.Key, pair => new Dictionary<long, string>(pair.Value)), HasNewer);
    }

    // Read through a gap to persist intervening pages even when only the latest ones fit on screen.
    internal async Task<ChatMessagePage> FillGapAsync(ChatMessagePage page,
        Func<string, CancellationToken, Task<ChatMessagePage>> readAndCache, CancellationToken token)
    {
        if (messages.Count == 0 || page.Messages.Length == 0) return page;
        var known = messages.Select(message => message.Id).ToHashSet();
        if (page.Messages.Any(m => known.Contains(m.Id))) return page;
        var newer = page.Messages.ToList();
        var visited = new HashSet<string>();
        var cursor = page.NextHref;
        while (cursor != null && visited.Add(cursor))
        {
            token.ThrowIfCancellationRequested();
            var segment = await readAndCache(cursor, token);
            token.ThrowIfCancellationRequested();
            if (newer.Count < Limit) newer.AddRange(segment.Messages.TakeLast(Limit - newer.Count));
            if (segment.Messages.Any(m => known.Contains(m.Id))) break;
            cursor = segment.NextHref;
        }
        return page with { Messages = newer.DistinctBy(m => m.Id).OrderBy(m => m.SentAt).ToArray() };
    }

    internal ChatMessage[] Shift(IEnumerable<ChatMessage> segment, bool older, string? anchorId)
    {
        var combined = messages.Concat(segment).DistinctBy(m => m.Id)
            .OrderBy(m => m.SentAt).ThenBy(m => m.Id, StringComparer.Ordinal).ToArray();
        var anchor = anchorId == null ? -1 : Array.FindIndex(combined, m => m.Id == anchorId);
        var start = older ? 0 : Math.Max(0, combined.Length - Limit);
        if (anchor >= 0) start = Math.Clamp(start, Math.Max(0, anchor - (Limit - 20)), anchor);
        return combined.Skip(start).Take(Limit).ToArray();
    }

    internal Change Merge(ChatMessagePage page, bool initial, bool older, bool nearBottom, Outgoing? outgoing)
    {
        Loaded = true;
        if (!older) LatestCursor = page.NextHref;
        var ids = messages.Select(m => m.Id).ToHashSet();
        var added = page.Messages.Where(m => ids.Add(m.Id)).ToArray();
        foreach (var resolved in page.Messages.Where(m => m.ClientContent != null)) Resolve(resolved);

        // A refresh must not evict the messages being read away from the bottom.
        var deferred = !older && (HasNewer || !nearBottom && messages.Count + added.Length > Limit);
        if (deferred) HasNewer = true;
        else messages.AddRange(added);
        var requested = older ? Cursor : null;
        if (initial || older || Cursor == null && messages.Count == added.Length)
            Cursor = page.NextHref == requested ? null : page.NextHref;

        ChatMessage? confirmed = null;
        if (outgoing != null)
        {
            var sent = outgoing.Message;
            confirmed = messages.FirstOrDefault(m => m.SenderId == sent.SenderId && m.Body == sent.Body &&
                !outgoing.BeforeSendIds.Contains(m.Id) && m.SentAt >= sent.SentAt.AddSeconds(-5));
            if (confirmed != null && outgoing.DisplayOrder != default) order[confirmed.Id] = outgoing.DisplayOrder;
        }

        var sorted = messages.OrderBy(Order).ToArray();
        if (older && sorted.Length > Limit) HasNewer = true;
        messages.Clear();
        messages.AddRange(older ? sorted.Take(Limit) : sorted.TakeLast(Limit));
        return new(added, confirmed, deferred ? page.Messages.LastOrDefault() : messages.LastOrDefault());
    }
}
