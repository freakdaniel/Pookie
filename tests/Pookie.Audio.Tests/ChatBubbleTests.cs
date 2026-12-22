using Pookie.App;
using Pookie.App.Messages;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ChatBubbleTests
{
    private static readonly ChatMessage Message = new("id", 1, "hello", DateTimeOffset.UnixEpoch);

    [Fact]
    public void MenuContextExpiresWhenAccountConversationOrPageChanges()
    {
        var context = new MessageMenuContext(Message, 1, 2, default, "selected");
        Assert.True(context.Matches(1, 2, true));
        Assert.False(context.Matches(3, 2, true));
        Assert.False(context.Matches(1, 3, true));
        Assert.False(context.Matches(1, null, true));
        Assert.False(context.Matches(1, 2, false));
    }

    [Fact]
    public void RecycledBindingUsesCurrentConversationForRepliesAndReactionOwnership()
    {
        long account = 1, peer = 2;
        var reactions = new Dictionary<long, string> { [2] = "B", [1] = "A" };
        var data = new ChatBubbleData(() => account, () => peer, () => account, new HashSet<string>(),
            _ => false, _ => false, _ => default, _ => new ChatReplyReference(99, "reply", "text"),
            _ => null, _ => reactions, _ => null);
        Assert.Equal(2, data.Reply(Message)?.PeerId);
        Assert.Equal("A", Assert.Single(data.Chips("id"), item => item.Own).Emoji);
        account = 2;
        peer = 1;
        Assert.Equal(1, data.Reply(Message)?.PeerId);
        Assert.Equal("B", Assert.Single(data.Chips("id"), item => item.Own).Emoji);
        reactions[1] = "B";
        Assert.Equal(new long[] { 1, 2 }, Assert.Single(data.Chips("id")).Authors);
    }
}
