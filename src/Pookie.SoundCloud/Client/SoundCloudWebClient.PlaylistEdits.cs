using Pookie.Localization;

namespace Pookie.SoundCloud;

public sealed partial class SoundCloudWebClient
{
    private void InvalidatePlaylistMetadata(long id)
    {
        lock (libraryMetadataGate) { libraryMetadata.Remove($"playlists/{id}"); libraryMetadata.Remove($"playlists/{id}?representation=full"); }
    }
    private async Task<SoundCloudPlaylist> EditWebPlaylistAsync(PlaylistEditRequest edit, CancellationToken token)
    {
        if (!edit.IsValid()) throw new ArgumentException(UiText.Get("playlist.edit.invalid"));
        if (Session == null || BrowserTransport == null) throw new SoundCloudException(UiText.Get("auth.required.editPlaylist"));
        try
        {
            using var result = await BrowserTransport.EditPlaylistAsync(edit, token);
            if (edit.Kind == "delete") return new() { Id = edit.PlaylistId };
            var playlist = LibraryData.ParsePlaylist(result.RootElement);
            if (playlist.Id != edit.PlaylistId || playlist.User?.Id != edit.UserId || playlist.IsSystemPlaylist ||
                edit.Update is { } update && (playlist.Title != update.Title || (playlist.Description ?? "") != update.Description || playlist.Sharing != update.Sharing ||
                    update.TrackIds != null && !playlist.Tracks.Select(track => track.Id).SequenceEqual(update.TrackIds) ||
                    update.Metadata is { } metadata && !MetadataConfirmed(playlist, metadata)) ||
                edit.Kind == "remove" && playlist.Tracks.Any(track => track.Id == edit.TrackId) ||
                edit.Kind == "reset-secret" && (!playlist.IsPrivate || PlaylistSharing.ShareUri(playlist) == null))
                throw new SoundCloudException(UiText.Get("soundcloud.playlist.editUnconfirmed"));
            return playlist;
        }
        finally { InvalidatePlaylistMetadata(edit.PlaylistId); }
    }
    private static bool MetadataConfirmed(SoundCloudPlaylist playlist, PlaylistMetadataUpdate update) =>
        (update.Permalink == null || (playlist.Permalink ?? playlist.PermalinkUrl?.Split('/').LastOrDefault()) == update.Permalink) &&
        (update.Genre == null || (playlist.Genre ?? "") == update.Genre) &&
        (update.TagList == null || (playlist.TagList ?? "") == update.TagList) &&
        (update.ReleaseDate == null || PlaylistReleaseDate(playlist) == update.ReleaseDate) &&
        (update.PlaylistType == null || (playlist.PlaylistType ?? (playlist.IsAlbum ? "album" : "playlist")) == update.PlaylistType) &&
        (update.PurchaseUrl == null || (playlist.PurchaseUrl ?? "") == update.PurchaseUrl) &&
        (update.LabelName == null || (playlist.LabelName ?? "") == update.LabelName) &&
        (update.License == null || playlist.License == update.License);
    private static string PlaylistReleaseDate(SoundCloudPlaylist playlist)
    {
        if (DateTimeOffset.TryParse(playlist.ReleaseDate, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date))
            return date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (playlist.ReleaseYear is { } year && playlist.ReleaseMonth is { } month && playlist.ReleaseDay is { } day)
            try { return new DateOnly(year, month, day).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture); } catch (ArgumentOutOfRangeException) { }
        return "";
    }
    /// <summary>Refreshes playlist metadata, retaining an existing private token when omitted by the response</summary>
    /// <param name="playlistId">Identifier of the target playlist</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <param name="secretToken">Private access token, when required</param>
    /// <returns>Playlist with current sharing information</returns>
    /// <exception cref="SoundCloudException">The response identifies a different playlist</exception>
    /// <exception cref="ArgumentOutOfRangeException">The playlist identifier is outside the range 1 to 9,007,199,254,740,991</exception>
    public async Task<SoundCloudPlaylist> GetPlaylistForSharingAsync(long playlistId, CancellationToken token = default, string? secretToken = null)
    {
        ValidateDetailTrackId(playlistId);
        using var result = await GetJsonAsync(Api($"playlists/{playlistId}" + (secretToken == null ? "" : "?secret_token=" + Uri.EscapeDataString(secretToken))), token);
        var playlist = LibraryData.ParsePlaylist(result.RootElement);
        if (playlist.Id != playlistId) throw new SoundCloudException(UiText.Get("soundcloud.playlist.mismatchedId"));
        return playlist.IsPrivate && PlaylistSharing.Token(playlist) == null ? playlist with { SecretToken = secretToken } : playlist;
    }
    /// <summary>Replaces a private playlist link and returns the confirmed playlist</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="playlistId">Identifier of the target playlist</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Playlist with its replacement access token</returns>
    public Task<SoundCloudPlaylist> ResetPlaylistSecretAsync(long userId, long playlistId, CancellationToken token = default) =>
        EditWebPlaylistAsync(new("reset-secret", userId, playlistId), token);

    /// <summary>Removes the track and verifies that the refreshed playlist no longer contains it</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="playlistId">Identifier of the target playlist</param>
    /// <param name="trackId">Identifier of the target track</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>A task representing removal of the recording</returns>
    public async Task RemovePlaylistTrackAsync(long userId, long playlistId, long trackId, CancellationToken token = default) =>
        _ = await EditWebPlaylistAsync(new("remove", userId, playlistId, TrackId: trackId), token);
    /// <summary>Applies an owned playlist update and verifies the returned metadata and requested track order</summary>
    /// <param name="request">Request describing the resource and operation</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Playlist after applying the requested changes</returns>
    public Task<SoundCloudPlaylist> UpdatePlaylistAsync(PlaylistUpdateRequest request, CancellationToken token = default) =>
        EditWebPlaylistAsync(new("update", request.UserId, request.PlaylistId, request), token);
    /// <summary>Deletes the owned playlist and invalidates local metadata</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="playlistId">Identifier of the target playlist</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>A task representing playlist deletion</returns>
    public async Task DeletePlaylistAsync(long userId, long playlistId, CancellationToken token = default) =>
        _ = await EditWebPlaylistAsync(new("delete", userId, playlistId), token);
    /// <summary>Uploads a JPEG cover and refreshes the owned playlist</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="playlistId">Identifier of the target playlist</param>
    /// <param name="jpeg">Encoded JPEG cover image</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Playlist with the updated cover</returns>
    public Task<SoundCloudPlaylist> SetPlaylistArtworkAsync(long userId, long playlistId, byte[] jpeg, CancellationToken token = default) =>
        EditWebPlaylistAsync(new("artwork", userId, playlistId, Artwork: Convert.ToBase64String(jpeg)), token);
}
