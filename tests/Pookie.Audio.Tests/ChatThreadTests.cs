using Pookie.App.Messages;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ChatThreadTests
{
    private static ChatMessage Message(int id) =>
        new(id.ToString(), 42, "hello", DateTimeOffset.UnixEpoch.AddSeconds(id));

    private static ChatMessage[] Range(int start, int count) =>
        Enumerable.Range(start, count).Select(Message).ToArray();

    [Fact]
    public void RemoteRefreshPreservesReadingPositionWhileUpdatingInbox()
    {
        var thread = new ChatThread();
        thread.Merge(new(Range(1, 200), "older"), true, false, true, null);
        var change = thread.Merge(new([Message(200), Message(201)], "recent"), false, false, false, null);
        Assert.Equal("201", change.Latest?.Id);
        Assert.Equal("201", Assert.Single(change.Added).Id);
        Assert.Equal("1", thread.Messages[0].Id);
        Assert.Equal("200", thread.Messages[^1].Id);
        Assert.True(thread.HasNewer);
        Assert.Equal("older", thread.Cursor);
        Assert.Equal("recent", thread.LatestCursor);
        thread.Replace(thread.Shift([Message(201)], false, "199"), "older", false);
        Assert.Equal("201", thread.Messages[^1].Id);
        Assert.False(thread.HasNewer);
    }

    [Fact]
    public void CachedPagingRetainsTheAnchorInBothDirections()
    {
        var thread = new ChatThread();
        thread.Replace(Range(101, 200), null, false);
        var older = thread.Shift(Range(1, 101), true, "285");
        // The anchor is at index 180. Only 15 messages follow it at the end of the cache.
        Assert.Equal(Range(105, 196), older);
        Assert.Contains(Message(285), older);
        Assert.Equal(older.Length, older.Distinct().Count());
        var newer = thread.Shift(Range(301, 100), false, "105");
        Assert.Equal(200, newer.Length);
        Assert.Equal("105", newer[0].Id);
        Assert.Equal("101", thread.Messages[0].Id);
    }

    [Fact]
    public void RepeatedCursorEndsPagingAndDuplicateIdsDoNotCreateRows()
    {
        var thread = new ChatThread();
        thread.Merge(new([Message(2)], "first"), true, false, true, null);
        var change = thread.Merge(new([Message(1), Message(1), Message(2)], "first"), false, true, false, null);
        Assert.Single(change.Added);
        Assert.Null(thread.Cursor);
        Assert.Equal(new[] { "1", "2" }, thread.Visible(42, 90).Select(m => m.Id));
    }

    [Fact]
    public async Task GapLoadingStopsAtOverlapOrRepeatedCursor()
    {
        var thread = new ChatThread();
        thread.Replace([Message(1)], null, false);
        var calls = new List<string>();
        Task<ChatMessagePage> Load(string cursor, CancellationToken token)
        {
            calls.Add(cursor);
            return Task.FromResult(new ChatMessagePage(cursor == "a" ? [Message(3)] : Range(1, 2),
                cursor == "a" ? "b" : "c"));
        }
        var result = await thread.FillGapAsync(new([Message(4)], "a"), Load, default);
        Assert.Equal(new[] { "a", "b" }, calls);
        Assert.Equal(Range(1, 4), result.Messages);
        calls.Clear();
        var repeated = await thread.FillGapAsync(new([Message(4)], "a"), (cursor, _) =>
        {
            calls.Add(cursor);
            return Task.FromResult(new ChatMessagePage([Message(3)], "a"));
        }, default);
        Assert.Single(calls);
        Assert.Equal(Range(3, 2), repeated.Messages);
    }

    [Fact]
    public async Task LeavingDuringGapReadPreventsAnotherRequest()
    {
        var thread = new ChatThread();
        thread.Replace([Message(1)], null, false);
        using var leave = new CancellationTokenSource();
        var response = new TaskCompletionSource<ChatMessagePage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var pending = thread.FillGapAsync(new([Message(5)], "a"), (_, _) =>
        {
            reads++;
            return response.Task;
        }, leave.Token);
        leave.Cancel();
        response.SetResult(new([Message(4)], "b"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(1, reads);
        Assert.Equal(Message(1), Assert.Single(thread.Messages));
    }

    [Fact]
    public void ConfirmationUsesOnlyNewIdsAndKeepsLocalDeliveryOrderAfterRestoration()
    {
        var thread = new ChatThread();
        thread.Replace([Message(1)], null, false);
        var outgoing = new ChatThread.Outgoing(Message(2), ["1"], Message(4).SentAt);
        var page = new ChatMessagePage(Range(1, 3), null);
        var update = thread.Merge(page, false, false, true, outgoing);
        Assert.Equal("2", update.Confirmed?.Id);
        var restored = new ChatThread();
        restored.Restore(thread.Snapshot(50, false, "1", 10));
        Assert.Equal(new[] { "1", "3", "2" }, restored.Visible(42, 90).Select(m => m.Id));
    }

    [Fact]
    public void SwitchingThreadsPreservesAnchorAndEvictsLeastRecentlySavedConversation()
    {
        var thread = new ChatThread();
        thread.Replace(Range(1, 200), "previous", true);
        thread.Reactions["150"] = new() { [42] = "ok" };
        var cache = new ChatThreadCache();
        cache.Remember(1, thread.Snapshot(500, false, "150", 23));
        thread.Reactions["150"].Clear();
        cache.Remember(2, thread.Snapshot(0, true, null, 0));
        var first = Assert.IsType<ChatThreadSnapshot>(cache.Get(1));
        Assert.InRange(first.Messages.Length, 1, 100);
        Assert.Contains(Message(150), first.Messages);
        Assert.Equal("ok", first.Reactions["150"][42]);
        Assert.Equal(23, first.AnchorY);
        Assert.Equal("previous", first.Cursor);
        Assert.True(first.HasNewer);
        cache.Remember(1, first);
        cache.Remember(3, first);
        cache.Remember(4, first);
        Assert.Null(cache.Get(2));
        Assert.Equal(3, cache.Count);
        cache.Clear();
        Assert.Null(cache.Get(1));
        Assert.Equal(0, cache.Count);
    }
}
