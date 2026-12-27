using Pookie.Localization;
using System.Text.Json;

namespace Pookie.SoundCloud;

/// <summary>Parses mixed API collections into library entries</summary>
public static class LibraryData
{
    /// <summary>Reads a mixed library page and its continuation link</summary>
    /// <param name="root">Root JSON element of the response</param>
    /// <returns>Library entries and continuation link</returns>
    public static LibraryPage Parse(JsonElement root)
    {
        var collection = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("collection");
        var items = new List<LibraryItem>();
        foreach (var entry in collection.EnumerateArray())
            if (ParseItem(entry) is { } item) items.Add(item);
        var next = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("next_href", out var href) && href.ValueKind == JsonValueKind.String ? href.GetString() : null;
        return new(items.DistinctBy(item => item.Key).ToArray(), next);
    }
    /// <summary>Converts one recognized library entry, returning null for unsupported data</summary>
    /// <param name="entry">JSON object representing one library entry</param>
    /// <returns>Recognized library entry, or null for unsupported data</returns>
    public static LibraryItem? ParseItem(JsonElement entry)
    {
        if (entry.ValueKind != JsonValueKind.Object) return null;
        var item = entry;
        var kind = Text(entry, "kind");
        foreach (var name in new[] { "context", "origin", "system_playlist", "playlist", "track", "user" })
            if (item.TryGetProperty(name, out var nested) && nested.ValueKind == JsonValueKind.Object &&
                (name != "user" || !item.TryGetProperty("title", out _)))
            {
                item = nested;
                if (name is "system_playlist" or "playlist" or "track" or "user") kind = name.Replace('_', '-');
                break;
            }
        foreach (var name in new[] { "system_playlist", "playlist", "track", "user" })
            if (item.TryGetProperty(name, out var nested) && nested.ValueKind == JsonValueKind.Object &&
                !item.TryGetProperty("title", out _) && !item.TryGetProperty("username", out _))
            { item = nested; kind = name.Replace('_', '-'); break; }
        kind ??= Text(item, "kind");
        if (item.TryGetProperty("username", out _))
        {
            var user = item.Deserialize(SoundCloudJson.Default.SoundCloudUser);
            return user is { Id: > 0 } ? new("user:" + user.Id, user.Username,
                user.FollowersCount is { } followers ? UiText.FollowerCount(followers) : UiText.Get("common.artist"), user.AvatarUrl, User: user) : null;
        }
        if (kind is "playlist" or "system-playlist" || item.TryGetProperty("tracks", out _) || item.TryGetProperty("playlist_type", out _))
        {
            var playlist = ParsePlaylist(item, Text(entry, "context_urn"));
            if (playlist.Id <= 0 && string.IsNullOrEmpty(playlist.Urn)) return null;
            return FromPlaylist(playlist);
        }
        if (item.TryGetProperty("title", out _))
        {
            var track = item.Deserialize(SoundCloudJson.Default.SoundCloudTrack);
            if (track is { Id: > 0 }) return LibraryItem.FromTrack(track);
        }
        return null;
    }

    /// <summary>Parses ordinary or system playlist metadata with optional owner and context hints</summary>
    /// <param name="item">Playlist JSON to decode</param>
    /// <param name="contextUrn">Optional context associated with this playlist</param>
    /// <param name="knownOwner">Owner metadata available outside the response</param>
    /// <returns>Playlist with any available owner and context metadata</returns>
    /// <exception cref="JsonException">The payload is malformed or contains unsupported values</exception>
    public static SoundCloudPlaylist ParsePlaylist(JsonElement item, string? contextUrn = null, SoundCloudUser? knownOwner = null)
    {
        // System playlists put a URN in `id`, unlike numeric ordinary playlists.
        var id = Text(item, "id");
        var urn = Text(item, "urn") ?? (id?.StartsWith("soundcloud:system-playlists:", StringComparison.Ordinal) == true ? id : contextUrn);
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            foreach (var property in item.EnumerateObject())
            {
                if (property.Name == "id" && property.Value.ValueKind == JsonValueKind.String)
                    writer.WriteNumber("id", long.TryParse(id, out var numeric) ? numeric : 0);
                else property.WriteTo(writer);
            }
            if (!item.TryGetProperty("urn", out _) && urn != null) writer.WriteString("urn", urn);
            writer.WriteEndObject();
        }
        var playlist = JsonSerializer.Deserialize(output.ToArray(), SoundCloudJson.Default.SoundCloudPlaylist)
            ?? throw new JsonException("Invalid playlist");
        var owner = playlist.User ?? knownOwner;
        if (owner is { Id: > 0 } && owner.Id == knownOwner?.Id && string.IsNullOrWhiteSpace(owner.AvatarUrl))
            owner = owner with { AvatarUrl = knownOwner.AvatarUrl };
        var tracks = playlist.Tracks ?? [];
        return playlist with { Title = playlist.ShortTitle ?? playlist.Title ?? UiText.Get("collection.label"), Urn = playlist.Urn ?? "", Tracks = tracks, User = owner,
            ArtworkFieldMissing = !item.TryGetProperty("artwork_url", out _),
            TrackPagesComplete = item.TryGetProperty("tracks", out var rows) && rows.ValueKind == JsonValueKind.Array &&
                tracks.Length == playlist.TrackCount && tracks.All(track => track.Id > 0) };
    }

    /// <summary>Builds a library entry with the playlist's identity and display metadata</summary>
    /// <param name="playlist">Playlist to wrap as a library entry</param>
    /// <returns>Library entry representing the playlist</returns>
    public static LibraryItem FromPlaylist(SoundCloudPlaylist playlist) => new(
        "playlist:" + (!string.IsNullOrEmpty(playlist.Urn) ? playlist.Urn : playlist.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)), playlist.Title,
        playlist.ShortDescription ?? playlist.User?.Username ?? (playlist.MadeFor != null ? UiText.Compose($"{UiText.Get("mixes.madeForPrefix")}{playlist.MadeFor.Username}") :
            playlist.PlaylistType?.Contains("STATION", StringComparison.OrdinalIgnoreCase) == true ? UiText.Get("common.station") : UiText.Get("collection.label")),
        playlist.UsesTrackArtwork
            ? playlist.CalculatedArtworkUrl ?? playlist.ArtworkUrl ?? playlist.Tracks?.FirstOrDefault(t => !string.IsNullOrEmpty(t.ArtworkUrl))?.ArtworkUrl
            : NonBlank(playlist.ArtworkUrl) ?? NonBlank(playlist.User?.AvatarUrl) ?? NonBlank(playlist.CalculatedArtworkUrl),
        Playlist: playlist);

    private static string? NonBlank(string? url) => string.IsNullOrWhiteSpace(url) ? null : url;

    private static string? Text(JsonElement item, string name) => item.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

}
