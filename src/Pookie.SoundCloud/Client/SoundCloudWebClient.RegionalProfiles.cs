using Pookie.Localization;
using System.Text.Json;

namespace Pookie.SoundCloud;

public sealed partial class SoundCloudWebClient
{
    private static bool HasTier(SoundCloudTrack? track) =>
        track?.MonetizationModel is "SUB_HIGH_TIER" or "AD_SUPPORTED" or "BLACKBOX" or "SUB_MID_TIER";

    private static bool NeedsRegionalPage(LibraryPage page, int visible, bool first, long count, string section)
    {
        if (section == "albums")
        {
            // Album offsets advance by the unfiltered batch size, including a hidden final batch.
            return visible < 30 && (!first || page.NextHref != null || count > visible) &&
                !page.Items.Any(item => item.Playlist?.Tracks.Any(HasTier) == true);
        }
        // A filtered batch still advances the cursor, even when every upload was omitted.
        if (page.NextHref != null) return visible < 30 && !page.Items.Any(item => HasTier(item.Track));
        return first && visible < Math.Min(count, 30);
    }

    private async Task<(LibraryPage Page, JsonElement? Regional)> CompleteProfilePageAsync(
        LibraryPage local, string path, string? cursor, int visible, string section, CancellationToken token)
    {
        if (RegionalProfileLookup is { } lookup && PublicProfileUri(path, cursor) is { } uri)
        {
            try
            {
                var root = await lookup(uri, visible, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (root is { ValueKind: JsonValueKind.Object } page && page.TryGetProperty("collection", out var rows) &&
                    rows.ValueKind == JsonValueKind.Array && rows.GetArrayLength() > visible)
                {
                    var merged = MergeProfilePage(local, page, path, section);
                    if (merged.Items.Length > local.Items.Length) return (merged, page);
                }
            }
            catch (Exception error) when (error is HttpRequestException or IOException or JsonException or SoundCloudException or OperationCanceledException or TimeoutException)
            {
                token.ThrowIfCancellationRequested();
                if (local.Items.Length == 0) throw new SoundCloudException(UiText.Get("profile.unavailable"));
                return (local with { RegionalLookupFailed = true }, null);
            }
        }
        token.ThrowIfCancellationRequested();
        // The public counter includes ordinary playlists, so an empty Albums tab can be legitimate.
        if (local.Items.Length == 0 && (section != "albums" || local.NextHref != null)) throw new SoundCloudException(UiText.Get("profile.unavailable"));
        return (local, null);
    }

    // Only the offset crosses transports. Never forward a session's continuation URL.
    private static Uri? PublicProfileUri(string path, string? cursor)
    {
        var first = Api(path + "?limit=30&linked_partitioning=1");
        if (cursor == null) return first;
        if (!BrowserRequestCommand.IsReadUrl(cursor) || !Uri.TryCreate(cursor, UriKind.Absolute, out var uri) ||
            uri.AbsolutePath != first.AbsolutePath) return null;
        var part = uri.Query.TrimStart('?').Split('&').FirstOrDefault(p => p.StartsWith("offset=", StringComparison.Ordinal));
        if (part == null) return null;
        var offset = Uri.UnescapeDataString(part[7..]);
        if (offset.Length is 0 or > 256 || offset.Any(c => !char.IsAsciiLetterOrDigit(c) && !"_-.:,".Contains(c))) return null;
        return new Uri(first.AbsoluteUri + "&offset=" + Uri.EscapeDataString(offset));
    }

    private static LibraryPage MergeProfilePage(LibraryPage local, JsonElement root, string path, string section)
    {
        var regional = LibraryData.Parse(root);
        var existing = local.Items.ToDictionary(item => item.Key);
        var items = new List<LibraryItem>();
        foreach (var item in regional.Items)
        {
            if (existing.Remove(item.Key, out var original))
            {
                if (original.Track is { MonetizationModel: null or "" or "NOT_APPLICABLE" } track &&
                    item.Track is { } remote && HasTier(remote))
                    original = original with { Track = track with { MonetizationModel = remote.MonetizationModel } };
                items.Add(original);
            }
            else if (section != "albums" && item.Track is { Sharing: null or "public" } added)
                items.Add(item with { Track = MetadataOnly(added) });
            else if (section is "activity" or "albums" && item.Playlist is { IsPrivate: false, SecretToken: null } playlist)
                items.Add(item with { Playlist = playlist with
                {
                    FromRegionalProfile = true,
                    Tracks = playlist.Tracks.Select(MetadataOnly).ToArray()
                } });
        }
        // Preserve local-only publications in order relative to the next shared entry.
        var insert = items.Count;
        for (var i = local.Items.Length - 1; i >= 0 && existing.Count > 0; i--)
        {
            var item = local.Items[i];
            if (existing.Remove(item.Key)) items.Insert(insert, item);
            else insert = items.FindIndex(row => row.Key == item.Key);
        }
        var next = local.NextHref ?? (regional.NextHref == null ? null : PublicProfileUri(path, regional.NextHref)?.AbsoluteUri);
        return new(items.ToArray(), next);

        static SoundCloudTrack MetadataOnly(SoundCloudTrack track) =>
            track with { TrackAuthorization = null, Media = null, Access = null, Policy = null };
    }
}
