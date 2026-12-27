using Pookie.Localization;

namespace Pookie.SoundCloud;

public sealed partial class SoundCloudWebClient
{
    internal static string SystemPlaylistPath(string urn)
    {
        if (!urn.StartsWith("soundcloud:system-playlists:", StringComparison.Ordinal) || !BrowserRequestCommand.IsHistoryContextUrn(urn))
            throw new ArgumentException(UiText.Get("mixes.invalidId"), nameof(urn));
        return "system-playlists/" + Uri.EscapeDataString(urn);
    }

    /// <summary>Loads a system mix by URN to determine whether a share link is available</summary>
    /// <param name="urn">SoundCloud resource URN</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Mix with current sharing information</returns>
    /// <exception cref="SoundCloudException">The visibility of the mix could not be confirmed</exception>
    public async Task<SoundCloudPlaylist> GetMixForSharingAsync(string urn, CancellationToken token = default)
    {
        using var json = await GetJsonAsync(Api(SystemPlaylistPath(urn)), token).ConfigureAwait(false);
        var mix = LibraryData.ParsePlaylist(json.RootElement);
        if (mix.Urn != urn || mix.IsPublic == null) throw new SoundCloudException(UiText.Get("soundcloud.mix.privacyUnconfirmed"));
        return mix;
    }

    /// <summary>Returns the current Buzzing discovery playlists</summary>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Entries in the Buzzing charts</returns>
    /// <exception cref="SoundCloudException">The Buzzing playlists profile is unavailable</exception>
    public async Task<LibraryItem[]> GetBuzzingPlaylistsAsync(CancellationToken token = default)
    {
        var profile = await ResolveLinkAsync("https://soundcloud.com/buzzing-playlists", token).ConfigureAwait(false);
        if (profile.User == null) throw new SoundCloudException(UiText.Get("home.buzzing.profileUnavailable"));
        var page = await GetUserSectionAsync(profile.User.Id, "playlists", token: token).ConfigureAwait(false);
        return page.Items.Where(item => item.Playlist is { IsPrivate: false } playlist &&
            (playlist.TrackCount > 0 || playlist.Tracks.Length > 0)).Take(8).ToArray();
    }

    /// <summary>Loads grouped discovery recommendations for the user</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Discovery shelves for the account</returns>
    /// <exception cref="ArgumentOutOfRangeException">The account identifier is outside the range 1 to 9,007,199,254,740,991</exception>
    public async Task<SoundCloudDiscoverShelves> GetDiscoverShelvesAsync(long userId, CancellationToken token = default)
    {
        ValidateDetailTrackId(userId);
        using var document = await GetJsonAsync(Api("mixed-selections"), token).ConfigureAwait(false);
        return DiscoverData.Shelves(document.RootElement, userId);
    }

    /// <summary>Retrieves the personalized mix items for this user</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Personalized mix entries</returns>
    /// <exception cref="SoundCloudException">Personalized mixes require authentication</exception>
    /// <exception cref="ArgumentOutOfRangeException">The account identifier is outside the range 1 to 9,007,199,254,740,991</exception>
    public async Task<LibraryItem[]> GetPersonalMixesAsync(long userId, CancellationToken token = default)
    {
        ValidateDetailTrackId(userId);
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.personalizedCollections"));

        return await GetRestMixesAsync(userId, token);
    }

    private async Task<LibraryItem[]> GetRestMixesAsync(long userId, CancellationToken token)
    {
        using var document = await GetJsonAsync(Api("mixed-selections"), token).ConfigureAwait(false);
        return DiscoverData.PersonalMixes(document.RootElement, userId);
    }
}
