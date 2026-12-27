using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pookie.SoundCloud;

/// <summary>One native request with the payload selected by its operation</summary>
/// <param name="Id">Lowercase 32-digit hexadecimal correlation ID</param>
/// <param name="Operation">Selects which payload and validation rules apply</param>
/// <param name="UserId">Account acting on the resource</param>
/// <param name="TrackId">Identifier of the associated track</param>
/// <param name="Liked">Desired like state</param>
/// <param name="Url">API address for a validated read request</param>
/// <param name="Audio">Playback payload for audio messages</param>
/// <param name="Detail">Payload for track detail reads</param>
/// <param name="Reposted">Desired repost state</param>
/// <param name="ArtistId">Artist targeted by a follow operation</param>
/// <param name="Following">Desired follow state</param>
/// <param name="PlaylistId">Numeric identifier of the target playlist</param>
/// <param name="Comment">Comment mutation payload</param>
/// <param name="ContextUrn">Optional playback context for listening history</param>
/// <param name="Chat">Conversation request</param>
/// <param name="Session">Updated account snapshot for a session update</param>
/// <param name="Playlist">Playlist creation payload</param>
public sealed record BrowserRequestCommand(string Id, string Operation, long UserId = 0, long TrackId = 0, bool Liked = false, string? Url = null, BrowserAudioCommand? Audio = null, TrackReadRequest? Detail = null, bool Reposted = false, long ArtistId = 0, bool Following = false, long PlaylistId = 0, CommentWriteRequest? Comment = null, string? ContextUrn = null, ChatRequest? Chat = null, WebSession? Session = null, PlaylistCreateRequest? Playlist = null)
{
    /// <summary>Maximum serialized command length in UTF-16 code units, including a Base64 playlist cover</summary>
    public const int MaxLength = 2097152;
    /// <summary>Payload reserved for playlist edits, including cover uploads</summary>
    public PlaylistEditRequest? Edit { get; init; }

    /// <summary>Payload reserved for the signed-in upload form</summary>
    public StudioUploadRequest? Studio { get; init; }

    /// <summary>Checks the request ID and the typed payload before building a browser instruction</summary>
    /// <returns>True if all required fields meet the protocol constraints</returns>
    public bool IsValid()
    {
        if (Id is not { Length: 32 } || !Id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')) return false;
        if (Studio != null && Operation != "studio-upload" || Edit != null && Operation != "playlist-edit" || Playlist != null && Operation != "playlist-create" ||
            Session != null && Operation != "session-update" || Chat != null && Operation != "chat" ||
            Comment != null && Operation != "comment-write" || Detail != null && Operation != "track-read" ||
            Audio != null && Operation != "audio" || Url != null && Operation != "api-get" ||
            ContextUrn != null && Operation is not ("play-history" or "play-event")) return false;

        var noIds = UserId == 0 && TrackId == 0 && ArtistId == 0 && PlaylistId == 0;
        return Operation switch
        {
            "me" or "liked-ids" or "cancel" => true,
            "playlist-edit" => noIds && Edit?.IsValid() == true,
            "playlist-create" => noIds && Playlist?.IsValid() == true,
            "session-update" => noIds && Session?.IsValid() == true,
            "chat" => noIds && Chat?.IsValid() == true,
            "comment-write" => noIds && Comment?.IsValid() == true,
            "studio-upload" => IsId(UserId) && TrackId == 0 && ArtistId == 0 && PlaylistId == 0 && Studio?.IsValid() == true,
            "artist-insights" => noIds,
            "track-read" => Detail?.IsValid() == true,
            "audio" => Audio?.IsValid() == true,
            "api-get" => IsReadUrl(Url),
            "like" => IsId(UserId) && IsId(TrackId),
            "repost" => UserId == 0 && IsId(TrackId),
            "play-history" or "play-event" => UserId == 0 && ArtistId == 0 && PlaylistId == 0 && IsId(TrackId) && IsHistoryContextUrn(ContextUrn),
            "playlist-like" => IsId(UserId) && IsId(PlaylistId) && TrackId == 0,
            "playlist-repost" => UserId == 0 && TrackId == 0 && IsId(PlaylistId),
            "follow" or "follow-signature" => IsId(UserId) && IsId(ArtistId) && ArtistId != UserId &&
                TrackId == 0 && (Operation == "follow" || PlaylistId == 0),
            "playlist-add" => IsId(UserId) && IsId(PlaylistId) && IsId(TrackId),
            _ => false
        };

        static bool IsId(long id) => id is > 0 and <= 9007199254740991;
    }

    /// <summary>Accepts an omitted context or a supported playlist, system playlist or user URN</summary>
    /// <param name="value">Playback context URN to validate</param>
    /// <returns>True for a supported history context</returns>
    public static bool IsHistoryContextUrn(string? value)
    {
        if (value == null) return true;
        if (value.Length is 0 or > 2048) return false;
        if (value.StartsWith("soundcloud:system-playlists:", StringComparison.Ordinal))
            return value.Length > "soundcloud:system-playlists:".Length && value.All(c => char.IsAsciiLetterOrDigit(c) || c is ':' or '_' or '-');
        var prefix = value.StartsWith("soundcloud:playlists:", StringComparison.Ordinal) ? "soundcloud:playlists:" : "soundcloud:users:";
        return value.StartsWith(prefix, StringComparison.Ordinal) &&
            long.TryParse(value.AsSpan(prefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) &&
            id is > 0 and <= 9007199254740991;
    }

    /// <summary>Checks the origin and endpoint against the browser's read-only API routes</summary>
    /// <param name="value">Candidate API address</param>
    /// <returns>True for an allowed read endpoint</returns>
    public static bool IsReadUrl(string? value)
    {
        if (value is not { Length: > 0 and <= 8192 } || !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            !SoundCloudWebClient.IsApiUri(uri) || uri.Fragment != "") return false;
        var path = uri.AbsolutePath;
        return path is "/mixed-selections" or "/me" or "/me/track_likes/ids" or "/me/track_reposts/ids" or "/me/playlist_likes/ids" or "/me/playlist_reposts/ids" or "/search" or "/search/tracks" or "/search/users" or "/search/albums" or "/search/playlists" or "/search/playlists_without_albums" or "/stream" or "/resolve" or "/tracks" or "/me/library/all" or "/me/library/stations" or "/me/play-history/contexts" or "/me/play-history/tracks" ||
            path.StartsWith("/media/", StringComparison.Ordinal) ||
            System.Text.RegularExpressions.Regex.IsMatch(path, @"^/users/soundcloud(%3[Aa]|:)users(%3[Aa]|:)[1-9][0-9]*/web-profiles$") ||
            System.Text.RegularExpressions.Regex.IsMatch(path, @"^/system-playlists/soundcloud(%3A|:)system-playlists(%3A|:)[A-Za-z0-9%:_-]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(path, @"^/((tracks|playlists)/[1-9][0-9]*|tracks/[1-9][0-9]*/(comments|related|reposters|albums|playlists_without_albums)|users/[1-9][0-9]*(/(likes|followings|followings/ids|followers|tracks|playlists|playlists_without_albums|albums|comments))?|stream/users/[1-9][0-9]*(/reposts)?)$");
    }
    /// <summary>Reports the operation name without the request URL or session</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => $"Browser command ({Operation}; URL and session redacted)";

}

/// <summary>Control message for a single browser playback instance</summary>
/// <param name="Action">Start, stop, pause, volume change or seek</param>
/// <param name="PlaybackId">Stable identifier for one playback instance</param>
/// <param name="Source">Manifest URL supplied only on start</param>
/// <param name="Authorization">Per-stream authorization supplied only when starting playback</param>
/// <param name="Position">Playback offset in seconds</param>
/// <param name="Volume">Requested output percentage from 0 to 200</param>
/// <param name="Paused">Whether playback should remain paused</param>
/// <param name="NormalizationGainDb">Fixed track correction in decibels</param>
/// <param name="PageUrl">Optional website context supplied only on start</param>
public sealed record BrowserAudioCommand(string Action, string PlaybackId, string? Source = null, string? Authorization = null,
    double Position = 0, double Volume = 70, bool Paused = false, double NormalizationGainDb = 0, string? PageUrl = null)
{
    /// <summary>Validates the playback identifier, control ranges and start-only source fields</summary>
    /// <returns>True if all required fields meet the protocol constraints</returns>
    public bool IsValid() => (PageUrl == null || Action == "start" && PageUrl.Length <= 8192 && Uri.TryCreate(PageUrl, UriKind.Absolute, out var page) &&
        page.GetLeftPart(UriPartial.Authority) == "https://soundcloud.com" && page.UserInfo == "" && page.Query == "" && page.Fragment == "") &&
        Guid.TryParseExact(PlaybackId, "N", out _) && double.IsFinite(Position) && Position is >= 0 and <= 86400 &&
        double.IsFinite(Volume) && Volume is >= 0 and <= 200 && double.IsFinite(NormalizationGainDb) && NormalizationGainDb is >= -24 and <= 6 && (Action == "start"
        ? Source is { Length: > 0 and <= 8192 } && Uri.TryCreate(Source, UriKind.Absolute, out var uri) &&
          SoundCloudWebClient.IsMediaUri(uri) && uri.Fragment == "" && Authorization is { Length: > 0 and <= 16384 } &&
          !Authorization.Any(c => c < 32 || c == 127)
        : Source == null && Authorization == null && Action is "stop" or "pause" or "volume" or "seek");
    /// <summary>Reports the playback action without the source URL or authorization</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => $"Browser audio ({Action}; source and authorization redacted)";
}

/// <summary>Browser playback snapshot including bounded error diagnostics</summary>
/// <param name="Position">Playback offset in seconds</param>
/// <param name="Duration">Recording length in seconds</param>
/// <param name="Playing">Whether playback is advancing</param>
/// <param name="Buffering">Whether playback is waiting for media</param>
/// <param name="Ended">Whether the browser media element reached the end</param>
/// <param name="Error">Bounded playback failure category</param>
/// <param name="Stage">Current processing stage</param>
/// <param name="MediaError">Numeric media element error code</param>
/// <param name="ReadyState">Media element readiness code</param>
/// <param name="NetworkState">Media element network state</param>
public sealed record BrowserAudioState(double Position, double Duration, bool Playing, bool Buffering, bool Ended, string? Error = null, string? Stage = null,
    int MediaError = 0, int ReadyState = 0, int NetworkState = 0)
{
    /// <summary>Start of the available interval in track seconds. It can move forward after a seek</summary>
    public double BufferedStart { get; init; }
    /// <summary>End of the available interval in track seconds</summary>
    public double BufferedEnd { get; init; }
    /// <summary>Applied track correction in decibels, or null when unavailable</summary>
    public double? NormalizationGainDb { get; init; }
    /// <summary>HTTP status of the license exchange, or zero before a response</summary>
    public int LicenseHttpStatus { get; init; }
    /// <summary>Message category reported by the browser's media session</summary>
    public string? LicenseMessageType { get; init; }
    /// <summary>Standard media module error name when available</summary>
    public string? CdmError { get; init; }
    /// <summary>Bounded failure category without the server response body</summary>
    public string? LicenseFailure { get; init; }
    /// <summary>Checks the timeline, buffer bounds and permitted diagnostic values</summary>
    /// <returns>True if all required fields meet the protocol constraints</returns>
    public bool IsValid() => double.IsFinite(Position) && Position is >= 0 and <= 86400 &&
        double.IsFinite(Duration) && Duration is >= 0 and <= 86400 &&
        double.IsFinite(BufferedStart) && double.IsFinite(BufferedEnd) &&
        BufferedStart >= 0 && BufferedEnd >= BufferedStart && BufferedEnd <= Duration &&
        (NormalizationGainDb == null || double.IsFinite(NormalizationGainDb.Value) && NormalizationGainDb is >= -24 and <= 6) &&
        LicenseHttpStatus is >= 0 and <= 599 &&
        (LicenseMessageType == null || LicenseMessageType is "license-request" or "license-renewal" or "individualization-request" or "license-release") &&
        (CdmError == null || CdmError is "NotSupportedError" or "InvalidStateError" or "InvalidAccessError" or "QuotaExceededError" or "TypeError" or "OperationError" or "NotAllowedError") &&
        (LicenseFailure == null || LicenseFailure is "client-validation" or "authorization" or "protection" or "unknown") &&
        (Error == null || Error is "unsupported" or "network" or "playlist" or "decode" or "license" or "expired" or "autoplay" or "closed") &&
        (Stage == null || Stage is "manifest" or "initialization" or "eme" or "license" or "source" or "buffer" or "segment" or "play" or "ready") &&
        MediaError is >= 0 and <= 4 && ReadyState is >= 0 and <= 4 && NetworkState is >= 0 and <= 3;
}

/// <summary>Request diagnostics restricted to bounded metadata without URLs or bodies</summary>
/// <param name="Stage">Current processing stage</param>
/// <param name="Method">HTTP method</param>
/// <param name="FetchNumber">Sequence number within the command</param>
/// <param name="Attempt">Attempt number within this fetch</param>
/// <param name="Generation">Verification generation observed by the browser</param>
/// <param name="ChallengeActive">Whether a website check is pending</param>
/// <param name="HasProtection">Whether the website session is available</param>
/// <param name="Reason">Bounded diagnostic reason code</param>
public sealed record BrowserRequestTrace(string Stage, string Method, int FetchNumber, int Attempt,
    int Generation, bool ChallengeActive, bool HasProtection, string Reason = "none")
{
    /// <summary>Checks the finite set of trace stages, methods, attempt counts and reasons</summary>
    /// <returns>True if all required fields meet the protocol constraints</returns>
    public bool IsValid() => Stage is "wait-ready" or "wait-check" or "send" or "response" or "retry" or "fetch-error" &&
        Method is "GET" or "POST" or "PUT" or "DELETE" or "PATCH" &&
        FetchNumber is > 0 and <= 1000000 && Attempt is >= 0 and <= 2 && Generation is >= 0 and <= 1000000 &&
        Reason is "none" or "challenge-response" or "challenge-fetch-error";
}

/// <summary>A browser message correlated with a native command or a session event</summary>
/// <param name="Kind">Operation or event discriminator</param>
/// <param name="RequestId">Correlation ID for command-specific events</param>
/// <param name="Status">HTTP status, or zero when no response is available</param>
/// <param name="Interactive">Whether user interaction is requested</param>
/// <param name="User">Associated profile when available</param>
/// <param name="ChallengeType">Reported website check category</param>
/// <param name="Ids">Batch of track identifiers</param>
/// <param name="DataDomeClientId">Browser-managed session update, when present</param>
/// <param name="Chunk">One part of the serialized JSON response</param>
/// <param name="ChunkIndex">Zero-based sequence number for reassembly</param>
/// <param name="Audio">Playback payload for audio messages</param>
public sealed record BrowserRequestEvent(string Kind, string RequestId = "", int Status = 0, bool Interactive = false,
    SoundCloudUser? User = null, string? ChallengeType = null, long[]? Ids = null, string? DataDomeClientId = null, string? Chunk = null, int ChunkIndex = 0, BrowserAudioState? Audio = null)
{
    /// <summary>Bounded diagnostic fields for request-trace events</summary>
    public BrowserRequestTrace? Trace { get; init; }
    /// <summary>Complete response assembled by the host. Excluded from wire serialization</summary>
    [JsonIgnore] public string? Json { get; init; }
    /// <summary>Refreshed session for the verified user on a paired completion event</summary>
    public WebSession? Session { get; init; }
    /// <summary>Indicates that profile recovery rejected the session on a 401 completion</summary>
    public bool SessionRejected { get; init; }
    /// <summary>Reports the event kind and HTTP status without session data</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => $"Browser event ({Kind}, HTTP {Status}; session redacted)";
}

/// <summary>Validates browser events before delivery to the native host</summary>
public static class BrowserRequestProtocol
{
    /// <summary>Checks message size, origin, optional pairing and event fields. Invalid events return null</summary>
    /// <param name="raw">Serialized browser message</param>
    /// <param name="source">Source address reported by the browser</param>
    /// <param name="origin">Trusted origin of the browser page</param>
    /// <param name="pairing">Optional identifier for the current channel</param>
    /// <returns>Validated browser event, or null for an invalid message</returns>
    public static BrowserRequestEvent? Parse(string raw, string? source, string origin, string? pairing = null)
    {
        if (raw.Length > 10000 || !Uri.TryCreate(source, UriKind.Absolute, out var uri) || uri.UserInfo != "" ||
            uri.GetLeftPart(UriPartial.Authority) != origin) return null;
        try
        {
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;
            if (root.GetProperty("id").GetString() != "pookie:web-api" || root.GetProperty("version").GetInt32() != 1) return null;
            if (pairing != null)
            {
                var value = root.GetProperty("pookie_pairing").GetString();
                if (value == null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(value), Encoding.UTF8.GetBytes(pairing))) return null;
            }
            var message = root.GetProperty("data").Deserialize(SoundCloudJson.Default.BrowserRequestEvent);
            if (message == null || message.Status is < 0 or > 599) return null;
            if (message.SessionRejected && (string.IsNullOrEmpty(pairing) || message.Kind != "complete" || message.Status != 401 || message.Session != null || message.Audio != null)) return null;
            if (message.Session is { } session && (string.IsNullOrEmpty(pairing) || message.Kind != "complete" || message.Audio != null ||
                message.User is not { Id: > 0 } user || session.VerifiedUserId != user.Id || session.DataDomeClientId != null || !session.IsValid())) return null;
            if (message.ChallengeType != null && message.ChallengeType is not ("device_check" or "device_check_invisible_mode" or "block" or "hard_block" or "unknown")) return null;
            if (message.Kind == "protection-session" && !WebSession.IsDataDomeClientId(message.DataDomeClientId)) return null;
            if (message.Kind != "protection-session" && message.DataDomeClientId != null) return null;
            if (message.Kind == "pass-ignored" && message.ChallengeType != "hard_block") return null;
            if (message.Kind == "blocked" && (message.ChallengeType != "hard_block" || !message.Interactive)) return null;
            var snapshot = message.Kind is "snapshot-chunk" or "snapshot-end";
            if (snapshot && (string.IsNullOrEmpty(pairing) || !Guid.TryParseExact(message.RequestId, "N", out _) ||
                message.Status != 0 || message.User != null || message.Ids != null || message.Interactive || message.ChallengeType != null)) return null;
            if (message.Kind is "complete" or "ids" or "json-chunk" or "audio-state" && !Guid.TryParseExact(message.RequestId, "N", out _)) return null;
            if (message.Kind == "request-trace" && (!Guid.TryParseExact(message.RequestId, "N", out _) || message.Trace?.IsValid() != true)) return null;
            if (message.Kind != "request-trace" && message.Trace != null) return null;
            if (message.Audio != null && (message.Kind is not ("audio-state" or "complete") || !message.Audio.IsValid())) return null;
            if (message.Kind == "audio-state" && message.Audio == null) return null;
            if ((snapshot || message.Kind == "json-chunk") && (message.Chunk is not { Length: > 0 and <= 1024 } || message.ChunkIndex is < 0 or >= 4096)) return null;
            if (!snapshot && message.Kind != "json-chunk" && message.Chunk != null) return null;
            if (message.Ids is { } ids && (ids.Length > 200 || ids.Any(id => id is <= 0 or > 9007199254740991))) return null;
            return snapshot || message.Kind is "ready" or "complete" or "ids" or "json-chunk" or "audio-state" or "checking" or "blocked" or "passed" or "challenge-error" or "protection-session" or "request-trace" or "pass-ignored" ? message : null;
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return null; }
    }
}
