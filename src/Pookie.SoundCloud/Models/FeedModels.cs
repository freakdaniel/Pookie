namespace Pookie.SoundCloud;

/// <summary>One stream activity paired with its displayed item.</summary>
/// <param name="Key">Stable identity used to reconcile displayed entries.</param>
/// <param name="Item">Library item represented by this entry.</param>
/// <param name="Actor">Account responsible for the activity, when known.</param>
/// <param name="Type">Activity kind returned by the stream.</param>
/// <param name="CreatedAt">Original creation timestamp.</param>
public sealed record FeedEntry(string Key, LibraryItem Item, SoundCloudUser? Actor, string Type, string? CreatedAt)
{
    /// <summary>True when the activity type describes a repost.</summary>
    public bool IsRepost => Type.Contains("repost", StringComparison.OrdinalIgnoreCase);
}
/// <summary>Ordered activities returned by the stream endpoint.</summary>
/// <param name="Entries">Activities in feed order.</param>
/// <param name="NextHref">Continuation link or cursor, or null at the end.</param>
public sealed record FeedPage(FeedEntry[] Entries, string? NextHref);
