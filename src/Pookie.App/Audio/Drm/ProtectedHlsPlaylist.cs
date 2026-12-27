using Pookie.Localization;
using System.Globalization;

namespace Pookie.Audio;

internal sealed class DrmPlaybackException(string message) : InvalidOperationException(message);

internal sealed record ProtectedHlsPlaylist(Uri Initialization, byte[] InitData, HlsSegment[] Segments, double Duration)
{
    private const string Widevine = "urn:uuid:edef8ba9-79d6-4ace-a3c8-27dcd51d21ed";
    private const string PlayReady = "urn:uuid:9a04f079-9840-4286-ab92-e65be0885f95";
    /// <summary>Parses a media playlist and validates segment locations relative to its origin</summary>
    /// <param name="text">Media playlist contents</param>
    /// <param name="origin">Base address for relative segment links</param>
    /// <param name="allowed">Tests whether a requested media address is permitted</param>
    /// <param name="playReady">Whether to expect PlayReady metadata</param>
    /// <returns>Validated playlist with protection metadata</returns>
    public static ProtectedHlsPlaylist Parse(string text, Uri origin, Func<Uri, bool> allowed, bool playReady = false) =>
        ParseCore(text, origin, allowed, playReady, browser: false);

    // MediaSource cannot switch renditions or timelines in this player.
    internal static ProtectedHlsPlaylist ParseBrowser(string text, Uri origin, Func<Uri, bool> allowed) =>
        ParseCore(text.TrimStart(), origin, allowed, playReady: false, browser: true);

    private static ProtectedHlsPlaylist ParseCore(string text, Uri origin, Func<Uri, bool> allowed, bool playReady, bool browser)
    {
        if (!text.TrimStart('\uFEFF').StartsWith("#EXTM3U", StringComparison.Ordinal)) throw Invalid();
        Uri? initialization = null;
        byte[]? initData = null;
        string? browserInit = null;
        var segments = new List<HlsSegment>();
        double duration = 0, start = 0;
        var complete = false;
        foreach (var line in text.Split('\n').Select(line => line.Trim()))
        {
            if (browser && (line is "#EXT-X-STREAM-INF" or "#EXT-X-BYTERANGE" or "#EXT-X-DISCONTINUITY" ||
                line.StartsWith("#EXT-X-DISCONTINUITY:", StringComparison.Ordinal))) throw Invalid();
            if (line.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal) || line.StartsWith("#EXT-X-BYTERANGE:", StringComparison.Ordinal))
                throw new DrmPlaybackException(UiText.Get("drm.hls.singleStreamRequired"));
            if (line.StartsWith("#EXT-X-MAP:", StringComparison.Ordinal))
            {
                var attributes = Attributes(line[11..]);
                if (attributes.ContainsKey("BYTERANGE") || !attributes.TryGetValue("URI", out var map) || browser && map.Length == 0 ||
                    !Uri.TryCreate(origin, map, out var uri) || !allowed(uri) || initialization != null && initialization != uri) throw Invalid();
                initialization = uri;
            }
            else if (line.StartsWith("#EXT-X-KEY:", StringComparison.Ordinal))
            {
                var attributes = Attributes(line[11..]);
                if (!attributes.TryGetValue("KEYFORMAT", out var format) && !browser) throw Invalid();
                if (playReady ? format is not (PlayReady or "com.microsoft.playready") : format != Widevine) continue;
                if (!attributes.TryGetValue("METHOD", out var method) || method is not ("SAMPLE-AES" or "SAMPLE-AES-CTR") ||
                    !attributes.TryGetValue("URI", out var data) || !data.StartsWith("data:", StringComparison.Ordinal) ||
                    data.Length > 90000) throw Invalid();
                if (browser && browserInit != null && browserInit != data) throw Invalid();
                browserInit = data;
                var comma = data.IndexOf(',');
                if (comma < 0 || !data[..comma].EndsWith(";base64", StringComparison.Ordinal)) throw Invalid();
                byte[] parsed;
                try { parsed = Convert.FromBase64String(data[(comma + 1)..]); }
                catch (FormatException) { throw Invalid(); }
                if (parsed.Length is < 32 or > 65536 || initData != null && !initData.AsSpan().SequenceEqual(parsed)) throw Invalid();
                initData = parsed;
            }
            else if (line.StartsWith("#EXTINF:", StringComparison.Ordinal))
            {
                if (!double.TryParse(line[8..].Split(',')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out duration) ||
                    !double.IsFinite(duration) || duration <= 0 || duration > 300) throw Invalid();
            }
            else if (line == "#EXT-X-ENDLIST") complete = true;
            else if (line.Length > 0 && !line.StartsWith('#'))
            {
                if (duration <= 0 || !Uri.TryCreate(origin, line, out var uri) || !allowed(uri) || segments.Count >= 10000) throw Invalid();
                segments.Add(new(uri, start, duration, null, null)); start += duration; duration = 0;
            }
        }
        if (!complete || initialization == null || initData == null || segments.Count == 0 || browser && start > 86400) throw Invalid();
        return new(initialization, initData, segments.ToArray(), start);
    }

    internal static Dictionary<string, string> Attributes(string line)
    {
        try { return HlsAttributes.Parse(line); }
        catch (InvalidOperationException) { throw Invalid(); }
    }
    private static DrmPlaybackException Invalid() => new(UiText.Get("drm.hls.invalidProtectedPlaylist"));
}
