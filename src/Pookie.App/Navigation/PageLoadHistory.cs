namespace Pookie.App;

/// <summary>Tracks pagination progress and retry eligibility for the current page.</summary>
internal sealed class PageLoadHistory
{
    private const int EmptyPageLimit = 3;
    private readonly HashSet<string> loaded = new(StringComparer.Ordinal);
    private int emptyPageStreak;

    internal string? FailedCursor { get; private set; }

    // Older likes can match the filter even after several pages without matches.
    internal bool CanLoad(string cursor, bool filteringLikes) =>
        !HasAttempted(cursor) && (filteringLikes || emptyPageStreak < EmptyPageLimit);

    internal bool HasAttempted(string cursor) => cursor == FailedCursor || loaded.Contains(cursor);

    internal void RecordSuccess(string cursor, bool grew)
    {
        loaded.Add(cursor);
        emptyPageStreak = grew ? 0 : emptyPageStreak + 1;
    }

    internal void RecordFailure(string cursor) => FailedCursor = cursor;

    internal void Resume()
    {
        FailedCursor = null;
        emptyPageStreak = 0;
    }

    internal void Retry(string cursor)
    {
        Resume();
        loaded.Remove(cursor);
    }

    internal void Clear()
    {
        Resume();
        loaded.Clear();
    }
}
