using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal readonly record struct OutgoingStatus(ChatDelivery State, bool HasMedia, string? Error);

/// <summary>Commands shared by the bubble's keyboard bindings and its popup.</summary>
internal sealed record ChatMessageActions(
    Func<ChatMessage?, OutgoingStatus?> Outgoing,
    Func<bool> Sending,
    Action<ChatMessage> Reply,
    Action<ChatMessage> Select,
    Action<string> Copy,
    Action Retry,
    Action Discard,
    Action<ChatMessage> Save,
    Func<ChatMessage, bool> CanSave,
    Action<ChatMessage, string> React);

/// <summary>Live conversation data for recycled rows. No sender, reply or selection is captured at creation.</summary>
internal sealed record ChatBubbleData(
    Func<long> Account,
    Func<long?> Peer,
    Func<long?> CurrentUser,
    IReadOnlySet<string> Selected,
    Func<string, bool> TakeEntrance,
    Func<ChatMessage, bool> StartsDay,
    Func<ChatMessage, (bool Previous, bool Next)> Group,
    Func<ChatMessage, ChatReplyReference?> MediaReply,
    Func<ChatMessage, string?> MediaCaption,
    Func<string, IReadOnlyDictionary<long, string>?> Reactions,
    Func<long, IImageSource?> Avatar)
{
    internal ChatMessageProjection Project(ChatMessage message) => ChatProtocol.Project(message, Account(), Peer() ?? 0);

    internal ChatReplyReference? Reply(ChatMessage message)
    {
        var reply = Project(message).Reply ?? MediaReply(message);
        return reply == null ? null : reply with { PeerId = Peer() ?? reply.PeerId };
    }

    internal ChatReactionChip[] Chips(string id)
    {
        var account = Account();
        return Reactions(id)?.GroupBy(pair => pair.Value).OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new ChatReactionChip(group.Key, group.Select(pair => pair.Key).Order().ToArray(),
                group.Any(pair => pair.Key == account))).ToArray() ?? [];
    }
}

/// <summary>Media and layout operations shared by a conversation's bubble rows.</summary>
internal sealed record ChatBubbleBindings(
    ChatBubbleData Data,
    ChatMessageActions Actions,
    Func<Window> Window,
    Action<ChatBubbleRow, Point, bool> OpenMenu,
    Action<ChatBubbleRow> OpenMedia,
    Action<string> OpenMusic,
    Action<ChatReplyReference> Jump,
    Action<ChatQuoteView, ChatReplyReference> BindQuote,
    Action<ChatBubbleRow> BindMedia,
    Action<ChatBubbleRow> BindMusic,
    Action<FrameworkElement> StopAnimations,
    Action CaptureAnchor,
    Action FollowResize);
