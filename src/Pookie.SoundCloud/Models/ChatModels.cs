namespace Pookie.SoundCloud;

/// <summary>Transport message with optional locally authenticated content</summary>
/// <param name="Id">Identifier assigned by the service</param>
/// <param name="SenderId">Sender ID assigned by the transport</param>
/// <param name="Body">Original message text</param>
/// <param name="SentAt">Timestamp supplied by the transport</param>
public sealed record ChatMessage(string Id, long SenderId, string Body, DateTimeOffset SentAt)
{
    /// <summary>Locally verified extension content. The original transport text remains in <see cref="Body"/></summary>
    public string? ClientContent { get; init; }
    /// <summary>Identifies a message without disclosing its contents</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => "SoundCloud message (content redacted)";
}
/// <summary>Conversation summary for the current account</summary>
/// <param name="Id">Identifier assigned by the service</param>
/// <param name="Recipient">Other participant in the conversation</param>
/// <param name="LastMessage">Latest message when available</param>
/// <param name="Read">Whether the conversation has been marked read</param>
public sealed record ChatConversation(string Id, SoundCloudUser Recipient, ChatMessage? LastMessage, bool Read);
/// <summary>Page of conversation summaries</summary>
/// <param name="Conversations">Conversation summaries in response order</param>
/// <param name="NextHref">Continuation link or cursor, or null at the end</param>
public sealed record ChatConversationPage(ChatConversation[] Conversations, string? NextHref);
/// <summary>Page of messages from a single conversation</summary>
/// <param name="Messages">Messages in response order</param>
/// <param name="NextHref">Continuation link or cursor, or null at the end</param>
public sealed record ChatMessagePage(ChatMessage[] Messages, string? NextHref);
