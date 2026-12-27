using Pookie.Localization;
using System.Text.Json;

namespace Pookie.SoundCloud;

public sealed partial class SoundCloudWebClient
{
    /// <summary>Reads the same all-time totals as the Artist Studio toolbar for the current session</summary>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Listening and engagement statistics for the artist</returns>
    /// <exception cref="SoundCloudException">The account or its artist statistics are unavailable</exception>
    public async Task<ArtistInsights> GetArtistInsightsAsync(CancellationToken token = default)
    {
        if (Session?.IsValid() != true) throw new SoundCloudException(UiText.Get("auth.required.signInFirst"));
        var transport = Transport ?? throw new SoundCloudException(UiText.Get("soundcloud.connection.notReady"));
        transport.Require(SoundCloudTransportCapabilities.ArtistInsights);
        using var document = await transport.ReadArtistInsightsAsync(token).ConfigureAwait(false);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("totalsByWindow", out var totals) ||
            totals.ValueKind != JsonValueKind.Object)
            throw new SoundCloudException(UiText.Get("soundcloud.response.invalidJson"));

        // The website treats a null counter in an available summary as zero.
        return new(Count("plays"), Count("reposts"), Count("likes"), Count("comments"));

        long Count(string key)
        {
            if (totals.TryGetProperty(key, out var value))
            {
                if (value.ValueKind == JsonValueKind.Null) return 0;
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count) && count >= 0) return count;
            }
            throw new SoundCloudException(UiText.Get("soundcloud.response.invalidJson"));
        }
    }

    /// <summary>Retrieves the profile for a numeric SoundCloud user ID</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Profile matching the supplied identifier</returns>
    /// <exception cref="ArgumentOutOfRangeException">The user identifier is not positive</exception>
    /// <exception cref="SoundCloudException">The profile is unavailable</exception>
    public async Task<SoundCloudUser> GetUserAsync(long userId, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
        using var document = await GetJsonAsync(Api($"users/{userId}"), token).ConfigureAwait(false);
        return document.RootElement.Deserialize(SoundCloudJson.Default.SoundCloudUser)
            is { Id: > 0 } user && user.Id == userId ? user : throw new SoundCloudException(UiText.Get("profile.unavailable"));
    }

    /// <summary>Retrieves external profiles linked by the user</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>External profiles linked to the account</returns>
    /// <exception cref="ArgumentOutOfRangeException">The user identifier is not positive</exception>
    public async Task<UserWebProfile[]> GetUserLinksAsync(long userId, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
        using var document = await GetJsonAsync(Api($"users/soundcloud:users:{userId}/web-profiles"), token).ConfigureAwait(false);
        var rows = document.RootElement.ValueKind == JsonValueKind.Array ? document.RootElement : document.RootElement.GetProperty("collection");
        return rows.EnumerateArray().Where(row => row.ValueKind == JsonValueKind.Object && row.TryGetProperty("url", out var value) &&
            value.ValueKind == JsonValueKind.String && Uri.TryCreate(value.GetString(), UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && uri.UserInfo == "")
            .Select(row => new UserWebProfile(row.GetProperty("url").GetString()!,
                row.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String ? title.GetString() : null,
                row.TryGetProperty("service", out var service) && service.ValueKind == JsonValueKind.String ? service.GetString() : null)).DistinctBy(link => link.Url).ToArray();
    }

    /// <summary>Reads a page from the selected profile section</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="section">Requested result category</param>
    /// <param name="cursor">Continuation cursor, or null for the first page</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Entries and continuation cursor for the selected profile section</returns>
    /// <exception cref="ArgumentOutOfRangeException">The user identifier is not positive or the section is unsupported</exception>
    /// <exception cref="SoundCloudException">The profile page is invalid</exception>
    public async Task<LibraryPage> GetUserSectionAsync(long userId, string section, string? cursor = null, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
        var path = section switch
        {
            "activity" => $"stream/users/{userId}",
            "tracks" => $"users/{userId}/tracks",
            "albums" => $"users/{userId}/albums",
            "playlists" => $"users/{userId}/playlists_without_albums",
            "reposts" => $"stream/users/{userId}/reposts",
            "likes" => $"users/{userId}/likes",
            "followers" => $"users/{userId}/followers",
            "following" => $"users/{userId}/followings",
            _ => throw new ArgumentOutOfRangeException(nameof(section))
        };
        var uri = Api(path + "?limit=30&linked_partitioning=1");
        if (cursor != null && (!BrowserRequestCommand.IsReadUrl(cursor) || !Uri.TryCreate(cursor, UriKind.Absolute, out uri) || uri.AbsolutePath != "/" + path))
            throw new SoundCloudException(UiText.Get("profile.invalidPage"));
        using var document = await GetJsonAsync(uri!, token).ConfigureAwait(false);
        var page = await ParseLibraryAsync(document.RootElement, token).ConfigureAwait(false);
        if (section is not ("activity" or "reposts")) return page;
        var events = document.RootElement.GetProperty("collection").EnumerateArray()
            .Select(entry => (Item: LibraryData.ParseItem(entry), Entry: entry)).Where(pair => pair.Item != null)
            .GroupBy(pair => pair.Item!.Key).ToDictionary(group => group.Key, group => group.First().Entry);
        return page with { Items = page.Items.Select(item => events.TryGetValue(item.Key, out var entry) ? item with
        {
            ActivityType = entry.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String ? type.GetString() : null,
            ActivityAt = entry.TryGetProperty("created_at", out var date) && date.ValueKind == JsonValueKind.String ? date.GetString() : null
        } : item).ToArray() };

    }
}
