namespace Pookie.SoundCloud;

/// <summary>A track comment with a possibly partial set of replies.</summary>
public sealed record SoundCloudComment
{
    /// <summary>Numeric comment identifier for replies and deletions.</summary>
    public long Id { get; init; }
    /// <summary>Text posted by the author.</summary>
    public string Body { get; init; } = "";
    /// <summary>Publication timestamp as returned by the service.</summary>
    public string? CreatedAt { get; init; }
    /// <summary>Optional position of the comment on the track, in milliseconds.</summary>
    public double? Timestamp { get; init; }
    /// <summary>Author profile when included in the response.</summary>
    public SoundCloudUser? User { get; init; }
    /// <summary>Loaded replies, which may be only a preview of the thread.</summary>
    public SoundCloudComment[] Replies { get; init; } = [];
    /// <summary>Total reply count reported for the thread.</summary>
    public int ReplyCount { get; init; }
    /// <summary>Continuation for the next reply page, or null when exhausted.</summary>
    public string? RepliesCursor { get; init; }
}

/// <summary>Page of top-level track comments.</summary>
/// <param name="Comments">Comments returned in this page.</param>
/// <param name="NextHref">Continuation link or cursor, or null at the end.</param>
public sealed record TrackCommentPage(SoundCloudComment[] Comments, string? NextHref);
/// <summary>Replies to one parent comment.</summary>
/// <param name="Comments">Comments returned in this page.</param>
/// <param name="Total">Total number of replies reported for the thread.</param>
/// <param name="Cursor">Opaque continuation token, or null for no continuation.</param>
public sealed record TrackReplyPage(SoundCloudComment[] Comments, int Total, string? Cursor);
/// <summary>Listener and reported plays for the selected track.</summary>
/// <param name="User">Associated profile when available.</param>
/// <param name="Plays">Number of plays attributed to the listener.</param>
public sealed record TrackFan(SoundCloudUser User, long Plays);
/// <summary>Track detail previews and availability information.</summary>
/// <param name="Fans">Featured listeners.</param>
/// <param name="Playlists">Featured playlists containing the track.</param>
/// <param name="Albums">Featured releases containing the track.</param>
/// <param name="FansHidden">Whether the artist has hidden top listeners.</param>
/// <param name="HasMorePlaylists">Whether additional playlist results are available.</param>
public sealed record TrackSidebar(TrackFan[] Fans, LibraryItem[] Playlists, LibraryItem[] Albums, bool FansHidden = false, bool HasMorePlaylists = false);
