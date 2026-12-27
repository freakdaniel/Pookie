using Pookie.Localization;
using System.Globalization;

namespace Pookie.Audio;

internal sealed record HlsInitialization(Uri Uri, long? Offset, long? Length);
internal sealed record HlsSegment(Uri Uri, double Start, double Duration, long? Offset, long? Length,
    HlsInitialization? Initialization = null);

internal sealed record HlsPlaylist(HlsSegment[] Segments, double Duration)
{
    /// <summary>Parses a media playlist and validates segment locations relative to its origin</summary>
    /// <param name="text">Media playlist contents</param>
    /// <param name="origin">Base address for relative segment links</param>
    /// <param name="allowed">Tests whether a requested media address is permitted</param>
    /// <returns>Ordered media segments with resolved addresses</returns>
    /// <exception cref="InvalidOperationException">The playlist is malformed or uses unsupported encryption</exception>
    public static HlsPlaylist Parse(string text, Uri origin, Func<Uri, bool> allowed)
    {
        if (!text.TrimStart('\uFEFF').StartsWith("#EXTM3U", StringComparison.Ordinal))
            throw new InvalidOperationException(UiText.Get("soundcloud.audio.invalidHls"));
        var segments = new List<HlsSegment>();
        double start = 0, duration = 0;
        long? offset = null, length = null;
        long nextOffset = 0;
        Uri? previousUri = null;
        var implicitOffset = false;
        var complete = false;
        HlsInitialization? initialization = null;
        foreach (var line in text.Split('\n').Select(line => line.Trim()))
        {
            if (line.StartsWith("#EXT-X-KEY:", StringComparison.Ordinal) && !line[11..].Split(',').Contains("METHOD=NONE"))
                throw new InvalidOperationException(UiText.Get("audio.hls.encryptionUnsupported"));
            if (line.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal))
                throw new InvalidOperationException(UiText.Get("audio.hls.variantUnsupported"));
            if (line.StartsWith("#EXT-X-MAP:", StringComparison.Ordinal))
            {
                var attributes = HlsAttributes.Parse(line[11..]);
                if (!attributes.TryGetValue("URI", out var map) || string.IsNullOrWhiteSpace(map) ||
                    !Uri.TryCreate(origin, map, out var uri) || !allowed(uri))
                    throw new InvalidOperationException(UiText.Get("audio.hls.invalidInitUrl"));
                long? mapOffset = null, mapLength = null;
                if (attributes.TryGetValue("BYTERANGE", out var byteRange))
                {
                    var parts = byteRange.Split('@');
                    if (parts.Length is < 1 or > 2 || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var size) ||
                        size is <= 0 or > 1024 * 1024 || parts.Length == 2 &&
                        (!long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var startOffset) || startOffset > long.MaxValue - size))
                        throw new InvalidOperationException(UiText.Get("audio.hls.invalidInitRange"));
                    mapOffset = parts.Length == 2 ? long.Parse(parts[1], CultureInfo.InvariantCulture) : 0;
                    mapLength = size;
                }
                initialization = new(uri, mapOffset, mapLength);
            }
            if (line.StartsWith("#EXTINF:", StringComparison.Ordinal))
            {
                if (!double.TryParse(line[8..].Split(',')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out duration)
                    || !double.IsFinite(duration) || duration <= 0)
                    throw new InvalidOperationException(UiText.Get("audio.hls.invalidSegmentDuration"));
            }
            else if (line.StartsWith("#EXT-X-BYTERANGE:", StringComparison.Ordinal))
            {
                var range = line[17..].Split('@');
                if (range.Length > 2 || !long.TryParse(range[0], NumberStyles.None, CultureInfo.InvariantCulture, out var size) || size <= 0)
                    throw new InvalidOperationException(UiText.Get("audio.hls.invalidRange"));
                length = size;
                implicitOffset = range.Length == 1;
                if (implicitOffset) offset = nextOffset;
                else if (long.TryParse(range[1], NumberStyles.None, CultureInfo.InvariantCulture, out var position)) offset = position;
                else throw new InvalidOperationException(UiText.Get("audio.hls.invalidRange"));
            }
            else if (line == "#EXT-X-ENDLIST") complete = true;
            else if (line.Length > 0 && !line.StartsWith('#'))
            {
                if (duration <= 0 || !Uri.TryCreate(origin, line, out var uri) || !allowed(uri)
                    || (implicitOffset && previousUri != uri))
                    throw new InvalidOperationException(UiText.Get("audio.hls.invalidSegmentUrl"));
                segments.Add(new(uri, start, duration, offset, length, initialization));
                start += duration;
                if (length != null) nextOffset = checked(offset!.Value + length.Value);
                else nextOffset = 0;
                previousUri = length != null ? uri : null;
                duration = 0; offset = null; length = null; implicitOffset = false;
                if (segments.Count > 10000) throw new InvalidOperationException(UiText.Get("audio.hls.playlistTooLarge"));
            }
        }
        if (!complete || segments.Count == 0) throw new InvalidOperationException(UiText.Get("audio.hls.incompleteTrack"));
        return new(segments.ToArray(), start);
    }
}
