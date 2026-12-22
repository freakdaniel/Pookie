using Pookie.Logging;
using Pookie.SoundCloud;

namespace Pookie.App.Browser;

/// <summary>Local HTTP diagnostics. Only fixed route names may enter the log.</summary>
internal static class NativeRequestLog
{
    internal static void Attempt(SoundCloudHttpObservation message)
    {
        // The handoff has a separate recovery event and is not another HTTP attempt.
        if (message.BrowserRecovery) return;
        AppLog.For("Pookie.Http.Request").Debug(
            "operation_id={OperationId} transport=native route={Route} method={Method} http_status={Status} duration_ms={Duration} outcome={Outcome}",
            message.OperationId, Route(message.Path), message.Method, message.Status, message.DurationMs, message.Outcome);
    }

    internal static void Recovery(SoundCloudRecoveryObservation message) =>
        AppLog.For("Pookie.Http.Recovery").Debug(
            "operation_id={OperationId} route={Route} method={Method} stage={Stage} elapsed_ms={Elapsed}",
            message.OperationId, Route(message.Path), message.Method, message.Stage, message.ElapsedMs);

    internal static string Route(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries) switch
    {
        ["me"] => "me",
        ["me", "play-history"] => "play-history",
        ["me", "play-history", "tracks"] => "history-tracks",
        ["me", "play-history", "contexts"] => "history-contexts",
        ["me", "library", "stations"] => "stations",
        ["me", "library", ..] => "library",
        ["me", "track_likes", "ids"] => "liked-ids",
        ["me", "track_reposts", "ids"] => "reposted-ids",
        ["me", "playlist_likes", ..] => "playlist-likes",
        ["me", "playlist_reposts", ..] => "playlist-reposts",
        ["me", "track_reposts", ..] => "reposts",
        ["users", _, "conversations"] => "chat-list",
        ["users", _, "conversations", _, "messages"] => "chat-thread",
        ["users", _, "conversations", _] => "chat-action",
        ["users", _, "likes" or "track_likes", ..] => "likes",
        ["users", _, "followings", ..] or ["me", "followings", ..] => "following",
        ["users", ..] => "users",
        ["tracks", _, "related"] => "related",
        ["tracks", ..] => "tracks",
        ["playlists", ..] => "playlists",
        ["system-playlists", ..] => "system-playlists",
        ["search", ..] => "search",
        ["stream", ..] => "feed",
        ["mixed-selections"] => "discover",
        ["resolve"] => "resolve",
        ["graphql"] => "graphql",
        ["media", ..] => "media",
        _ => "other"
    };
}
