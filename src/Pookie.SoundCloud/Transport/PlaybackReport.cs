using Pookie.Localization;
using System.Text.Json;

namespace Pookie.SoundCloud;

internal sealed record PlaybackReport(long TrackId, long Owner, double Length, string? Authorization)
{
    /// <summary>Reports the track without its playback authorization</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => $"Playback report ({TrackId})";

    internal sealed record NativeContext(long UserId, string PlaybackSession, WebSession Account, TimeProvider Clock);

    internal static byte[] History(long trackId, string? contextUrn) =>
        SoundCloudRequests.Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteString("track_urn", $"soundcloud:tracks:{trackId}");
            if (contextUrn != null) writer.WriteString("context_urn", contextUrn);
            writer.WriteEndObject();
        });

    internal static PlaybackReport FromTrack(JsonElement track, long trackId)
    {
        if (!track.TryGetProperty("id", out var id) || !id.TryGetInt64(out var actual) || actual != trackId ||
            !track.TryGetProperty("duration", out var duration) || !duration.TryGetDouble(out var length) || length <= 0 || !double.IsFinite(length))
            throw new SoundCloudException(UiText.Get("soundcloud.history.playUnconfirmed"));
        if (track.TryGetProperty("full_duration", out var fullDuration) && fullDuration.ValueKind == JsonValueKind.Number &&
            fullDuration.TryGetDouble(out var fullLength) && double.IsFinite(fullLength) && fullLength >= length) length = fullLength;
        var owner = track.TryGetProperty("user_id", out var ownerValue) && ownerValue.TryGetInt64(out var ownerId) ? ownerId :
            track.TryGetProperty("user", out var user) && user.TryGetProperty("id", out ownerValue) && ownerValue.TryGetInt64(out ownerId) ? ownerId : 0;
        if (owner is <= 0 or > 9007199254740991) throw new SoundCloudException(UiText.Get("soundcloud.history.playUnconfirmed"));
        var token = track.TryGetProperty("track_authorization", out var authorization) && authorization.ValueKind == JsonValueKind.String
            ? authorization.GetString() : null;
        return new(trackId, owner, length, token);
    }

    // WebView fills the live user, page URL, timestamps and session fields immediately before sending.
    internal byte[] Event(string? contextUrn, NativeContext? session = null)
    {
        var trackUrn = $"soundcloud:tracks:{TrackId}";
        return SoundCloudRequests.Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteStartArray("events"); writer.WriteStartObject();
            writer.WriteString("event", "audio"); writer.WriteString("version", "v1.27.47"); writer.WriteStartObject("payload");
            writer.WriteString("action", "play"); writer.WriteString("source", "pookie"); writer.WriteString("player_type", "native");
            writer.WriteString("track", trackUrn); writer.WriteString("track_owner", $"soundcloud:users:{Owner}");
            if (contextUrn?.StartsWith("soundcloud:playlists:", StringComparison.Ordinal) == true) writer.WriteString("in_playlist", contextUrn);
            writer.WriteNumber("track_length", Length);
            if (Authorization != null) writer.WriteString("track_authorization", Authorization);
            writer.WriteNumber("playhead_position", 0);
            writer.WriteNumber("client_id", 46941);
            if (session != null)
            {
                writer.WriteString("user", $"soundcloud:users:{session.UserId}");
                writer.WriteString("anonymous_id", session.PlaybackSession); writer.WriteString("session_id", session.PlaybackSession);
                writer.WriteString("url", "https://soundcloud.com/");
                writer.WriteNumber("ts", session.Clock.GetUtcNow().ToUnixTimeMilliseconds());
                if (session.Account.AppVersion != null) writer.WriteString("app_version", session.Account.AppVersion);
            }
            writer.WriteEndObject(); writer.WriteEndObject(); writer.WriteEndArray();
            if (session != null)
            {
                writer.WriteString("sent_at", session.Clock.GetUtcNow());
                writer.WriteString("auth_token", session.Account.AccessToken);
            }
            writer.WriteEndObject();
        });
    }
}
