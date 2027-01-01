using Pookie.Localization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pookie.SoundCloud;

/// <summary>Provides SoundCloud library, playback and account operations for one session</summary>
/// <param name="http">HTTP client used for service requests</param>
public sealed partial class SoundCloudWebClient(HttpClient http) : ISoundCloudPlaybackSource
{
    /// <summary>Browser identification used when a session supplies no user agent</summary>
    public const string DefaultUserAgent = "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/134.0.0.0 Safari/537.36";
    private readonly GoPlusCatalog goPlus = new();
    /// <summary>Existing directory for confirmed Go+ track IDs, or null to keep them in memory only</summary>
    public string? GoPlusCacheDirectory { get; init; }
    private readonly SemaphoreSlim discoveryGate = new(1, 1);
    private string? anonymousClientId;
    /// <summary>Reuses a public web client ID so anonymous transports can skip homepage discovery</summary>
    /// <param name="http">Client used for network requests</param>
    /// <param name="publicClientId">Optional public API client identifier</param>
    /// <exception cref="ArgumentException">The supplied public client identifier is invalid</exception>
    public SoundCloudWebClient(HttpClient http, string publicClientId) : this(http)
    {
        if (string.IsNullOrEmpty(publicClientId) || publicClientId.Length > 128 || !publicClientId.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException(UiText.Get("soundcloud.client.invalidId"), nameof(publicClientId));
        anonymousClientId = publicClientId;
    }
    /// <summary>Account context for authenticated calls. Null permits anonymous access where supported</summary>
    public WebSession? Session { get; set; }
    /// <summary>Adapter used for session-specific web requests and mutations</summary>
    public ISoundCloudTransport? Transport { get; set; }
    /// <summary>Prevents authenticated requests from falling back to an unconfigured transport</summary>
    public bool RequireSessionTransport { get; init; }
    /// <summary>Compatibility alias for <see cref="Transport"/></summary>
    public ISoundCloudTransport? BrowserTransport { get => Transport; set => Transport = value; }
    /// <summary>Compatibility alias for <see cref="RequireSessionTransport"/></summary>
    public bool RequireBrowserTransport { get => RequireSessionTransport; init => RequireSessionTransport = value; }

    [GeneratedRegex("\"hydratable\"\\s*:\\s*\"apiClient\"\\s*,\\s*\"data\"\\s*:\\s*\\{\\s*\"id\"\\s*:\\s*\"([A-Za-z0-9]+)\"")]
    private static partial Regex ClientIdPattern();

    /// <summary>Reads the public client identifier from page markup, or returns null when absent</summary>
    /// <param name="html">SoundCloud page containing client metadata</param>
    /// <returns>Public client identifier, or null if none was found</returns>
    public static string? ExtractClientId(string html)
    {
        var match = ClientIdPattern().Match(html);
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>Tests for the HTTPS API host on its default port without embedded credentials</summary>
    /// <param name="uri">Resource address</param>
    /// <returns>True for an allowed API endpoint</returns>
    public static bool IsApiUri(Uri uri) => uri.Scheme == "https" && uri.Host == "api-v2.soundcloud.com" && uri.Port == 443 && uri.UserInfo == "";
    /// <summary>Tests whether the address belongs to an allowed HTTPS media host</summary>
    /// <param name="uri">Resource address</param>
    /// <returns>True for an allowed media address</returns>
    public static bool IsMediaUri(Uri uri) => uri.Scheme == "https" &&
        (uri.Host == "sndcdn.com" || uri.Host.EndsWith(".sndcdn.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host == "playback.media-streaming.soundcloud.cloud") && uri.Port == 443 && uri.UserInfo == "";
    /// <summary>Accepts media URLs without a fragment for playback</summary>
    /// <param name="uri">Resource address</param>
    /// <returns>True for an address accepted for playback</returns>
    public static bool IsPlaybackUri(Uri uri) => uri.Fragment == "" && IsMediaUri(uri);

    /// <summary>Gets the web client identifier, discovering it when no cached value is available</summary>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>Public client identifier for API requests</returns>
    /// <exception cref="SoundCloudException">The website or its client metadata is unavailable</exception>
    public async Task<string> GetClientIdAsync(CancellationToken cancellationToken = default)
    {
        if (Session is { } session) return session.ClientId;
        await discoveryGate.WaitAsync(cancellationToken);
        try
        {
            if (anonymousClientId != null) return anonymousClientId;
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://soundcloud.com/");
            request.Headers.UserAgent.ParseAdd(DefaultUserAgent);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) throw new SoundCloudException(UiText.Get("soundcloud.home.networkError"), (int)response.StatusCode);
            var html = await response.Content.ReadAsStringAsync(cancellationToken);
            anonymousClientId = ExtractClientId(html) ?? throw new SoundCloudException(UiText.Get("soundcloud.page.changed"));
            return anonymousClientId;
        }
        finally { discoveryGate.Release(); }
    }

    private async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken, HttpMethod? method = null)
    {
        if (!IsApiUri(uri)) throw new SoundCloudException(UiText.Get("soundcloud.api.externalUrl"));
        var session = Session;
        if (session != null && !session.IsValid()) throw new SoundCloudException(UiText.Get("auth.session.invalidSignIn"));
        if (session != null && BrowserTransport is { } browser && (method == null || method == HttpMethod.Get))
            return await browser.GetJsonAsync(uri, cancellationToken).ConfigureAwait(false);
        if (session != null && RequireBrowserTransport)
            throw new SoundCloudException(UiText.Get("soundcloud.browser.disconnected"));
        var clientId = session?.ClientId ?? await GetClientIdAsync(cancellationToken);
        // Replace rather than accumulate a stale client_id from next_href/transcoding URLs.
        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(part => !part.StartsWith("client_id=", StringComparison.OrdinalIgnoreCase));
        var parameters = query.Where(part => !part.StartsWith("app_version=", StringComparison.OrdinalIgnoreCase) &&
            !part.StartsWith("app_locale=", StringComparison.OrdinalIgnoreCase)).Append("client_id=" + Uri.EscapeDataString(clientId));
        if (session?.AppVersion is { } version) parameters = parameters.Append("app_version=" + Uri.EscapeDataString(version));
        if (session?.AppLocale is { } locale) parameters = parameters.Append("app_locale=" + Uri.EscapeDataString(locale));
        var target = new UriBuilder(uri) { Query = string.Join('&', parameters) }.Uri;
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, target);
        request.Headers.Accept.ParseAdd("application/json, text/javascript, */*; q=0.1");
        request.Headers.UserAgent.ParseAdd(session?.UserAgent is { Length: > 0 } ua ? ua : DefaultUserAgent);
        request.Headers.Referrer = new Uri("https://soundcloud.com/");
        request.Headers.TryAddWithoutValidation("Origin", "https://soundcloud.com");
        if (session != null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("OAuth", session.AccessToken);
            // SoundCloud enables DataDome's sessionByHeader, rather than sending all cookies.
            if (session.DataDomeClientId is { } protectionSession)
                request.Headers.Add("x-datadome-clientid", protectionSession);
        }
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (session != null && response.Headers.TryGetValues("x-set-cookie", out var cookies))
            foreach (var cookie in cookies)
                if (cookie.StartsWith("datadome=", StringComparison.OrdinalIgnoreCase))
                    session.UpdateDataDomeClientId(cookie["datadome=".Length..].Split(';', 2)[0]);
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == HttpStatusCode.Forbidden && await IsBrowserChallengeAsync(response.Content, cancellationToken))
                throw new SoundCloudException(UiText.Get("soundcloud.browser.verifyOnSite"), 403, requiresBrowserVerification: true);
            var message = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => UiText.Get("soundcloud.auth.requestUnauthorized"),
                HttpStatusCode.Forbidden => UiText.Get("soundcloud.access.requestDenied"),
                HttpStatusCode.NotFound => UiText.Get("soundcloud.track.notFound"),
                HttpStatusCode.TooManyRequests => UiText.Get("soundcloud.request.rateLimited"),
                _ => UiText.Get("soundcloud.service.unavailable")
            };
            throw new SoundCloudException(message, (int)response.StatusCode)
            {
                RetryAfterUtc = response.StatusCode == HttpStatusCode.TooManyRequests
                    ? response.Headers.RetryAfter?.Date ?? DateTimeOffset.UtcNow + (response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(30))
                    : null
            };
        }
        if (method == HttpMethod.Put || method == HttpMethod.Delete) return JsonDocument.Parse("{}");
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> IsBrowserChallengeAsync(HttpContent content, CancellationToken cancellationToken)
    {
        // A challenge URL contains session data; inspect its host without exposing or opening it.
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        var bytes = new byte[16 * 1024];
        var count = 0;
        while (count < bytes.Length)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(count), cancellationToken);
            if (read == 0) break;
            count += read;
        }
        try
        {
            using var json = JsonDocument.Parse(bytes.AsMemory(0, count));
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("url", out var value) &&
                value.ValueKind == JsonValueKind.String && Uri.TryCreate(value.GetString(), UriKind.Absolute, out var uri) &&
                uri.Scheme == "https" && (uri.Host == "captcha-delivery.com" || uri.Host.EndsWith(".captcha-delivery.com", StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException) { return false; }
    }

    private static Uri Api(string path) => new("https://api-v2.soundcloud.com/" + path);

    /// <summary>Fetches the profile associated with the current session</summary>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>Profile of the authenticated account</returns>
    /// <exception cref="SoundCloudException">The account is signed out or its profile could not be read</exception>
    public async Task<SoundCloudUser> GetMeAsync(CancellationToken cancellationToken = default)
    {
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.signInFirst"));
        using var document = await GetJsonAsync(Api("me"), cancellationToken).ConfigureAwait(false);
        return document.RootElement.Deserialize(SoundCloudJson.Default.SoundCloudUser) ?? throw new SoundCloudException(UiText.Get("profile.readFailed"));
    }

    /// <summary>Returns the first page of tracks matching the query</summary>
    /// <param name="query">Search terms entered by the listener</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>First page of matching tracks</returns>
    public async Task<TrackPage> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        using var document = await GetJsonAsync(Api("search/tracks?q=" + Uri.EscapeDataString(query.Trim()) + "&limit=30&linked_partitioning=1"), cancellationToken).ConfigureAwait(false);
        return await ReadTracksAsync(document.RootElement, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns the first page of tracks liked by the specified user</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>Page of tracks liked by the account</returns>
    /// <exception cref="SoundCloudException">Viewing likes requires authentication</exception>
    public async Task<TrackPage> GetLikesAsync(long userId, CancellationToken cancellationToken = default)
    {
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.likes"));

        using var document = await GetJsonAsync(Api($"users/{userId}/likes?limit=30&linked_partitioning=1"), cancellationToken).ConfigureAwait(false);
        return await ReadTracksAsync(document.RootElement, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Opens the requested library section for the specified account</summary>
    /// <param name="section">Requested result category</param>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>First page of entries in the selected library section</returns>
    /// <exception cref="SoundCloudException">Viewing the library requires authentication</exception>
    /// <exception cref="ArgumentOutOfRangeException">The requested section is unsupported</exception>
    public async Task<LibraryPage> GetLibraryAsync(string section, long userId, CancellationToken cancellationToken = default)
    {
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.library"));

        var path = section switch {
            "collections" => "me/library/all", "stations" => "me/library/stations",
            "recent" => "me/play-history/contexts", "history" => "me/play-history/tracks",
            "following" when userId > 0 => $"users/{userId}/followings",
            _ => throw new ArgumentOutOfRangeException(nameof(section)) };
        using var document = await GetJsonAsync(Api(path + (section == "recent" ? "?limit=6&linked_partitioning=1" : "?limit=30&linked_partitioning=1")), cancellationToken).ConfigureAwait(false);
        return await ParseLibraryAsync(document.RootElement, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Follows the continuation URL from a library page</summary>
    /// <param name="url">Address of the resource to load</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>Next page of library entries</returns>
    /// <exception cref="SoundCloudException">The library continuation URL is invalid</exception>
    public async Task<LibraryPage> GetLibraryNextAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!BrowserRequestCommand.IsReadUrl(url)) throw new SoundCloudException(UiText.Get("library.page.invalidUrl"));
        using var document = await GetJsonAsync(new Uri(url), cancellationToken).ConfigureAwait(false);
        return await ParseLibraryAsync(document.RootElement, cancellationToken).ConfigureAwait(false);
    }

    private async Task<LibraryPage> ParseLibraryAsync(JsonElement root, CancellationToken cancellationToken)
    {
        var page = await ReadLibraryItemsAsync(root, cancellationToken).ConfigureAwait(false);
        return await EnrichLibraryAsync(page, cancellationToken).ConfigureAwait(false);
    }

    private async Task<LibraryPage> ReadLibraryItemsAsync(JsonElement root, CancellationToken cancellationToken)
    {
        var parsed = LibraryData.Parse(root);
        var collection = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("collection");
        var ids = collection.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("track_id", out _))
            .Select(e => e.GetProperty("track_id")).Where(e => e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out _))
            .Select(e => e.GetInt64()).Where(id => id > 0 && !parsed.Items.Any(i => i.Track?.Id == id)).Distinct().ToArray();
        if (ids.Length == 0) return parsed;
        var fetched = new Dictionary<long, SoundCloudTrack>();
        foreach (var batch in ids.Chunk(50))
        {
            using var metadata = await GetJsonAsync(Api("tracks?ids=" + string.Join(',', batch)), cancellationToken).ConfigureAwait(false);
            foreach (var track in ParsePage(metadata.RootElement).Tracks) fetched[track.Id] = track;
        }
        var ordered = new List<LibraryItem>();
        foreach (var entry in collection.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            if (entry.TryGetProperty("track_id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var value) && fetched.TryGetValue(value, out var track))
                ordered.Add(LibraryItem.FromTrack(track));
            else ordered.AddRange(LibraryData.Parse(JsonSerializer.SerializeToElement([entry], SoundCloudJson.Default.JsonElementArray)).Items);
        }
        return new(ordered.DistinctBy(item => item.Key).ToArray(), parsed.NextHref);
    }

    /// <summary>Returns the tracks from a resolved library collection</summary>
    /// <param name="item">Library entry to resolve</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>Page of recordings in the collection</returns>
    public async Task<TrackPage> GetCollectionTracksAsync(LibraryItem item, CancellationToken cancellationToken = default) =>
        (await GetCollectionDetailAsync(item, cancellationToken)).Tracks;

    /// <summary>Resolves collection metadata and its track page together</summary>
    /// <param name="item">Library entry to resolve</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>Collection metadata and track data</returns>
    /// <exception cref="SoundCloudException">The collection is unavailable or contains no tracks</exception>
    public async Task<CollectionDetail> GetCollectionDetailAsync(LibraryItem item, CancellationToken cancellationToken = default)
    {
        // A public album hidden from the local profile can also return 404 by ID.
        if (item.Playlist is { FromRegionalProfile: true, TrackPagesComplete: true, IsPrivate: false } regional)
            return await ExpandCollectionAsync(item, regional, cancellationToken).ConfigureAwait(false);

        string path;
        string? secret = null;
        if (item.User is { Id: > 0 } user) path = $"users/{user.Id}/tracks?limit=30&linked_partitioning=1";
        else if (item.Playlist is { } playlist)
        {
            path = (playlist.Urn ?? "").StartsWith("soundcloud:system-playlists:", StringComparison.Ordinal)
                ? "system-playlists/" + Uri.EscapeDataString(playlist.Urn!)
                : playlist.Id > 0 ? $"playlists/{playlist.Id}" : throw new SoundCloudException(UiText.Get("collection.unavailable"));
            if (playlist.IsPrivate && playlist.Id > 0 && PlaylistSharing.Token(playlist) is { } token)
            {
                secret = token;
                path += "?secret_token=" + Uri.EscapeDataString(token);
            }
        }
        else throw new SoundCloudException(UiText.Get("collection.card.noTracks"));
        using var document = await GetJsonAsync(Api(path), cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("tracks", out _)) return new(item, await ReadTracksAsync(root, cancellationToken).ConfigureAwait(false));
        var detail = LibraryData.ParsePlaylist(root, knownOwner: item.Playlist?.User);
        if (detail.IsPrivate && secret != null && PlaylistSharing.Token(detail) == null)
            detail = detail with { SecretToken = secret };
        item = LibraryData.FromPlaylist(detail) with { Key = item.Key };
        return await ExpandCollectionAsync(item, detail, cancellationToken).ConfigureAwait(false);
    }

    private async Task<CollectionDetail> ExpandCollectionAsync(LibraryItem item, SoundCloudPlaylist detail, CancellationToken cancellationToken)
    {
        var complete = detail.Tracks.Where(track => track is { Id: > 0 }).ToArray();
        var missing = complete.Where(t => string.IsNullOrEmpty(t.Title)).Select(t => t.Id).Distinct().ToArray();
        var resolved = new Dictionary<long, SoundCloudTrack>(missing.Length);
        foreach (var batch in missing.Chunk(50))
        {
            using var json = await GetJsonAsync(Api("tracks?ids=" + string.Join(',', batch)), cancellationToken).ConfigureAwait(false);
            foreach (var track in ParsePage(json.RootElement).Tracks) resolved[track.Id] = track;
        }
        SoundCloudTrack Expand(SoundCloudTrack entry)
        {
            if (!resolved.TryGetValue(entry.Id, out var track)) return entry;
            // Keep the tier on abbreviated entries unless expanded metadata explicitly supersedes it.
            if (track.MonetizationModel is not (null or "" or "NOT_APPLICABLE") ||
                track.Policy is "ALLOW" or "MONETIZE" || track.Access == "playable") return track;
            return track with
            {
                MonetizationModel = entry.MonetizationModel ?? track.MonetizationModel,
                Sharing = track.Sharing ?? entry.Sharing,
                Policy = track.Policy ?? entry.Policy,
                Access = track.Access ?? entry.Access
            };
        }
        var expanded = complete.Select(Expand).Where(t => !string.IsNullOrEmpty(t.Title)).ToArray();
        await goPlus.ApplyAsync(GoPlusCacheDirectory, expanded, cancellationToken).ConfigureAwait(false);
        return new(item, new(expanded, null));
    }

    /// <summary>Reads tracks from the signed-in user's stream</summary>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>Page of recordings from the activity feed</returns>
    /// <exception cref="SoundCloudException">Viewing the feed requires authentication</exception>
    public async Task<TrackPage> GetFeedAsync(CancellationToken cancellationToken = default)
    {
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.feed"));
        using var document = await GetJsonAsync(Api("stream?limit=30&linked_partitioning=1"), cancellationToken).ConfigureAwait(false);
        return await ReadTracksAsync(document.RootElement, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Collects the signed-in user's liked track IDs for membership checks</summary>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>Identifiers of tracks liked by the current account</returns>
    /// <exception cref="SoundCloudException">Viewing liked tracks requires authentication</exception>
    public async Task<HashSet<long>> GetLikedIdsAsync(CancellationToken cancellationToken = default)
    {
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.likes"));
        var ids = new HashSet<long>();
        Uri? target = Api("me/track_likes/ids?limit=200&linked_partitioning=1");
        var seen = new HashSet<string>();
        while (target != null && seen.Add(target.AbsoluteUri))
        {
            using var document = await GetJsonAsync(target, cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;
            var collection = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("collection");
            foreach (var item in collection.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var id) && id > 0) ids.Add(id);
                else if (item.ValueKind == JsonValueKind.String && long.TryParse(item.GetString(), out id) && id > 0) ids.Add(id);
            }
            target = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("next_href", out var next) &&
                next.ValueKind == JsonValueKind.String && Uri.TryCreate(next.GetString(), UriKind.Absolute, out var uri) ? uri : null;
        }
        return ids;
    }

    /// <summary>Sets the requested track like state for the specified account</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="trackId">Identifier of the target track</param>
    /// <param name="liked">Whether the item should be liked</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>A task representing the track like update</returns>
    /// <exception cref="SoundCloudException">The session cannot update track likes</exception>
    /// <exception cref="ArgumentOutOfRangeException">The track identifier is not positive</exception>
    public async Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default)
    {
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.like"));
        if (userId <= 0 || trackId <= 0) throw new ArgumentOutOfRangeException(nameof(trackId));
        if (BrowserTransport is { } browser)
        {
            await browser.SetLikedAsync(userId, trackId, liked, cancellationToken);
            return;
        }
        if (RequireBrowserTransport) throw new SoundCloudException(UiText.Get("soundcloud.browser.disconnected"));
        // Compatibility for standalone HTTP consumers; Pookie always attaches its browser.
        using var document = await GetJsonAsync(Api($"users/{userId}/track_likes/{trackId}"), cancellationToken, liked ? HttpMethod.Put : HttpMethod.Delete).ConfigureAwait(false);
    }

    /// <summary>Follows a track page's continuation URL</summary>
    /// <param name="nextHref">Continuation link returned by the previous page</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>Next page of tracks</returns>
    /// <exception cref="SoundCloudException">The continuation link is invalid</exception>
    public async Task<TrackPage> GetNextPageAsync(string nextHref, CancellationToken cancellationToken = default)
    {

        if (!Uri.TryCreate(nextHref, UriKind.Absolute, out var uri) || !IsApiUri(uri)) throw new SoundCloudException(UiText.Get("pagination.next.invalidUrl"));
        using var document = await GetJsonAsync(uri, cancellationToken);
        return await ReadTracksAsync(document.RootElement, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Optional anonymous lookup of confirmed Go+ IDs for a page before returning track metadata</summary>
    public Func<long[], CancellationToken, Task<long[]>>? RegionalGoPlusLookup
    {
        get => goPlus.Lookup;
        set => goPlus.Lookup = value;
    }

    /// <summary>Looks up explicit paid and free tiers, leaving unreported recordings unknown</summary>
    public Func<long[], CancellationToken, Task<(long[] Paid, long[] Free)>>? RegionalTierLookup
    {
        get => goPlus.TierLookup;
        set => goPlus.TierLookup = value;
    }

    /// <summary>Forgets previously confirmed Go+ track IDs in memory and on disk</summary>
    /// <param name="token">Signals cancellation of the cache clear</param>
    /// <returns>A task that completes after the cache is cleared</returns>
    public Task ClearGoPlusCacheAsync(CancellationToken token = default) => goPlus.ClearAsync(GoPlusCacheDirectory, token);

    private async Task<SoundCloudTrack> WithTierAsync(SoundCloudTrack track, CancellationToken token)
    {
        SoundCloudTrack[] tracks = [track];
        await goPlus.ApplyAsync(GoPlusCacheDirectory, tracks, token).ConfigureAwait(false);
        return tracks[0];
    }

    private async Task<TrackPage> ReadTracksAsync(JsonElement root, CancellationToken token)
    {
        var page = ParsePage(root);
        await goPlus.ApplyAsync(GoPlusCacheDirectory, page.Tracks, token).ConfigureAwait(false);
        return page;
    }

    private async Task<LibraryPage> WithTiersAsync(LibraryPage page, CancellationToken token)
    {
        await ApplyTiersAsync(page.Items, item => item.Track, (item, track) => item with { Track = track }, token)
            .ConfigureAwait(false);
        return page;
    }

    private async Task ApplyTiersAsync<T>(T[] items, Func<T, SoundCloudTrack?> select,
        Func<T, SoundCloudTrack, T> replace, CancellationToken token)
    {
        var tracks = items.Select(select).OfType<SoundCloudTrack>().ToArray();
        await goPlus.ApplyAsync(GoPlusCacheDirectory, tracks, token).ConfigureAwait(false);
        var index = 0;
        for (var i = 0; i < items.Length; i++)
        {
            if (select(items[i]) is not { } original) continue;
            var track = tracks[index++];
            if (!ReferenceEquals(track, original)) items[i] = replace(items[i], track);
        }
    }

    /// <summary>Parses a track collection and its continuation link</summary>
    /// <param name="root">Root JSON element of the response</param>
    /// <returns>Parsed tracks and continuation link</returns>
    public static TrackPage ParsePage(JsonElement root)
    {
        var collection = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("collection");
        List<SoundCloudTrack> tracks = [];
        foreach (var item in collection.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var track = item.TryGetProperty("track", out var nested) ? nested :
                item.TryGetProperty("origin", out nested) ? nested : item;
            if (track.ValueKind != JsonValueKind.Object || !track.TryGetProperty("title", out _) || track.TryGetProperty("tracks", out _)) continue;
            var parsed = track.Deserialize(SoundCloudJson.Default.SoundCloudTrack);
            if (parsed is { Id: > 0 }) tracks.Add(parsed);
        }
        var next = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("next_href", out var href) && href.ValueKind == JsonValueKind.String ? href.GetString() : null;
        return new(tracks.ToArray(), next);
    }

    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">The recording could not be loaded</exception>
    public Task<SoundCloudTrack> GetTrackAsync(long id, CancellationToken cancellationToken = default) =>
        ReadTrackAsync(id, false, cancellationToken);

    internal async Task<SoundCloudTrack> ReadTrackAsync(long id, bool playback, CancellationToken cancellationToken)
    {
        using var document = await GetJsonAsync(Api($"tracks/{id}"), cancellationToken).ConfigureAwait(false);
        var track = document.RootElement.Deserialize(SoundCloudJson.Default.SoundCloudTrack) ?? throw new SoundCloudException(UiText.Get("track.readFailed"));
        if (track.Id != id) throw new SoundCloudException(UiText.Get("audio.resolver.trackMismatch"));
        SoundCloudTrack[] tracks = [track];
        await goPlus.ApplyAsync(GoPlusCacheDirectory, tracks, cancellationToken, playback).ConfigureAwait(false);
        return tracks[0];
    }

    /// <summary>Resolves a SoundCloud link to track metadata</summary>
    /// <param name="url">Address of the resource to load</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>Individual recording addressed by the link</returns>
    /// <exception cref="SoundCloudException">The link does not resolve to a readable individual track</exception>
    public async Task<SoundCloudTrack> ResolveAsync(string url, CancellationToken cancellationToken = default)
    {
        var uri = await ExpandSoundCloudUrlAsync(url, cancellationToken);
        using var document = await GetJsonAsync(Api("resolve?url=" + Uri.EscapeDataString(uri.AbsoluteUri)), cancellationToken).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("kind", out var kind) || kind.GetString() != "track") throw new SoundCloudException(UiText.Get("search.links.individualTrack"));
        var track = document.RootElement.Deserialize(SoundCloudJson.Default.SoundCloudTrack) ?? throw new SoundCloudException(UiText.Get("track.readFailed"));
        return await WithTierAsync(track, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Enumerates candidate audio encodings for the supplied track</summary>
    /// <param name="track">Recording whose available transcodings should be filtered</param>
    /// <returns>Audio formats supported by the player</returns>
    public static IEnumerable<Transcoding> PlayableTranscodings(SoundCloudTrack track) => (track.Media?.Transcodings ?? [])
        .Where(t => !t.Snipped && !t.Url.Contains("/preview", StringComparison.OrdinalIgnoreCase) &&
            t.Format?.Protocol is "progressive" or "hls")
        .OrderBy(t => t.Format!.Protocol == "progressive" ? 0 : 1)
        .ThenBy(t => t.Format!.MimeType.Contains("mpeg", StringComparison.OrdinalIgnoreCase) ? 0 : 1);

    /// <inheritdoc/>
    public async Task<SoundCloudStream?> ResolveTranscodingAsync(SoundCloudTrack track, Transcoding transcoding, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(transcoding.Url, UriKind.Absolute, out var target)) return null;
        if (!IsApiUri(target)) return null;
        var query = target.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(part => !part.StartsWith("track_authorization=", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(track.TrackAuthorization))
            query = query.Append("track_authorization=" + Uri.EscapeDataString(track.TrackAuthorization));
        target = new UriBuilder(target) { Query = string.Join('&', query) }.Uri;
        using var document = await GetJsonAsync(target, cancellationToken).ConfigureAwait(false);
        if (document.RootElement.TryGetProperty("snipped", out var snipped) && snipped.ValueKind != JsonValueKind.False) return null;
        if (!document.RootElement.TryGetProperty("url", out var value) || value.ValueKind != JsonValueKind.String ||
            !Uri.TryCreate(value.GetString(), UriKind.Absolute, out var media) || !IsMediaUri(media) ||
            media.Fragment != "" || media.AbsolutePath.Contains("preview", StringComparison.OrdinalIgnoreCase)) return null;
        var license = document.RootElement.TryGetProperty("licenseAuthToken", out var token) && token.ValueKind == JsonValueKind.String ? token.GetString() : null;
        var protocol = document.RootElement.TryGetProperty("protocol", out var actual) && actual.ValueKind == JsonValueKind.String
            ? actual.GetString() : transcoding.Format!.Protocol;
        if (protocol is not ("progressive" or "hls" or "ctr-encrypted-hls" or "cbc-encrypted-hls")) return null;
        return new(media, protocol, track.DurationSeconds) { LicenseAuthToken = license };
    }

    /// <summary>Resolves a stream for native-only consumers, optionally restricting the protocol</summary>
    /// <param name="track">Recording to open for playback</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <param name="protocol">Preferred streaming protocol</param>
    /// <returns>Playback source for the selected audio format</returns>
    public async Task<SoundCloudStream> GetStreamAsync(SoundCloudTrack track, CancellationToken cancellationToken = default, string? protocol = null) =>
        (await new SoundCloudStreamResolver(this).ResolveAsync(track.Id, cancellationToken,
            protocol == null ? ["progressive", "hls"] : [protocol])).Stream;
}
