using Pookie.App;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ChatMessageListTests
{
    private static readonly DateTimeOffset Noon = new(new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Local));

    [Fact]
    public void ConfirmedMessageKeepsItsPendingRowWhileHistoryIsPrepended()
    {
        var list = new ChatMessageList();
        var pending = new ChatMessage("pending:1", 1, "sending", Noon);
        var confirmed = new ChatMessage("42", 1, "sent", Noon);
        list.Apply([pending]);
        var original = Assert.Single(list.Items);
        list.Entrances.Add(confirmed.Id);

        list.Confirm(pending.Id, confirmed);
        list.Apply([new("41", 2, "previous", Noon.AddMinutes(-1)), confirmed]);

        Assert.Equal(-1, list.IndexOf(pending.Id));
        Assert.Equal(1, list.IndexOf(confirmed.Id));
        Assert.Same(original, list.Items[1]);
        Assert.Equal(pending.Id, original.Key);
        Assert.Equal(confirmed.Body, original.Body);
        Assert.DoesNotContain(confirmed.Id, list.Entrances);
    }

    [Fact]
    public void AdjacentMessagesGroupOnlyForSameSenderWithinTwoMinutes()
    {
        var list = new ChatMessageList();
        var first = new ChatMessage("1", 1, "one", Noon);
        var second = new ChatMessage("2", 1, "two", Noon.AddSeconds(120));
        var third = new ChatMessage("3", 1, "three", Noon.AddSeconds(241));
        var fourth = new ChatMessage("4", 2, "four", Noon.AddSeconds(242));

        list.Apply([first, second, third, fourth]);

        Assert.True(list.StartsDay(first));
        Assert.False(list.StartsDay(second));
        Assert.Equal((false, true), list.Group(first));
        Assert.Equal((true, false), list.Group(second));
        Assert.Equal((false, false), list.Group(third));
        Assert.Equal((false, false), list.Group(fourth));
    }

    [Fact]
    public void LocalMidnightStartsNewGroupEvenWhenMessagesAreOneSecondApart()
    {
        var list = new ChatMessageList();
        var midnight = new DateTimeOffset(Noon.LocalDateTime.Date);
        var before = new ChatMessage("1", 1, "before", midnight.AddSeconds(-1).ToUniversalTime());
        var after = new ChatMessage("2", 1, "after", midnight.ToUniversalTime());

        list.Apply([before, after]);

        Assert.True(list.StartsDay(after));
        Assert.Equal((false, false), list.Group(before));
        Assert.Equal((false, false), list.Group(after));
    }
}
