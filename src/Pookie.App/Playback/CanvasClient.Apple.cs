using System.Net;
using System.Text.Json;
using Pookie.Lyrics;

namespace Pookie.App.Playback;

internal sealed partial class CanvasClient
{
    private const string AppleMediaHost = "mvod.itunes.apple.com";
    private long appleRetryAt;

    private async Task<byte[]?> MotionArtworkAsync(LyricsIdentity track, string query, CancellationToken token)
    {
        if (Environment.TickCount64 < Volatile.Read(ref appleRetryAt)) return null;
        var country = query.Any(c => c is >= 'А' and <= 'я' or 'ё' or 'Ё') ? "ru" : "us";
        // Look up the song first. Album titles alone can match unrelated releases.
        var search = $"https://itunes.apple.com/search?country={country}&media=music&entity=song&limit=12&term={Uri.EscapeDataString(query)}";
        using var response = await http.GetAsync(search, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var delay = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(2);
            Volatile.Write(ref appleRetryAt, Environment.TickCount64 + (long)delay.TotalMilliseconds);
        }
        if (!response.IsSuccessStatusCode) return null;
        await response.Content.LoadIntoBufferAsync(512 * 1024, token).ConfigureAwait(false);
        try
        {
            using var results = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
            if (!Property(results.RootElement, "results", out var items) || items.ValueKind != JsonValueKind.Array) return null;
            var checkedAlbums = new HashSet<long>();
            foreach (var item in items.EnumerateArray())
            {
                if (Text(item, "kind") != "song" || !Property(item, "collectionId", out var id) ||
                    id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var album) || album <= 0 ||
                    !Property(item, "trackTimeMillis", out var ms) || ms.ValueKind != JsonValueKind.Number ||
                    !ms.TryGetInt32(out var duration) || Math.Abs(track.Duration - duration / 1000d) > 2) continue;
                var artist = Text(item, "artistName");
                var expected = track.Queries()[0].Artist;
                if (SameTransliteratedArtist(expected, artist) || SameTransliteratedArtist(artist, expected)) artist = expected;
                if (!LyricsMatcher.IsExact(track, new LyricsCandidate
                    { ArtistName = artist, TrackName = Text(item, "trackName"), Duration = duration / 1000d }) ||
                    !checkedAlbums.Add(album)) continue;
                if (await AlbumLoopAsync(country, album, token).ConfigureAwait(false) is { } clip) return clip;
                if (checkedAlbums.Count == 2) break;
            }
        }
        catch (JsonException) { }
        return null;
    }

    private async Task<byte[]?> AlbumLoopAsync(string country, long album, CancellationToken token)
    {
        var url = new Uri($"https://music.apple.com/{country}/album/{album}");
        using var page = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        string? html;
        if (page.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect)
        {
            // Apple adds the album slug. Allow only the same album in the same storefront.
            if (page.Headers.Location is not { IsAbsoluteUri: true, Scheme: "https", Host: "music.apple.com",
                    IsDefaultPort: true, UserInfo.Length: 0 } location ||
                !location.AbsolutePath.StartsWith($"/{country}/album/", StringComparison.Ordinal) ||
                !location.AbsolutePath.EndsWith($"/{album}", StringComparison.Ordinal)) return null;
            using var canonical = await http.GetAsync(location, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            html = await ReadTextAsync(canonical, 2 * 1024 * 1024, token).ConfigureAwait(false);
        }
        else html = await ReadTextAsync(page, 2 * 1024 * 1024, token).ConfigureAwait(false);
        if (html == null || CoverManifest(html) is not { } master) return null;

        // Only resolve a single small, unencrypted, self-contained MP4. Never
        // hand the player a playlist or let the decoder follow network URLs.
        using var variants = await http.GetAsync(master, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        var playlist = await ReadTextAsync(variants, 128 * 1024, token).ConfigureAwait(false);
        if (playlist == null || SmallVideo(playlist, master) is not { } media) return null;
        using var stream = await http.GetAsync(media, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        var index = await ReadTextAsync(stream, 128 * 1024, token).ConfigureAwait(false);
        if (index == null || !index.Contains("#EXT-X-ENDLIST", StringComparison.Ordinal) ||
            index.Contains("#EXT-X-KEY", StringComparison.Ordinal)) return null;
        var files = index.Split('\n', StringSplitOptions.TrimEntries).Where(line => line.Length > 0 && line[0] != '#')
            .Distinct(StringComparer.Ordinal).Take(2).ToArray();
        if (files is not [var file] || !index.Contains($"#EXT-X-MAP:URI=\"{file}\"", StringComparison.Ordinal) ||
            AppleAsset(media, file, ".mp4") is not { } video) return null;
        return await DownloadAsync(video, token).ConfigureAwait(false);
    }

    private static async Task<string?> ReadTextAsync(HttpResponseMessage response, int limit, CancellationToken token)
    {
        if (response.StatusCode != HttpStatusCode.OK) return null;
        await response.Content.LoadIntoBufferAsync(limit, token).ConfigureAwait(false);
        return System.Text.Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
    }

    private static Uri? CoverManifest(string html)
    {
        // Restrict discovery to the cover. Recommendations and video previews
        // further down the page can point to a different song.
        var at = html.IndexOf("<amp-ambient-video ", StringComparison.Ordinal);
        if (at < 0) return null;
        var end = html.IndexOf('>', at);
        if (end <= at || end - at > 4096) return null;
        var element = html[at..end];
        var start = element.IndexOf(" src=\"", StringComparison.Ordinal);
        if (!element.Contains("editorial-video--cover", StringComparison.Ordinal) || start < 0) return null;
        start += 6;
        var stop = element.IndexOf('"', start);
        return stop > start ? AppleAsset(null, element[start..stop], ".m3u8") : null;
    }

    private static Uri? SmallVideo(string master, Uri origin)
    {
        var lines = master.Split('\n', StringSplitOptions.TrimEntries);
        int smallest = 721;
        Uri? selected = null;
        for (var i = 0; i + 1 < lines.Length; i++)
        {
            var line = lines[i];
            if (!line.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal) ||
                !line.Contains("CODECS=\"avc1.", StringComparison.Ordinal)) continue;
            var field = line.IndexOf("RESOLUTION=", StringComparison.Ordinal);
            if (field < 0) continue;
            var size = line[(field + 11)..].Split(',')[0].Split('x');
            if (size.Length != 2 || !int.TryParse(size[0], out var width) || !int.TryParse(size[1], out var height) ||
                width < 128 || width > height || height >= smallest || AppleAsset(origin, lines[i + 1], ".m3u8") is not { } url) continue;
            smallest = height;
            selected = url;
        }
        return selected;
    }

    private static Uri? AppleAsset(Uri? origin, string path, string extension) =>
        Uri.TryCreate(origin, path, out var url) &&
        url is { Scheme: "https", Host: AppleMediaHost, IsDefaultPort: true, UserInfo.Length: 0, Fragment.Length: 0 } &&
        url.AbsolutePath.StartsWith("/itunes-assets/HLSMusic", StringComparison.Ordinal) &&
        url.AbsolutePath.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? url : null;
}
