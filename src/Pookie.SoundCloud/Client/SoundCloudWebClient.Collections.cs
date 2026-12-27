using Pookie.Localization;
using System.Text.Json;

namespace Pookie.SoundCloud;

public sealed partial class SoundCloudWebClient
{
    private static void AddCollectionIds(JsonElement rows, HashSet<long> ids)
    {
        foreach (var row in rows.EnumerateArray())
        {
            var id = row.ValueKind switch
            {
                JsonValueKind.Number when row.TryGetInt64(out var number) => number,
                JsonValueKind.String when long.TryParse(row.GetString(), out var parsed) => parsed,
                _ => 0
            };
            if (id is > 0 and <= 9007199254740991) ids.Add(id);
        }
    }

    /// <summary>Creates a playlist and verifies its owner, title, visibility and initial track</summary>
    /// <exception cref="PlaylistCreationUnconfirmedException">Creation succeeded but confirmation failed</exception>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="title">Display name of the new playlist</param>
    /// <param name="sharing">Visibility of the new playlist</param>
    /// <param name="trackId">Identifier of the target track</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Newly created playlist</returns>
    /// <exception cref="ArgumentException">The owner, track, title or sharing mode is invalid</exception>
    /// <exception cref="SoundCloudException">Authorization is missing or playlist creation could not be confirmed</exception>
    public async Task<SoundCloudPlaylist> CreatePlaylistAsync(long userId, string title, string sharing, long trackId, CancellationToken token = default)
    {
        var request = new PlaylistCreateRequest(userId, trackId, title.Trim(), sharing);
        if (!request.IsValid()) throw new ArgumentException(UiText.Get("playlist.edit.titleLength"));
        if (Session?.IsValid() != true || BrowserTransport == null) throw new SoundCloudException(UiText.Get("auth.required.createPlaylist"));
        using var document = await BrowserTransport.CreatePlaylistAsync(request, token);
        if (!request.Confirms(document.RootElement)) throw new SoundCloudException(UiText.Get("soundcloud.playlist.createUnconfirmed"));
        return document.RootElement.Deserialize(SoundCloudJson.Default.SoundCloudPlaylist)!;
    }

    /// <summary>Enumerates the user's playlists across pages, excluding albums and duplicate IDs</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <param name="includeTracks">Whether to load track membership</param>
    /// <returns>Playlists owned by the account</returns>
    /// <exception cref="SoundCloudException">Authorization is missing or a playlist page is invalid</exception>
    /// <exception cref="ArgumentOutOfRangeException">The account identifier is outside the range 1 to 9,007,199,254,740,991</exception>
    public async Task<LibraryItem[]> GetOwnedPlaylistsAsync(long userId, CancellationToken token = default, bool includeTracks = false)
    {
        ValidateDetailTrackId(userId);
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.addTrack"));

        var items = new List<LibraryItem>();
        var path = $"/users/{userId}/playlists";
        Uri? target = Api(path.TrimStart('/') + "?limit=50&linked_partitioning=1&show_tracks=" + (includeTracks ? "true" : "false"));
        var seen = new HashSet<string>();
        while (target != null)
        {
            if (seen.Count >= 1000 || !BrowserRequestCommand.IsReadUrl(target.AbsoluteUri) || target.AbsolutePath != path || !seen.Add(target.AbsoluteUri))
                throw new SoundCloudException(UiText.Get("playlist.page.invalidUrl"));
            var read = target;
            if (includeTracks)
            {
                var query = target.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                    .Where(part => !part.StartsWith("show_tracks=", StringComparison.OrdinalIgnoreCase));
                read = new UriBuilder(target) { Query = string.Join('&', query.Append("show_tracks=true")) }.Uri;
            }
            using var document = await GetJsonAsync(read, token);
            var page = LibraryData.Parse(document.RootElement);
            items.AddRange(page.Items.Where(item => item.Playlist is { Id: > 0 } playlist && playlist.User?.Id == userId && !item.IsAlbum));
            target = page.NextHref == null ? null : Uri.TryCreate(page.NextHref, UriKind.Absolute, out var next) ? next :
                throw new SoundCloudException(UiText.Get("playlist.page.invalidUrl"));
        }
        return items.DistinctBy(item => item.Playlist!.Id).ToArray();
    }

    /// <summary>Resolves owned playlists, fetching missing track IDs when a preview cannot establish membership</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="trackId">Identifier of the target track</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Owned playlists with membership information for the track</returns>
    /// <exception cref="OperationCanceledException">Cancellation was requested</exception>
    /// <exception cref="ArgumentOutOfRangeException">The track identifier is outside the range 1 to 9,007,199,254,740,991</exception>
    public async Task<LibraryItem[]> GetPlaylistChoicesForTrackAsync(long userId, long trackId, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        ValidateDetailTrackId(trackId);
        var items = await GetOwnedPlaylistsAsync(userId, token, includeTracks: true);
        // A match in a partial preview is conclusive. Absence is conclusive only
        // in a complete ID list; never fetch/decode track artwork or audio here.
        await Parallel.ForEachAsync(Enumerable.Range(0, items.Length),
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token }, async (index, stop) =>
        {
            var playlist = items[index].Playlist!;
            if (playlist.Tracks.Any(track => track.Id == trackId) ||
                playlist.TrackCount >= 0 && playlist.Tracks.Length == playlist.TrackCount && playlist.Tracks.All(track => track.Id > 0)) return;
            using var document = await GetJsonAsync(Api($"playlists/{playlist.Id}?representation=full"), stop);
            var full = LibraryData.ParsePlaylist(document.RootElement);

            if (full.Id != playlist.Id || full.User?.Id != userId || full.IsAlbum || full.IsSystemPlaylist || full.TrackCount < 0 ||
                (!full.TrackPagesComplete && full.Tracks.Length != full.TrackCount) || full.Tracks.Any(track => track.Id <= 0))
                throw new SoundCloudException(UiText.Get("playlist.tracks.reloadRequired"));
            items[index] = LibraryData.FromPlaylist(full);
        });
        return items;
    }

    /// <summary>Enumerates the IDs of accounts followed by the user</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Identifiers of followed profiles</returns>
    /// <exception cref="SoundCloudException">Authorization is missing or a following page is invalid</exception>
    /// <exception cref="ArgumentOutOfRangeException">The account identifier is outside the range 1 to 9,007,199,254,740,991</exception>
    public async Task<HashSet<long>> GetFollowingIdsAsync(long userId, CancellationToken token = default)
    {
        ValidateDetailTrackId(userId);
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.following"));
        var ids = new HashSet<long>(); var seen = new HashSet<string>();
        var path = $"/users/{userId}/followings/ids";
        Uri? target = Api(path.TrimStart('/') + "?limit=200&linked_partitioning=1");
        while (target != null)
        {
            if (seen.Count >= 1000 || !BrowserRequestCommand.IsReadUrl(target.AbsoluteUri) || target.AbsolutePath != path || !seen.Add(target.AbsoluteUri))
                throw new SoundCloudException(UiText.Get("following.page.invalidUrl"));
            using var document = await GetJsonAsync(target, token);
            var root = document.RootElement;
            var rows = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("collection");
            AddCollectionIds(rows, ids);
            target = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("next_href", out var href) && href.ValueKind == JsonValueKind.String && href.GetString() is { } url
                ? Uri.TryCreate(url, UriKind.Absolute, out var next) ? next : throw new SoundCloudException(UiText.Get("following.page.invalidUrl")) : null;
        }
        return ids;
    }

    /// <summary>Follows or unfollows the artist on behalf of the specified user</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="artistId">Profile to follow or unfollow</param>
    /// <param name="following">Whether to follow the artist</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>A task representing the change in follow state</returns>
    /// <exception cref="ArgumentException">The target is the current account</exception>
    /// <exception cref="SoundCloudException">The session cannot perform the follow action</exception>
    /// <exception cref="ArgumentOutOfRangeException">An identifier is outside the range 1 to 9,007,199,254,740,991</exception>
    public async Task SetFollowingAsync(long userId, long artistId, bool following, CancellationToken token = default)
    {
        ValidateDetailTrackId(userId); ValidateDetailTrackId(artistId);
        if (userId == artistId) throw new ArgumentException(UiText.Get("profile.follow.selfUnsupported"));
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.follow"));
        if (BrowserTransport is not { } browser) throw new SoundCloudException(UiText.Get("soundcloud.browser.disconnected"));
        await browser.SetFollowingAsync(userId, artistId, following, token);
    }

    /// <summary>Appends the track to an owned playlist while preserving its existing order</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="playlistId">Identifier of the target playlist</param>
    /// <param name="trackId">Identifier of the target track</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>A task representing the playlist update</returns>
    /// <exception cref="SoundCloudException">An authenticated browser session is unavailable</exception>
    /// <exception cref="ArgumentOutOfRangeException">An identifier is outside the range 1 to 9,007,199,254,740,991</exception>
    public async Task AddToPlaylistAsync(long userId, long playlistId, long trackId, CancellationToken token = default)
    {
        ValidateDetailTrackId(userId); ValidateDetailTrackId(playlistId); ValidateDetailTrackId(trackId);
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.addTrack"));
        if (BrowserTransport is not { } browser) throw new SoundCloudException(UiText.Get("soundcloud.browser.disconnected"));
        await browser.AddToPlaylistAsync(userId, playlistId, trackId, token);
        lock (libraryMetadataGate) libraryMetadata.Remove($"playlists/{playlistId}?representation=full");
    }
    /// <summary>Collects identifiers of playlists the current account has liked or reposted</summary>
    /// <param name="reposts">True for reposts, false for likes</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Playlist identifiers for the selected action</returns>
    /// <exception cref="SoundCloudException">The account is unavailable or a playlist page is invalid</exception>
    public async Task<HashSet<long>> GetPlaylistActionIdsAsync(bool reposts, CancellationToken token = default)
    {
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.action"));
        var path = reposts ? "/me/playlist_reposts/ids" : "/me/playlist_likes/ids";
        Uri? target = Api(path.TrimStart('/') + "?limit=200&linked_partitioning=1");
        var ids = new HashSet<long>(); var seen = new HashSet<string>();
        while (target != null)
        {
            if (seen.Count >= 1000 || !BrowserRequestCommand.IsReadUrl(target.AbsoluteUri) || target.AbsolutePath != path || !seen.Add(target.AbsoluteUri))
                throw new SoundCloudException(UiText.Get("playlist.page.invalidUrl"));
            using var document = await GetJsonAsync(target, token);
            var root = document.RootElement;
            var rows = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("collection");
            AddCollectionIds(rows, ids);
            target = null;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("next_href", out var href) && href.ValueKind == JsonValueKind.String && href.GetString() is { } url)
                target = Uri.TryCreate(url, UriKind.Absolute, out var next) ? next : throw new SoundCloudException(UiText.Get("playlist.page.invalidUrl"));
        }
        return ids;
    }

    /// <summary>Sets the requested playlist like state for the specified account</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="playlistId">Identifier of the target playlist</param>
    /// <param name="liked">Whether the item should be liked</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>A task representing the playlist like update</returns>
    /// <exception cref="SoundCloudException">The session cannot update playlist likes</exception>
    /// <exception cref="ArgumentOutOfRangeException">An identifier is outside the range 1 to 9,007,199,254,740,991</exception>
    public async Task SetPlaylistLikedAsync(long userId, long playlistId, bool liked, CancellationToken token = default)
    {
        ValidateDetailTrackId(userId); ValidateDetailTrackId(playlistId);
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.like"));
        if (BrowserTransport is not { } browser) throw new SoundCloudException(UiText.Get("soundcloud.browser.disconnected"));
        await browser.SetPlaylistLikedAsync(userId, playlistId, liked, token);
    }

    /// <summary>Adds or removes the signed-in user's playlist repost</summary>
    /// <param name="playlistId">Identifier of the target playlist</param>
    /// <param name="reposted">Whether the item should be reposted</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>A task representing the playlist repost update</returns>
    /// <exception cref="SoundCloudException">The session cannot update playlist reposts</exception>
    /// <exception cref="ArgumentOutOfRangeException">The playlist identifier is outside the range 1 to 9,007,199,254,740,991</exception>
    public async Task SetPlaylistRepostedAsync(long playlistId, bool reposted, CancellationToken token = default)
    {
        ValidateDetailTrackId(playlistId);
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.repost"));
        if (BrowserTransport is not { } browser) throw new SoundCloudException(UiText.Get("soundcloud.browser.disconnected"));
        await browser.SetPlaylistRepostedAsync(playlistId, reposted, token);
    }

}
