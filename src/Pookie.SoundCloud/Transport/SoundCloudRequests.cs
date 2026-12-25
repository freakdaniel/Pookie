using Pookie.Localization;
using System.Text;
using System.Text.Json;

namespace Pookie.SoundCloud;

/// <summary>Builds the same service paths and payloads for HttpClient and the page's fetch adapter.</summary>
internal static class SoundCloudRequests
{
    internal static string LikePath(long userId, long id, bool playlist) =>
        $"/users/{userId}/{(playlist ? "playlist" : "track")}_likes/{id}";

    internal static string RepostPath(long id, bool playlist) =>
        $"/me/{(playlist ? "playlist" : "track")}_reposts/{id}";

    internal static string FollowPath(long artistId) => $"/me/followings/{artistId}";

    internal static byte[] CreatePlaylistBody(PlaylistCreateRequest request) => Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteStartObject("playlist");
            writer.WriteString("title", request.Title); writer.WriteString("sharing", request.Sharing);
            writer.WriteStartArray("tracks"); writer.WriteNumberValue(request.TrackId); writer.WriteEndArray();
            writer.WriteEndObject(); writer.WriteEndObject();
        });

    internal static List<long> ReadPlaylistOrder(JsonElement playlist, JsonElement tracks)
    {
        if (tracks.ValueKind != JsonValueKind.Array || !playlist.TryGetProperty("track_count", out var fullCount) ||
            fullCount.ValueKind != JsonValueKind.Number || !fullCount.TryGetInt32(out var expected) ||
            expected < 0 || tracks.GetArrayLength() != expected)
            throw new SoundCloudException(UiText.Get("playlist.tracks.listUnconfirmed"));
        var ids = new List<long>();
        foreach (var track in tracks.EnumerateArray())
        {
            if (track.ValueKind != JsonValueKind.Object || !track.TryGetProperty("id", out var value) ||
                value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var id) || id is <= 0 or > 9007199254740991)
                throw new SoundCloudException(UiText.Get("playlist.tracks.listUnconfirmed"));
            ids.Add(id);
        }
        return ids;
    }

    internal static byte[] PlaylistEditBody(PlaylistUpdateRequest? update, IEnumerable<long>? ids) => Json(writer =>
    {
        writer.WriteStartObject(); writer.WriteStartObject("playlist");
        if (update != null)
        {
            writer.WriteString("title", update.Title);
            writer.WriteString("description", update.Description);
            writer.WriteString("sharing", update.Sharing);
            if (update.Metadata is { } metadata)
            {
                if (metadata.Permalink != null) writer.WriteString("permalink", metadata.Permalink);
                if (metadata.Genre != null) writer.WriteString("genre", metadata.Genre);
                if (metadata.TagList != null) writer.WriteString("tag_list", metadata.TagList);
                if (metadata.ReleaseDate != null) writer.WriteString("release_date", metadata.ReleaseDate.Length == 0 ? null : metadata.ReleaseDate + "T00:00:00.000Z");
                if (metadata.PlaylistType != null)
                {
                    writer.WriteString("playlist_type", metadata.PlaylistType == "playlist" ? null : metadata.PlaylistType);
                    writer.WriteString("set_type", metadata.PlaylistType == "playlist" ? "playlist" : "album");
                }
                if (metadata.PurchaseUrl != null) writer.WriteString("purchase_url", metadata.PurchaseUrl);
                if (metadata.LabelName != null) writer.WriteString("label_name", metadata.LabelName);
                if (metadata.License != null) writer.WriteString("license", metadata.License);
            }
        }
        if (ids != null)
        {
            writer.WriteStartArray("tracks");
            foreach (var id in ids) writer.WriteNumberValue(id);
            writer.WriteEndArray();
        }
        writer.WriteEndObject(); writer.WriteEndObject();
    });

    internal static byte[] ArtistInsightsBody() => Graph(ArtistInsights.Query, writer =>
    {
        writer.WriteStartObject("windowInput");
        writer.WriteString("timewindow", "ALL_TIME");
        writer.WriteEndObject();
    });

    internal static byte[] TrackBody(TrackReadRequest request, bool includeNullCursor = false) =>
        Graph(request.Kind switch { "comments" => TrackReadQueries.Comments, "replies" => TrackReadQueries.Replies, "quality" => TrackReadQueries.Quality, _ => TrackReadQueries.Sidebar }, writer =>
        {
            writer.WriteString("trackUrn", $"soundcloud:tracks:{request.TrackId}");
            if (request.Kind == "replies") writer.WriteString("commentUrn", $"soundcloud:comments:{request.CommentId}");
            if (request.Kind is "sidebar" or "quality") return;
            writer.WriteStartObject("options"); writer.WriteNumber("first", 30);
            writer.WriteString("sort", request.Kind == "comments" ? request.Sort : "ASCENDING");
            if (request.Kind == "comments") { writer.WriteNumber("repliesFirst", 16); writer.WriteString("repliesSort", "ASCENDING"); }
            if (request.Cursor != null || includeNullCursor) writer.WriteString("after", request.Cursor);
            writer.WriteEndObject();
        });

    internal static byte[] CommentBody(CommentWriteRequest request) =>
        Graph(request.Kind == "create" ? CommentWriteQueries.Create : CommentWriteQueries.Delete, writer =>
        {
            writer.WriteStartObject("input");
            if (request.Kind == "create")
            {
                writer.WriteString("trackUrn", $"soundcloud:tracks:{request.TrackId}"); writer.WriteString("body", request.Body);
                writer.WriteNumber("timestamp", Math.Round(request.Timestamp ?? 0, MidpointRounding.AwayFromZero));
            }
            else writer.WriteString("commentUrn", $"soundcloud:comments:{request.CommentId}");
            writer.WriteEndObject();
        });

    internal static readonly Uri GraphEndpoint = new("https://graph.soundcloud.com/graphql");

    private static byte[] Graph(string query, Action<Utf8JsonWriter> variables) =>
        Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteString("query", query); writer.WriteStartObject("variables");
            variables(writer); writer.WriteEndObject(); writer.WriteEndObject();
        });

    internal static string ChatPath(ChatRequest request) =>
        $"/users/{request.UserId}/conversations" + (request.Kind == "list" ? "" : $"/{request.RecipientId}") +
            (request.Kind == "thread" ? "/messages" : "");

    internal static byte[]? ChatBody(ChatRequest request) =>
        request.Kind == "send" ? Json(writer =>
        { writer.WriteStartObject(); writer.WriteString("contents", request.Body); writer.WriteEndObject(); }) :
            request.Kind == "read" ? Encoding.UTF8.GetBytes("read=true") : null;

    internal static HttpMethod ChatMethod(ChatRequest request) =>
        request.Kind == "send" ? HttpMethod.Post : request.Kind == "read" ? HttpMethod.Put : HttpMethod.Get;

    internal static byte[] Json(Action<Utf8JsonWriter> write)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output)) write(writer);
        return output.ToArray();
    }
}
