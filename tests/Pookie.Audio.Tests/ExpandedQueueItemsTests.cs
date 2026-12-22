using Pookie.App;
using Pookie.App.Playback;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ExpandedQueueItemsTests
{
    [Fact]
    public void RepeatedTracksKeepDistinctKeysAndManualEntriesPrecedeContext()
    {
        var queue = new PlaybackQueue();
        var track = new SoundCloudTrack { Id = 7 };
        var current = queue.StartContext(new("playlist", "Saved title", "Playlist"), [track, track], 0);
        var manual = queue.Enqueue(track);
        var items = ExpandedQueueItems.From(queue.Snapshot, "Another page", "");
        var rows = items.Blocks.Where(row => row.Kind == QueueBlockKind.Track).ToArray();

        Assert.Equal(3, rows.Select(row => row.Key).Distinct().Count());
        Assert.Equal(items.CurrentKey, rows[0].Key);
        Assert.Equal(current.EntryId, rows[0].EntryId);
        Assert.Equal(manual.EntryId, rows[1].EntryId);
        Assert.Equal("Saved title", items.Blocks.Single(row => row.Kind == QueueBlockKind.Source).Title);
        Assert.Equal(2, items.Upcoming.Length);
        queue.Next();
        var next = ExpandedQueueItems.From(queue.Snapshot, "", "");
        Assert.Equal(rows[1].Key, next.CurrentKey);
        Assert.Empty(next.Blocks.Single(row => row.Kind == QueueBlockKind.Source).Subtitle);
    }

    [Fact]
    public void EmptyQueueRetainsBothSpacersAndFallbackOrigin()
    {
        var items = ExpandedQueueItems.From(new PlaybackQueue().Snapshot, "Origin", "Subtitle");
        Assert.Null(items.CurrentKey);
        Assert.Empty(items.Upcoming);
        Assert.Equal(QueueBlockKind.Spacer, items.Blocks[0].Kind);
        Assert.Equal(QueueBlockKind.Spacer, items.Blocks[^1].Kind);
        var source = items.Blocks.Single(row => row.Kind == QueueBlockKind.Source);
        Assert.Equal("Origin", source.Title);
        Assert.Equal("Subtitle", source.Subtitle);
    }
}
