using Pookie.Lyrics;
using Pookie.SoundCloud;

namespace Pookie.App;

internal static class LyricSearchOrdering
{
    internal static LibraryPage Merge(LibraryPage regular, LyricSearchMatch[] matches, string query)
    {
        if (matches.Length == 0) return regular;
        var normalized = LyricsMatcher.Normalize(query);
        bool ExplicitArtistOrEntity(LibraryItem item)
        {
            if (item.Track is not { } track) return LyricsMatcher.Normalize(item.Title) == normalized;
            var artist = track.PublisherMetadata?.Artist ?? track.Author;
            return LyricsMatcher.Normalize(artist + " " + track.Title) == normalized ||
                LyricsMatcher.Normalize(track.Title + " " + artist) == normalized;
        }

        var byKey = regular.Items.DistinctBy(item => item.Key).ToDictionary(item => item.Key);
        var lyricItems = matches.Select(match => byKey.GetValueOrDefault(match.Item.Key) ?? match.Item).ToArray();
        var lyricKeys = lyricItems.Select(item => item.Key).ToHashSet();
        var topTracks = regular.Items.Where(item => item.Track != null && LyricsMatcher.Normalize(item.Title) == normalized);
        // A verified lyric and an exact track title are both plausible intents. Only those
        // compete on plays, so a popular incidental keyword hit cannot take the top slot.
        if (matches[0].Phrase != LyricPhraseMatch.Unverified)
            topTracks = topTracks.Append(lyricItems[0]).OrderByDescending(item => item.Track!.PlaybackCount);
        var merged = regular.Items.Where(ExplicitArtistOrEntity)
            .Concat(topTracks).Concat(lyricItems)
            .Concat(regular.Items).DistinctBy(item => item.Key)
            .Select(item => lyricKeys.Contains(item.Key) ? item with { MatchedByLyrics = true } : item).ToArray();
        return new(merged, regular.NextHref);
    }
}
