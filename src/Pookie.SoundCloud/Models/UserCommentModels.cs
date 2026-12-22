namespace Pookie.SoundCloud;

/// <summary>Comment paired with its source track when accessible.</summary>
/// <param name="Comment">Comment shown on the profile.</param>
/// <param name="Track">Associated track metadata.</param>
public sealed record UserComment(SoundCloudComment Comment, SoundCloudTrack? Track);
/// <summary>Profile comments with pagination information.</summary>
/// <param name="Comments">Comments returned in this page.</param>
/// <param name="NextHref">Continuation link or cursor, or null at the end.</param>
public sealed record UserCommentPage(UserComment[] Comments, string? NextHref);
