using Pookie.Localization;
using System.Text.Json;
using static Pookie.SoundCloud.SoundCloudRequests;

namespace Pookie.SoundCloud;

public sealed partial class SoundCloudHttpTransport
{
    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The supplied playlist data is invalid</exception>
    public async Task<JsonDocument> CreatePlaylistAsync(PlaylistCreateRequest request, CancellationToken cancellationToken = default)
    {
        if (!request.IsValid()) throw new ArgumentException(UiText.Get("playlist.invalidData"));
        return await ExecuteAsync(HttpMethod.Post, Api("/playlists"), CreatePlaylistBody(request), verification == null ? null : ct => verification.CreatePlaylistAsync(request, ct), cancellationToken,
            validate: root => { if (!request.Confirms(root)) throw new SoundCloudException(UiText.Get("soundcloud.playlist.createUnconfirmed")); }).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task SetSystemPlaylistPublicAsync(string urn, bool isPublic, CancellationToken token = default) =>
        ActionAsync(HttpMethod.Put, "/" + SoundCloudWebClient.SystemPlaylistPath(urn) + "/privacy", Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteBoolean("is_public", isPublic); writer.WriteEndObject();
        }), null, token);

    private readonly Lock identityGate = new();
    private string? identityToken;
    private Task<long>? identity;
    private readonly string playbackSession = Guid.NewGuid().ToString();

    /// <inheritdoc/>
    public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default)
    {
        ValidateId(userId); ValidateId(trackId);
        return ActionAsync(liked ? HttpMethod.Put : HttpMethod.Delete, LikePath(userId, trackId, false), null,
                verification == null ? null : ct => verification.SetLikedAsync(userId, trackId, liked, ct), cancellationToken);
    }

    /// <inheritdoc/>
    public Task SetPlaylistLikedAsync(long userId, long playlistId, bool liked, CancellationToken cancellationToken = default)
    {
        ValidateId(userId); ValidateId(playlistId);
        return ActionAsync(liked ? HttpMethod.Put : HttpMethod.Delete, LikePath(userId, playlistId, true), null,
                verification == null ? null : ct => verification.SetPlaylistLikedAsync(userId, playlistId, liked, ct), cancellationToken);
    }

    /// <inheritdoc/>
    public Task SetRepostedAsync(long trackId, bool reposted, CancellationToken cancellationToken = default)
    {
        ValidateId(trackId);
        return RepostAsync("tracks", trackId, reposted,
            verification == null ? null : ct => verification.SetRepostedAsync(trackId, reposted, ct), cancellationToken);
    }

    /// <inheritdoc/>
    public Task SetPlaylistRepostedAsync(long playlistId, bool reposted, CancellationToken cancellationToken = default)
    {
        ValidateId(playlistId);
        return RepostAsync("playlists", playlistId, reposted,
            verification == null ? null : ct => verification.SetPlaylistRepostedAsync(playlistId, reposted, ct), cancellationToken);
    }

    private Task RepostAsync(string kind, long id, bool reposted, Func<CancellationToken, Task>? verify, CancellationToken token) =>
        ActionAsync(reposted ? HttpMethod.Put : HttpMethod.Delete,
            RepostPath(id, kind == "playlists"), null, verify, token);

    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">The account or browser cannot complete the follow request</exception>
    /// <exception cref="ArgumentException">The target is the current account</exception>
    public async Task SetFollowingAsync(long userId, long artistId, bool following, CancellationToken cancellationToken = default)
    {
        ValidateId(userId); ValidateId(artistId);
        if (userId == artistId) throw new ArgumentException(UiText.Get("profile.follow.selfUnsupported"));
        var path = FollowPath(artistId);
        if (following)
        {
            if (verification == null) throw new SoundCloudException(UiText.Get("soundcloud.subscription.notConnected"));
            // The site's signing helper is an authorization operation. The actual
            // follow request remains native and carries the current session.
            var signature = await GetFollowSignatureAsync(userId, artistId, cancellationToken).ConfigureAwait(false);
            if (signature is not { Length: > 0 and <= 4096 } || signature.Any(char.IsControl))
                throw new SoundCloudException(UiText.Get("soundcloud.subscription.signatureUnavailable"));
            path += "?signature=" + Uri.EscapeDataString(signature);
        }
        await ActionAsync(following ? HttpMethod.Post : HttpMethod.Delete, path, null,
            verification == null ? null : ct => verification.SetFollowingAsync(userId, artistId, following, ct), cancellationToken).ConfigureAwait(false);
    }

    private readonly SemaphoreSlim playlistEdits = new(1, 1);
    /// <inheritdoc/>
    public async Task AddToPlaylistAsync(long userId, long playlistId, long trackId, CancellationToken cancellationToken = default)
    {
        ValidateId(userId); ValidateId(playlistId); ValidateId(trackId);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        await playlistEdits.WaitAsync(cancellation.Token).ConfigureAwait(false);
        try { await AddToPlaylistCoreAsync(userId, playlistId, trackId, cancellation.Token).ConfigureAwait(false); }
        finally { playlistEdits.Release(); }
    }
    private async Task AddToPlaylistCoreAsync(long userId, long playlistId, long trackId, CancellationToken cancellationToken)
    {
        var account = Account();

        using var current = await ReadPlaylistSnapshotAsync(Api($"/playlists/{playlistId}?representation=full"), account, cancellationToken).ConfigureAwait(false);
        var playlist = current.RootElement;
        if (!MatchesResource(playlist, "playlists", playlistId) || !playlist.TryGetProperty("user", out var user) || !MatchesResource(user, "users", userId) ||
            playlist.TryGetProperty("is_album", out var album) && album.ValueKind == JsonValueKind.True)
            throw new SoundCloudException(UiText.Get("playlist.edit.readOnly"));
        playlist.TryGetProperty("tracks", out var tracks);
        if (tracks.ValueKind == JsonValueKind.Array && tracks.EnumerateArray().Any(track => MatchesResource(track, "tracks", trackId))) return;
        if (playlist.TryGetProperty("track_count", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var total) && total >= 500)
            throw new SoundCloudException(UiText.Get("playlist.full"));
        // SoundCloud's playlist model saves its complete numeric track order.
        // Do not replace the list unless the fresh full snapshot is intact.
        var ids = ReadPlaylistOrder(playlist, tracks);
        ids.Add(trackId);
        await ActionAsync(HttpMethod.Put, $"/playlists/{playlistId}", PlaylistEditBody(null, ids),
            verification == null ? null : ct => verification.AddToPlaylistAsync(userId, playlistId, trackId, ct), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">The playlist is read-only or the change could not be applied</exception>
    /// <exception cref="ArgumentException">The edit request is invalid</exception>
    public async Task<JsonDocument> EditPlaylistAsync(PlaylistEditRequest request, CancellationToken cancellationToken = default)
    {
        if (!request.IsValid()) throw new ArgumentException(UiText.Get("playlist.edit.invalid"));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        var token = cancellation.Token;
        await playlistEdits.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var account = Account();
            var path = $"/playlists/{request.PlaylistId}";
            var full = Api(path + "?representation=full");
            using var current = await ReadPlaylistSnapshotAsync(full, account, token).ConfigureAwait(false);
            var playlist = current.RootElement;
            if (!MatchesResource(playlist, "playlists", request.PlaylistId) ||
                !playlist.TryGetProperty("user", out var user) || !MatchesResource(user, "users", request.UserId) ||
                playlist.TryGetProperty("is_system_playlist", out var system) && system.ValueKind == JsonValueKind.True)
                throw new SoundCloudException(UiText.Get("playlist.edit.readOnly"));

            if (request.Kind == "reset-secret")
            {
                var before = LibraryData.ParsePlaylist(playlist);
                if (!before.IsPrivate) throw new SoundCloudException(UiText.Get("share.playlist.secretPrivateOnly"));
                var browserReset = false;
                using var reset = await ExecuteAsync(HttpMethod.Post, Api($"/soundcloud:playlists:{request.PlaylistId}/secret_token/reset"), null,
                    verification == null ? null : async ct =>
                    {
                        var result = await verification.EditPlaylistAsync(request, ct).ConfigureAwait(false);
                        browserReset = true; return result;
                    }, token, expectedAccount: account).ConfigureAwait(false);
                var resetResult = browserReset ? JsonDocument.Parse(reset.RootElement.GetRawText()) :
                    await ReadPlaylistSnapshotAsync(full, account, token).ConfigureAwait(false);
                var after = LibraryData.ParsePlaylist(resetResult.RootElement);
                if (after.Id != before.Id || after.User?.Id != request.UserId || !after.IsPrivate ||
                    PlaylistSharing.Token(after) is not { } secret || secret == PlaylistSharing.Token(before) || PlaylistSharing.ShareUri(after) == null)
                { resetResult.Dispose(); throw new SoundCloudException(UiText.Get("share.link.resetUnconfirmed")); }
                return resetResult;
            }

            var update = request.Update;
            List<long>? order = null;
            if (request.Kind == "remove" || update?.TrackIds != null || update?.ExpectedTrackIds != null)
            {
                playlist.TryGetProperty("tracks", out var tracks);
                order = ReadPlaylistOrder(playlist, tracks);
                if (update?.ExpectedTrackIds is { } expected && !order.SequenceEqual(expected))
                    throw new SoundCloudException(UiText.Get("playlist.tracks.orderChanged"));
            }

            var delete = request.Kind == "delete";
            var contentType = "application/json";
            byte[]? body = null;
            if (request.Artwork is { } artwork)
            {
                using var form = new MultipartFormDataContent();
                var image = new ByteArrayContent(Convert.FromBase64String(artwork));
                image.Headers.ContentType = new("image/jpeg");
                form.Add(image, "playlist[artwork_data]", "artwork.jpg");
                contentType = form.Headers.ContentType!.ToString();
                body = await form.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            }
            else if (!delete)
            {
                var ids = request.Kind == "remove" ? order!.Where(id => id != request.TrackId) : update?.TrackIds;
                body = PlaylistEditBody(update, ids);
            }

            var confirmedInBrowser = false;
            var result = await ExecuteAsync(delete ? HttpMethod.Delete : HttpMethod.Put, Api(path), body,
                verification == null ? null : async ct =>
                {
                    var confirmed = await verification.EditPlaylistAsync(request, ct).ConfigureAwait(false);
                    confirmedInBrowser = true;
                    return confirmed;
                }, token, contentType, expectJson: false, expectedAccount: account).ConfigureAwait(false);
            if (delete || confirmedInBrowser) return result;
            result.Dispose();
            return await ReadPlaylistSnapshotAsync(full, account, token).ConfigureAwait(false);
        }
        finally { playlistEdits.Release(); }
    }

    // A write needs its own snapshot, even if the same URL is already being read by the UI.
    private Task<JsonDocument> ReadPlaylistSnapshotAsync(Uri uri, WebSession account, CancellationToken token) =>
        ExecuteAsync(HttpMethod.Get, uri, null, verification == null ? null : ct => verification.GetJsonAsync(uri, ct), token,
            expectedAccount: account);

    private static bool MatchesResource(JsonElement value, string kind, long id)
    {
        if (value.ValueKind != JsonValueKind.Object) return false;
        if (value.TryGetProperty("id", out var number) && number.ValueKind == JsonValueKind.Number) return number.TryGetInt64(out var actual) && actual == id;
        return value.TryGetProperty("urn", out var urn) && urn.ValueKind == JsonValueKind.String && urn.GetString() == $"soundcloud:{kind}:{id}";
    }

    /// <inheritdoc/>
    public Task<JsonDocument> ReadArtistInsightsAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(HttpMethod.Post, GraphEndpoint, ArtistInsightsBody(),
            verification == null ? null : verification.ReadArtistInsightsAsync, cancellationToken);

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The track page request is invalid</exception>
    public Task<JsonDocument> ReadTrackAsync(TrackReadRequest request, CancellationToken cancellationToken = default)
    {
        if (!request.IsValid()) throw new ArgumentException(UiText.Get("track.page.invalidRequest"));
        return ExecuteAsync(HttpMethod.Post, GraphEndpoint, TrackBody(request), verification == null ? null : ct => verification.ReadTrackAsync(request, ct), cancellationToken);
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The comment request is invalid</exception>
    public Task<JsonDocument> WriteCommentAsync(CommentWriteRequest request, CancellationToken cancellationToken = default)
    {
        if (!request.IsValid()) throw new ArgumentException(UiText.Get("comments.invalid"));
        return ExecuteAsync(HttpMethod.Post, GraphEndpoint, CommentBody(request), verification == null ? null : ct => verification.WriteCommentAsync(request, ct), cancellationToken);
    }

    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">The conversation belongs to a different account</exception>
    /// <exception cref="ArgumentException">The chat request is invalid</exception>
    public async Task<JsonDocument> RequestChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        if (!request.IsValid()) throw new ArgumentException(UiText.Get("chats.request.invalid"));
        if (await UserIdAsync(cancellationToken).ConfigureAwait(false) != request.UserId)
            throw new SoundCloudException(UiText.Get("chats.conversation.wrongAccount"));
        var path = ChatPath(request);
        var uri = request.Cursor == null ? Api(path) : new Uri(request.Cursor);
        if (!request.IsWrite) uri = new UriBuilder(uri) { Query = uri.Query.TrimStart('?') + "&limit=30&linked_partitioning=1" }.Uri;
        var body = ChatBody(request);
        return await ExecuteAsync(ChatMethod(request),
            uri, body, verification == null ? null : ct => verification.RequestChatAsync(request, ct), cancellationToken,
            request.Kind == "read" ? "application/x-www-form-urlencoded" : "application/json").ConfigureAwait(false);
    }

    private Task<long> UserIdAsync(CancellationToken token)
    {
        lock (identityGate)
        {
            var accessToken = Account().AccessToken;
            if (identity == null || identity.IsCanceled || identity.IsFaulted || identityToken != accessToken)
            { identityToken = accessToken; identity = ReadUserIdAsync(lifetime.Token); }
            return identity.WaitAsync(token);
        }
    }

    private async Task<long> ReadUserIdAsync(CancellationToken token)
    {
        using var document = await GetJsonAsync(Api("/me"), token).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("id", out var id) || !id.TryGetInt64(out var value) || value <= 0)
            throw new SoundCloudException(UiText.Get("soundcloud.auth.accountUnconfirmed"));
        return value;
    }

    private async Task ActionAsync(HttpMethod method, string path, byte[]? body,
        Func<CancellationToken, Task>? verify, CancellationToken token)
    {
        var uri = Api(path);
        using var document = await ExecuteAsync(method, uri, body, verify == null ? null : async ct =>
        { await verify(ct).ConfigureAwait(false); return JsonDocument.Parse("{}"); }, token, expectJson: false).ConfigureAwait(false);
    }

    private static void ValidateId(long id)
    {
        if (id is <= 0 or > 9007199254740991) throw new ArgumentOutOfRangeException(nameof(id));
    }
}
