namespace Pookie.SoundCloud;

/// <summary>Account-scoped conversation query or mutation</summary>
/// <param name="Kind">Operation or event discriminator</param>
/// <param name="UserId">Account acting on the resource</param>
/// <param name="RecipientId">Other participant, or zero for a conversation list</param>
/// <param name="Body">Text to send, omitted for reads and list requests</param>
/// <param name="Cursor">Conversation continuation URL, omitted for writes</param>
public sealed record ChatRequest(string Kind, long UserId, long RecipientId = 0, string? Body = null, string? Cursor = null)
{
    /// <summary>Maximum message length in UTF-16 code units</summary>
    public const int MaxBodyLength = 20000;
    /// <summary>True for sending a message or marking a conversation read</summary>
    public bool IsWrite => Kind is "send" or "read";
    /// <summary>Checks participant IDs, operation-specific fields, message length and pagination scope</summary>
    /// <returns>True if all required fields meet the protocol constraints</returns>
    public bool IsValid() => UserId is > 0 and <= 9007199254740991 &&
        (Kind == "list" ? RecipientId == 0 && Body == null :
         Kind is "thread" or "send" or "read" && RecipientId is > 0 and <= 9007199254740991 && RecipientId != UserId &&
         (Kind == "send" ? Body is { Length: > 0 and <= MaxBodyLength } && !string.IsNullOrWhiteSpace(Body) &&
             !Body.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')) : Body == null)) &&
        (IsWrite ? Cursor == null : Cursor == null || IsCursor(Cursor, UserId, RecipientId));

    /// <summary>Checks that a continuation URL belongs to the requested account and conversation</summary>
    /// <param name="value">Pagination cursor returned by the chat service</param>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="recipientId">Identifier of the other participant</param>
    /// <returns>True if the cursor is valid for these participants</returns>
    public static bool IsCursor(string value, long userId, long recipientId) => value.Length <= 8192 &&
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && SoundCloudWebClient.IsApiUri(uri) && uri.Fragment == "" &&
        uri.AbsolutePath == (recipientId == 0 ? $"/users/{userId}/conversations" : $"/users/{userId}/conversations/{recipientId}/messages");
    /// <summary>Reports the chat operation without the message body</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => $"Chat request ({Kind}; content redacted)";
}
