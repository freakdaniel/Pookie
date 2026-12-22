using Pookie.Lyrics;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Derives provider metadata and determines whether timestamps match the available recording.</summary>
internal static class TrackLyrics
{
    internal static LyricsIdentity Identify(SoundCloudTrack track)
    {
        var full = track.FullDuration > 0 ? track.FullDuration / 1000d : track.DurationSeconds;
        var timing = !(track.FullDuration > track.Duration + 2000 ||
            track.Media?.Transcodings is { Length: > 0 } transcodings && transcodings.All(item => item.Snipped));
        var artist = string.IsNullOrWhiteSpace(track.PublisherMetadata?.Artist) ? track.Author : track.PublisherMetadata.Artist;
        return new(track.Id, track.Title, artist, full, track.PublisherMetadata?.AlbumTitle, timing)
        { Isrc = LrcRedSearch.NormalizeIsrc(track.PublisherMetadata?.Isrc) };
    }
}
