using Pookie.App.Messages;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ChatInboxTests
{
    private static ChatConversation Dialog(long id, string name, int minute) =>
        new($"1:{id}", new() { Id = id, Username = name },
            new($"message-{id}", id, "text", DateTimeOffset.UnixEpoch.AddMinutes(minute)), false);

    [Fact]
    public void PinsKeepTheirOrderAndRemainingDialogsAreNewestFirstWithoutChangingPagination()
    {
        var inbox = new ChatController(TimeProvider.System);
        ChatConversation[] dialogs = [Dialog(2, "A", 3), Dialog(3, "B", 2), Dialog(4, "C", 1), Dialog(5, "D", 4)];
        inbox.ReplaceDialogs(dialogs);

        Assert.Equal(new long[] { 4, 2, 5, 3 }, inbox.Ordered([4, 8, 2]).Select(c => c.Recipient.Id));
        Assert.Equal(dialogs, inbox.Conversations);
    }

    [Fact]
    public void SearchRetainsLocalMessagesAndSkipsSelfDuplicatesAndInvalidUsers()
    {
        var inbox = new ChatController(TimeProvider.System);
        var local = Dialog(2, "Anna", 1);
        var renamed = Dialog(3, "Old", 2);
        inbox.ReplaceDialogs([local, renamed]);
        var matches = inbox.Matching("aNN");
        Assert.Same(local, Assert.Single(matches));

        var result = inbox.CombineRecipients(1, matches, [
            new() { Id = 0 }, new() { Id = 1 }, new() { Id = 2 }, new() { Id = 3, Username = "Ann" },
            new() { Id = 4, Username = "Annie" }, new() { Id = 4 }
        ]);

        Assert.Equal(3, result.Length);
        Assert.Same(local, result[0]);
        Assert.Same(renamed, result[1]);
        Assert.Equal("new:4", result[2].Id);
        Assert.Null(result[2].LastMessage);
        Assert.Equal(2, inbox.Conversations.Count);
    }

    [Fact]
    public void ConfirmationRequiresANewMatchingMessageFromTheSender()
    {
        var now = DateTimeOffset.UtcNow;
        var pending = new ChatPending(2, "text", "label", now, BeforeIds: ["old"]);
        var message = new ChatMessage("new", 1, "text", now.AddSeconds(-5));

        Assert.True(ChatDataController.Confirms(pending, message, 1, null));
        Assert.False(ChatDataController.Confirms(pending, message with { Id = "old" }, 1, null));
        Assert.False(ChatDataController.Confirms(pending, message, 1, ["new"]));
        Assert.False(ChatDataController.Confirms(pending, message with { SentAt = now.AddSeconds(-6) }, 1, null));
        Assert.False(ChatDataController.Confirms(pending, message with { SenderId = 2 }, 1, null));
        Assert.False(ChatDataController.Confirms(pending, message with { Body = "other" }, 1, null));
    }
}
