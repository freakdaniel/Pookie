namespace Pookie.SoundCloud;

/// <summary>Classifies writes consistently across embedded and child browser workers.</summary>
public static class BrowserOperationPolicy
{
    /// <summary>Operations that always require worker teardown on cancellation. Chat also depends on the message kind.</summary>
    public const string WriteOperations = "like repost follow playlist-add playlist-create playlist-edit playlist-like playlist-repost comment-write play-history play-event";
    private static readonly HashSet<string> writes = WriteOperations.Split(' ').ToHashSet(StringComparer.Ordinal);
    /// <summary>Tests whether cancelling this operation requires retiring its worker, including chat writes.</summary>
    public static bool IsWrite(BrowserRequestCommand command) => command.Chat?.IsWrite == true ||
        writes.Contains(command.Operation);
}
