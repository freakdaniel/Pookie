using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Pookie.App;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ChatPageItemsTests
{
    private sealed record Item(string Id, string Text);

    [Fact]
    public void MovingDialogPreservesRowsAndOnlyReplacesChangedContent()
    {
        var original = new Item("A", "first");
        var items = new ObservableCollection<Item> { original, new("B", "old"), new("C", "removed") };
        var changes = new List<NotifyCollectionChangedAction>();
        items.CollectionChanged += (_, e) => changes.Add(e.Action);

        ChatPageItems.Apply(items, [new("B", "latest"), new("A", "first")], x => x.Id);

        Assert.Equal(new[] { NotifyCollectionChangedAction.Move, NotifyCollectionChangedAction.Replace,
            NotifyCollectionChangedAction.Remove }, changes);
        Assert.Equal("latest", items[0].Text);
        Assert.Same(original, items[1]);
    }

    [Fact]
    public void PrependingHistoryMaterializesTheOldListBeforeInserting()
    {
        var last = new Item("B", "last");
        var items = new ObservableCollection<Item> { last };
        ChatPageItems.Apply(items, items.Prepend(new Item("A", "older")), x => x.Id);
        Assert.Equal(2, items.Count);
        Assert.Same(last, items[1]);

        var changes = 0;
        items.CollectionChanged += (_, _) => ++changes;
        ChatPageItems.Apply(items, items, x => x.Id);
        Assert.Equal(0, changes);
    }
}
