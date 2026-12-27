namespace Pookie.SoundCloud;

/// <summary>Creates a timed or untimed track comment, or removes an existing comment</summary>
/// <param name="Kind">Operation or event discriminator</param>
/// <param name="TrackId">Identifier of the associated track</param>
/// <param name="Body">Text to post, omitted for deletion</param>
/// <param name="Timestamp">Optional track offset in milliseconds</param>
/// <param name="CommentId">Parent or target comment ID when required by the operation</param>
public sealed record CommentWriteRequest(string Kind, long TrackId, string? Body = null, double? Timestamp = null, long CommentId = 0)
{
    /// <summary>Maximum comment length in UTF-16 code units</summary>
    public const int MaxBodyLength = 1000;
    /// <summary>Checks the track, comment body and optional time offset for creation, or the comment ID for deletion</summary>
    /// <returns>True if all required fields meet the protocol constraints</returns>
    public bool IsValid() => TrackId is > 0 and <= 9007199254740991 &&
        (Kind == "create" ? CommentId == 0 && Body is { Length: > 0 and <= MaxBodyLength } && !string.IsNullOrWhiteSpace(Body) &&
            !Body.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')) &&
            (Timestamp == null || double.IsFinite(Timestamp.Value) && Timestamp is >= 0 and <= 86400000) :
         Kind == "delete" && CommentId is > 0 and <= 9007199254740991 && Body == null && Timestamp == null);
    /// <summary>Reports the operation without including the comment text</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => $"Comment write ({Kind}; body redacted)";
}

/// <summary>GraphQL documents for track comment mutations</summary>
public static class CommentWriteQueries
{
    /// <summary>GraphQL mutation for posting a track comment</summary>
    public const string Create = """
        mutation PookieCreateTrackComment($input: CreateTrackCommentInput!) {
          createTrackComment(input: $input) {
            comment { urn body createdAt trackTime user { urn username avatarUrl permalinkUrl } }
          }
        }
        """;
    /// <summary>GraphQL mutation for deleting a comment by URN</summary>
    public const string Delete = """
        mutation PookieDeleteTrackComment($input: DeleteTrackCommentInput!) {
          deleteTrackComment(input: $input)
        }
        """;
}
