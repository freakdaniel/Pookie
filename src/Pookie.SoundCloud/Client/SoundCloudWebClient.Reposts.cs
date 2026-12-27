using Pookie.Localization;
namespace Pookie.SoundCloud;

public sealed partial class SoundCloudWebClient
{
    /// <summary>Collects the signed-in user's reposted track IDs</summary>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Identifiers of tracks reposted by the account</returns>
    /// <exception cref="SoundCloudException">Authorization is missing or the repost data is invalid</exception>
    public async Task<HashSet<long>> GetRepostedIdsAsync(CancellationToken token = default)
    {
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.reposts"));
        var ids = new HashSet<long>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        Uri? target = Api("me/track_reposts/ids?limit=200&linked_partitioning=1");
        for (var page = 0; target != null; page++)
        {
            if (page >= 1000 || !BrowserRequestCommand.IsReadUrl(target.AbsoluteUri) ||
                target.AbsolutePath != "/me/track_reposts/ids" || !seen.Add(target.AbsoluteUri))
                throw new SoundCloudException(UiText.Get("reposts.page.invalidUrl"));
            using var document = await GetJsonAsync(target, token);
            var root = document.RootElement;
            var collection = root.ValueKind == System.Text.Json.JsonValueKind.Array ? root : root.GetProperty("collection");
            AddCollectionIds(collection, ids);
            target = null;
            if (root.ValueKind == System.Text.Json.JsonValueKind.Object && root.TryGetProperty("next_href", out var next) &&
                next.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                if (!Uri.TryCreate(next.GetString(), UriKind.Absolute, out var uri)) throw new SoundCloudException(UiText.Get("reposts.page.invalidUrl"));
                target = uri;
            }
        }
        return ids;
    }

    /// <summary>Adds or removes the signed-in user's track repost</summary>
    /// <param name="trackId">Identifier of the target track</param>
    /// <param name="reposted">Whether the item should be reposted</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>A task representing the track repost update</returns>
    /// <exception cref="SoundCloudException">The session cannot update track reposts</exception>
    /// <exception cref="ArgumentOutOfRangeException">The track identifier is outside the range 1 to 9,007,199,254,740,991</exception>
    public async Task SetRepostedAsync(long trackId, bool reposted, CancellationToken token = default)
    {
        ValidateDetailTrackId(trackId);
        if (Session == null) throw new SoundCloudException(UiText.Get("auth.required.repost"));
        if (BrowserTransport is { } browser) { await browser.SetRepostedAsync(trackId, reposted, token); return; }
        if (RequireBrowserTransport) throw new SoundCloudException(UiText.Get("soundcloud.browser.disconnected"));
        using var document = await GetJsonAsync(Api($"me/track_reposts/{trackId}"), token, reposted ? HttpMethod.Put : HttpMethod.Delete);
    }
}
