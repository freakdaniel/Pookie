namespace Pookie.SoundCloud;

/// <summary>Track detail query with paging and sorting options</summary>
/// <param name="Kind">Operation or event discriminator</param>
/// <param name="TrackId">Identifier of the associated track</param>
/// <param name="CommentId">Parent or target comment ID when required by the operation</param>
/// <param name="Cursor">Opaque continuation token, or null for no continuation</param>
/// <param name="Sort">Server comment order. Defaults to newest first</param>
public sealed record TrackReadRequest(string Kind, long TrackId, long CommentId = 0, string? Cursor = null, string Sort = "NEWEST")
{
    /// <summary>Validates the detail kind, IDs, pagination cursor and comment sort order</summary>
    /// <returns>True if all required fields meet the protocol constraints</returns>
    public bool IsValid() => TrackId is > 0 and <= 9007199254740991 &&
        (Kind == "comments" ? Sort is "NEWEST" or "OLDEST" or "TIMESTAMP" : Sort == "NEWEST") &&
        (Cursor == null || Cursor.Length is > 0 and <= 2048 && !Cursor.Any(char.IsControl)) &&
        (Kind is "comments" or "sidebar" or "quality" ? CommentId == 0 && (Kind == "comments" || Cursor == null) :
         Kind == "replies" && CommentId is > 0 and <= 9007199254740991);

    /// <summary>Reports the query kind without the pagination cursor</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => $"Track page read ({Kind}; cursor redacted)";
}

/// <summary>GraphQL documents shared by native and browser track reads</summary>
public static class TrackReadQueries
{
    /// <summary>GraphQL query for original upload properties</summary>
    public const string Quality = """
        query PookieTrackQuality($trackUrn: ID!) {
          tracks(urns: [$trackUrn]) {
            urn mediaUpload { codec container bitRate sampleRate channels }
          }
        }
        """;
    /// <summary>GraphQL query for a sorted page of comments and initial replies</summary>
    public const string Comments = """
        query PookieTrackComments($trackUrn: ID!, $options: TrackCommentsOptionsInput) {
          trackComments(trackUrn: $trackUrn, options: $options) {
            comments { urn body createdAt trackTime user { urn username avatarUrl permalinkUrl followersCount tracksCount }
              replies { total comments { urn body createdAt trackTime user { urn username avatarUrl permalinkUrl } }
                pageInfo { hasNextPage endCursor } } }
            pageInfo { endCursor }
          }
        }
        """;
    /// <summary>GraphQL query for one thread's continuation</summary>
    public const string Replies = """
        query PookieTrackReplies($trackUrn: ID!, $commentUrn: ID!, $options: TrackCommentRepliesOptionsInput) {
          trackCommentReplies(trackUrn: $trackUrn, commentUrn: $commentUrn, options: $options) {
            total comments { urn body createdAt trackTime user { urn username avatarUrl permalinkUrl } }
            pageInfo { hasNextPage endCursor }
          }
        }
        """;
    /// <summary>GraphQL query for fans and featured collections</summary>
    public const string Sidebar = """
        query PookieTrackSidebar($trackUrn: ID!) {
          topFans(input: { trackUrn: $trackUrn }) {
            hasArtistOptedOut
            allTime { fans { fan { urn username avatarUrl permalinkUrl } totalPlays } }
          }
          playlists: featuredPlaylists(input: { trackUrn: $trackUrn, filter: PLAYLIST, limit: 4 }) {
            urn title artworkUrl permalinkUrl user { urn username avatarUrl permalinkUrl }
          }
          albums: featuredPlaylists(input: { trackUrn: $trackUrn, filter: ALBUM, limit: 3 }) {
            urn title artworkUrl permalinkUrl user { urn username avatarUrl permalinkUrl }
          }
        }
        """;
}
