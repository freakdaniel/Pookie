namespace Pookie.SoundCloud;

/// <summary>All-time engagement received by the signed-in artist, independent of track pagination.</summary>
/// <param name="Plays">SoundCloud plays.</param>
/// <param name="Reposts">Reposts of this artist's tracks.</param>
/// <param name="Likes">Likes received.</param>
/// <param name="Comments">Comments received.</param>
public sealed record ArtistInsights(long Plays, long Reposts, long Likes, long Comments)
{
    /// <summary>Read-only document shared by the HTTP and browser adapters.</summary>
    public const string Query = """
        query ArtistToolbarInsights($windowInput: TimeWindowInput!) {
          totalsByWindow(windowInput: $windowInput) { plays reposts likes comments }
        }
        """;
}
