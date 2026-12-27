namespace Pookie.SoundCloud;

/// <summary>Identifies browser writes that must not be replayed after cancellation</summary>
public static class BrowserOperationPolicy
{
    /// <summary>Operations that always require worker teardown on cancellation. Chat also depends on the message kind</summary>
    public const string WriteOperations = "studio-upload like repost follow playlist-add playlist-create playlist-edit playlist-like playlist-repost comment-write play-history play-event";
    private static readonly HashSet<string> writes = WriteOperations.Split(' ').ToHashSet(StringComparer.Ordinal);
    /// <summary>Tests whether cancelling this operation requires retiring its worker, including chat writes</summary>
    /// <param name="command">Browser request to process</param>
    /// <returns>True if cancellation requires retiring the browser worker</returns>
    public static bool IsWrite(BrowserRequestCommand command) => command.Chat?.IsWrite == true ||
        writes.Contains(command.Operation);
}
