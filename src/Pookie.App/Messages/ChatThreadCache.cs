using Pookie.SoundCloud;

namespace Pookie.App.Messages;

internal sealed record ChatThreadSnapshot(ChatMessage[] Messages, Dictionary<string, DateTimeOffset> Order,
    string? Cursor, string? LatestCursor, double Offset, bool AtBottom, string? AnchorId, double AnchorY,
    Dictionary<string, Dictionary<long, string>> Reactions, bool HasNewer);

/// <summary>Recent conversations for the current account. SQLite retains the full message history.</summary>
internal sealed class ChatThreadCache
{
    private readonly Dictionary<long, ChatThreadSnapshot> threads = [];
    private readonly LinkedList<long> recency = [];
    internal int Count => threads.Count;
    internal ChatThreadSnapshot? Get(long peer) => threads.GetValueOrDefault(peer);

    internal void Clear()
    {
        threads.Clear();
        recency.Clear();
    }

    private static long EstimatedBytes(ChatThreadSnapshot thread) =>
        thread.Messages.Sum(static message => 2L * message.Body.Length + 256);

    internal void Remember(long peer, ChatThreadSnapshot snapshot)
    {
        threads[peer] = snapshot;
        recency.Remove(peer);
        recency.AddLast(peer);
        foreach (var id in recency)
        {
            var other = threads[id];
            if (id == peer || other.Messages.Length <= 100) continue;
            var start = other.AnchorId == null ? other.Messages.Length - 100 :
                Math.Max(0, Array.FindIndex(other.Messages, m => m.Id == other.AnchorId) - 8);
            var retained = other.Messages.Skip(start).Take(100).ToArray();
            var keys = retained.Select(m => m.Id).ToHashSet();
            threads[id] = other with
            {
                Messages = retained,
                Order = other.Order.Where(pair => keys.Contains(pair.Key)).ToDictionary(),
                Reactions = other.Reactions.Where(pair => keys.Contains(pair.Key)).ToDictionary()
            };
        }
        while (threads.Count > 3 || threads.Values.Sum(EstimatedBytes) > 8 * 1024 * 1024)
        {
            threads.Remove(recency.First!.Value);
            recency.RemoveFirst();
        }
    }
}
