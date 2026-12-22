using Pookie.Localization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pookie.SoundCloud;

/// <summary>Provides SoundCloud library, playback and account operations for one session.</summary>
/// <param name="http">HTTP client used for service requests.</param>
public sealed partial class SoundCloudWebClient(HttpClient http) : ISoundCloudPlaybackSource
{
    /// <summary>Browser identification used when a session supplies no user agent.</summary>
    public const string DefaultUserAgent = "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/134.0.0.0 Safari/537.36";
    private readonly SemaphoreSlim discoveryGate = new(1, 1);
    private string? anonymousClientId;
    /// <summary>Reuses a public web client ID so anonymous transports can skip homepage discovery.</summary>
    public SoundCloudWebClient(HttpClient http, string publicClientId) : this(http)
    {
        if (string.IsNullOrEmpty(publicClientId) || publicClientId.Length > 128 || !publicClientId.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException(UiText.Get("soundcloud.client.invalidId"), nameof(publicClientId));
        anonymousClientId = publicClientId;
    }
    /// <summary>Account context for authenticated calls. Null permits anonymous access where supported.</summary>
    public WebSession? Session { get; set; }
    /// <summary>Adapter used for session-specific web requests and mutations.</summary>
    public ISoundCloudTransport? Transport { get; set; }
    /// <summary>Prevents authenticated requests from falling back to an unconfigured transport.</summary>
    public bool RequireSessionTransport { get; init; }
    /// <summary>Compatibility alias for <see cref="Transport"/>.</summary>
    public ISoundCloudTransport? BrowserTransport { get => Transport; set => Transport = value; }
    /// <summary>Compatibility alias for <see cref="RequireSessionTransport"/>.</summary>
    public bool RequireBrowserTransport { get => RequireSessionTransport; init => RequireSessionTransport = value; }

    [GeneratedRegex("\"hydratable\"\\s*:\\s*\"apiClient\"\\s*,\\s*\"data\"\\s*:\\s*\\{\\s*\"id\"\\s*:\\s*\"([A-Za-z0-9]+)\"")]
    private static partial Regex ClientIdPattern();

    /// <summary>Reads the public client identifier from page markup, or returns null when absent.</summary>
    public static string? ExtractClientId(string html)
    {
        var match = ClientIdPattern().Match(html);
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>Tests for the HTTPS API host on its default port without embedded credentials.</summary>
    public static bool IsApiUri(Uri uri) => uri.Scheme == "https" && uri.Host == "api-v2.soundcloud.com" && uri.Port == 443 && uri.UserInfo == "";
    /// <summary>Tests whether the address belongs to an allowed HTTPS media host.</summary>
    public static bool IsMediaUri(Uri uri) => uri.Scheme == "https" &&
        (uri.Host == "sndcdn.com" || uri.Host.EndsWith(".sndcdn.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host == "playback.media-streaming.soundcloud.cloud") && uri.Port == 443 && uri.UserInfo == "";
    /// <summary>Accepts media URLs without a fragment for playback.</summary>
    public static bool IsPlaybackUri(Uri uri) => uri.Fragment == "" && IsMediaUri(uri);

    /// <summary>Gets the web client identifier, discovering it when no cached value is available.</summary>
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
            throw new SoundCloudException(message, (int)response.StatusCode);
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

    /// <summary>Fetches the profile associated with the current session.</summary>
    public async Task<SoundCloudUser> GetMeAsync(CancellationToken cancellationToken = default)
    {
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.signInFirst"));
        using var document = await GetJsonAsync(Api("me"), cancellationToken).ConfigureAwait(false);
        return document.RootElement.Deserialize(SoundCloudJson.Default.SoundCloudUser) ?? throw new SoundCloudException(UiText.Get("profile.readFailed"));
    }

    /// <summary>Returns the first page of tracks matching the query.</summary>
    public async Task<TrackPage> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        using var document = await GetJsonAsync(Api("search/tracks?q=" + Uri.EscapeDataString(query.Trim()) + "&limit=30&linked_partitioning=1"), cancellationToken).ConfigureAwait(false);
        return ParsePage(document.RootElement);
    }

    /// <summary>Returns the first page of tracks liked by the specified user.</summary>
    public async Task<TrackPage> GetLikesAsync(long userId, CancellationToken cancellationToken = default)
    {
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.likes"));

        using var document = await GetJsonAsync(Api($"users/{userId}/likes?limit=30&linked_partitioning=1"), cancellationToken).ConfigureAwait(false);
        return ParsePage(document.RootElement);
    }

    /// <summary>Opens the requested library section for the specified account.</summary>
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

    /// <summary>Follows the continuation URL from a library page.</summary>
    public async Task<LibraryPage> GetLibraryNextAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!BrowserRequestCommand.IsReadUrl(url)) throw new SoundCloudException(UiText.Get("library.page.invalidUrl"));
        using var document = await GetJsonAsync(new Uri(url), cancellationToken).ConfigureAwait(false);
        return await ParseLibraryAsync(document.RootElement, cancellationToken).ConfigureAwait(false);
    }

    private async Task<LibraryPage> ParseLibraryAsync(JsonElement root, CancellationToken cancellationToken)
    {
        var parsed = LibraryData.Parse(root);
        var collection = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("collection");
        var ids = collection.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("track_id", out _))
            .Select(e => e.GetProperty("track_id")).Where(e => e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out _))
            .Select(e => e.GetInt64()).Where(id => id > 0 && !parsed.Items.Any(i => i.Track?.Id == id)).Distinct().ToArray();
        if (ids.Length == 0) return await EnrichLibraryAsync(parsed, cancellationToken);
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
            else ordered.AddRange(LibraryData.Parse(JsonSerializer.SerializeToElement(new[] { entry }, SoundCloudJson.Default.JsonElementArray)).Items);
        }
        return await EnrichLibraryAsync(new(ordered.DistinctBy(item => item.Key).ToArray(), parsed.NextHref), cancellationToken);
    }

    /// <summary>Returns the tracks from a resolved library collection.</summary>
    public async Task<TrackPage> GetCollectionTracksAsync(LibraryItem item, CancellationToken cancellationToken = default) =>
        (await GetCollectionDetailAsync(item, cancellationToken)).Tracks;

    /// <summary>Resolves collection metadata and its track page together.</summary>
    public async Task<CollectionDetail> GetCollectionDetailAsync(LibraryItem item, CancellationToken cancellationToken = default)
    {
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
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("tracks", out _)) return new(item, ParsePage(root));
        var detail = LibraryData.ParsePlaylist(root, knownOwner: item.Playlist?.User);
        if (detail.IsPrivate && secret != null && PlaylistSharing.Token(detail) == null)
            detail = detail with { SecretToken = secret };
        item = LibraryData.FromPlaylist(detail) with { Key = item.Key };
        var complete = detail.Tracks.Where(track => track is { Id: > 0 }).ToArray();
        var missing = complete.Where(t => string.IsNullOrEmpty(t.Title)).Select(t => t.Id).Distinct().ToArray();
        var resolved = new Dictionary<long, SoundCloudTrack>(missing.Length);
        foreach (var batch in missing.Chunk(50))
        {
            using var json = await GetJsonAsync(Api("tracks?ids=" + string.Join(',', batch)), cancellationToken).ConfigureAwait(false);
            foreach (var track in ParsePage(json.RootElement).Tracks) resolved[track.Id] = track;
        }
        return new(item, new(complete.Select(t => resolved.GetValueOrDefault(t.Id) ?? t).Where(t => !string.IsNullOrEmpty(t.Title)).ToArray(), null));
    }

    /// <summary>Reads tracks from the signed-in user's stream.</summary>
    public async Task<TrackPage> GetFeedAsync(CancellationToken cancellationToken = default)
    {
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.feed"));
        using var document = await GetJsonAsync(Api("stream?limit=30&linked_partitioning=1"), cancellationToken).ConfigureAwait(false);
        return ParsePage(document.RootElement);
    }

    /// <summary>Collects the signed-in user's liked track IDs for membership checks.</summary>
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

    /// <summary>Sets the requested track like state for the specified account.</summary>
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

    /// <summary>Follows a track page's continuation URL.</summary>
    public async Task<TrackPage> GetNextPageAsync(string nextHref, CancellationToken cancellationToken = default)
    {

        if (!Uri.TryCreate(nextHref, UriKind.Absolute, out var uri) || !IsApiUri(uri)) throw new SoundCloudException(UiText.Get("pagination.next.invalidUrl"));
        using var document = await GetJsonAsync(uri, cancellationToken);
        return ParsePage(document.RootElement);
    }

    /// <summary>Parses a track collection and its continuation link.</summary>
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
    public async Task<SoundCloudTrack> GetTrackAsync(long id, CancellationToken cancellationToken = default)
    {
        using var document = await GetJsonAsync(Api($"tracks/{id}"), cancellationToken).ConfigureAwait(false);
        var track = document.RootElement.Deserialize(SoundCloudJson.Default.SoundCloudTrack) ?? throw new SoundCloudException(UiText.Get("track.readFailed"));
        return track;
    }

    /// <summary>Resolves a SoundCloud link to track metadata.</summary>
    public async Task<SoundCloudTrack> ResolveAsync(string url, CancellationToken cancellationToken = default)
    {
        var uri = await ExpandSoundCloudUrlAsync(url, cancellationToken);
        using var document = await GetJsonAsync(Api("resolve?url=" + Uri.EscapeDataString(uri.AbsoluteUri)), cancellationToken).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("kind", out var kind) || kind.GetString() != "track") throw new SoundCloudException(UiText.Get("search.links.individualTrack"));
        return document.RootElement.Deserialize(SoundCloudJson.Default.SoundCloudTrack) ?? throw new SoundCloudException(UiText.Get("track.readFailed"));
    }

    /// <summary>Enumerates candidate audio encodings for the supplied track.</summary>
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

    /// <summary>Resolves a stream for native-only consumers, optionally restricting the protocol.</summary>
    public async Task<SoundCloudStream> GetStreamAsync(SoundCloudTrack track, CancellationToken cancellationToken = default, string? protocol = null) =>
        (await new SoundCloudStreamResolver(this).ResolveAsync(track.Id, cancellationToken,
            protocol == null ? ["progressive", "hls"] : [protocol])).Stream;
}
