using Pookie.App;
using Pookie.App.Messages;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ChatSearchSelectionTests
{
    private static ChatSearchHit Hit(string id, long peer = 12) =>
        new(peer, new(id, peer, "текст", DateTimeOffset.UnixEpoch));

    [Fact]
    public void EmptyResultsAndInvalidIndicesDoNotSelectAnything()
    {
        var selection = new ChatSearchSelection();
        Assert.Equal(-1, selection.Next(1));
        Assert.Null(selection.Select(-1));
        Assert.Empty(selection.Counter);
        selection.Replace([Hit("a")], false);
        Assert.Null(selection.Select(1));
        Assert.Equal("1", selection.Counter);
    }

    [Fact]
    public void NavigationStartsAtEitherEndAndWraps()
    {
        var selection = new ChatSearchSelection();
        selection.Replace([Hit("a"), Hit("b"), Hit("c")], false);
        Assert.Equal(0, selection.Next(1));
        Assert.Equal(2, selection.Next(-1));
        Assert.Equal("a", selection.Select(0)?.Message.Id);
        Assert.Equal(2, selection.Next(-1));
        Assert.Equal("c", selection.Select(2)?.Message.Id);
        Assert.Equal(0, selection.Next(1));
    }

    [Fact]
    public void HistoryScanTracksTheMessageEvenWhenItsIndexChanges()
    {
        var selection = new ChatSearchSelection();
        selection.Replace([Hit("a"), Hit("b")], false);
        selection.Select(1);
        selection.Replace([Hit("x"), Hit("b", 13), Hit("b")], true);
        Assert.Equal("3 / 3", selection.Counter);
        selection.Replace([Hit("b", 13)], true);
        Assert.Equal(-1, selection.Index);
        Assert.Equal("1", selection.Counter);
    }

    [Fact]
    public void NewQueryAndClosingSearchClearThePreviousSelection()
    {
        var selection = new ChatSearchSelection();
        selection.Replace([Hit("a")], false);
        selection.Select(0);
        selection.Replace([Hit("a"), Hit("b")], false);
        Assert.Equal(-1, selection.Index);
        selection.Select(1);
        selection.Replace([], false);
        Assert.Empty(selection.Hits);
        Assert.Empty(selection.Counter);
    }
}
