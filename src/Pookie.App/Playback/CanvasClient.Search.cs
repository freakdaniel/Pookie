using System.Text.Json;
using System.Text.RegularExpressions;
using Pookie.Lyrics;

namespace Pookie.App.Playback;

internal sealed partial class CanvasClient
{
    // A shorter or reversed search term only affects retrieval. Always verify
    // the complete recording, including credits and version, before downloading.
    private sealed record CanvasQuery(string Text, LyricsIdentity Track, bool Original = false, bool Fragment = false);

    [GeneratedRegex(@"\s*(?:,|&|\bfeat\b\.?|\bft\b\.?)\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreditSeparator();

    private static CanvasQuery[] SearchQueries(LyricsIdentity track)
    {
        if (!track.TimingAvailable || !double.IsFinite(track.Duration) || track.Duration <= 0 ||
            track.Title.Contains("://", StringComparison.Ordinal) || track.Artist.Contains("://", StringComparison.Ordinal))
            return [];

        var queries = new List<CanvasQuery>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var primary = track.Queries()[0];
        if (!Valid(primary)) return [];
        var original = LyricsMatcher.SpedUpOriginal(track);
        var variants = track.Queries().Concat(track.Queries(stripParentheses: true)).Distinct().Where(Valid).ToArray();
        Add(primary, track);
        // Reserve terms like "Night" from "Night (sped up)" for the
        // original's duration check. Try all version-specific terms first.
        if (original != null)
        {
            Add(original.Queries()[0], original);
            Add(original.Queries(stripParentheses: true)[0], original);
        }
        foreach (var variant in variants.Skip(1)) Add(variant, track);
        var credits = CreditSeparator().Split(primary.Artist);
        if (credits.Length > 1) Add(primary with { Artist = credits[0] }, track);
        Add(primary with { Artist = primary.Title, Title = primary.Artist }, track);
        foreach (var fragment in LyricsMatcher.TitleFragments(primary.Title))
            Add(primary with { Title = fragment }, track, fragment: true);
        return queries.OrderBy(query => query.Original).ToArray();

        static bool Valid(LyricsQuery query) => !string.IsNullOrWhiteSpace(query.Artist) &&
            !string.IsNullOrWhiteSpace(query.Title) && query.Artist.Length + query.Title.Length <= 300;
        void Add(LyricsQuery query, LyricsIdentity identity, bool fragment = false)
        {
            if (!Valid(query)) return;
            var text = $"{query.Artist} {query.Title}";
            if (!text.Contains("://", StringComparison.Ordinal) && seen.Add(text))
                queries.Add(new(text, identity, identity != track, fragment));
        }
    }

    private enum Catalog
    {
        /// <summary>Spotify catalog link</summary>
        Spotify,
        /// <summary>Yandex Music catalog link</summary>
        Yandex,
        /// <summary>Apple Music catalog link</summary>
        Apple
    }

    // Each provider has its own cursor. Once we have the recording, avoid
    // sending more spellings of it. An explicit speed edit can still fall back
    // to the original. A regional retry resumes at the first unanswered term.
    private sealed class CatalogSearch(CanvasQuery[] queries, Catalog catalog)
    {
        private int index;
        internal CanvasQuery? Current => index < queries.Length ? queries[index] : null;

        internal List<JsonElement> Read(JsonElement hits)
        {
            var query = queries[index++];
            var matches = MatchingHits(query, hits, catalog);
            if (matches.Count > 0)
                while (Current?.Original == query.Original) index++;
            return matches;
        }
    }

    private static List<JsonElement> MatchingHits(CanvasQuery query, JsonElement hits, Catalog catalog)
    {
        if (hits.ValueKind != JsonValueKind.Array) return [];
        var (titleKey, durationKey) = catalog switch
        {
            Catalog.Spotify => ("name", "duration_ms"),
            Catalog.Yandex => ("title", "durationMs"),
            _ => ("trackName", "trackTimeMillis")
        };
        // A fragment must not choose arbitrarily between two plausible titles.
        var matches = new List<JsonElement>();
        string? matchedTitle = null;
        foreach (var item in hits.EnumerateArray())
        {
            if (!Property(item, durationKey, out var ms) || ms.ValueKind != JsonValueKind.Number ||
                !ms.TryGetDouble(out var duration)) continue;
            var title = Text(item, titleKey);
            if (catalog == Catalog.Yandex && Text(item, "version") is { Length: > 0 } version) title += $" ({version})";
            string[] artists;
            if (catalog == Catalog.Apple)
            {
                if (Text(item, "kind") != "song") continue;
                artists = [Text(item, "artistName")];
            }
            else if (Property(item, "artists", out var names) && names.ValueKind == JsonValueKind.Array)
                artists = names.EnumerateArray().Select(artist => Text(artist, "name")).ToArray();
            else continue;
            if (!Matches(query, title, artists, duration / 1000)) continue;
            if (!query.Fragment) { matches.Add(item); continue; }
            var key = LyricsMatcher.Normalize(title);
            if (matchedTitle != null && matchedTitle != key) return [];
            matchedTitle = key;
            matches.Add(item);
        }
        return matches;
    }

    private static bool Matches(CanvasQuery query, string title, string[] artists, double duration)
    {
        var track = query.Track;
        if (!double.IsFinite(duration) || duration <= 0 || artists.Length == 0) return false;
        if (query.Original)
        {
            // Same bounds as the lyrics speed correction, with exact credits
            // and title. A remix or live version must still match its own tags.
            if (duration <= track.Duration || duration > track.Duration * 2) return false;
            track = track with { Duration = duration };
        }
        else if (Math.Abs(duration - track.Duration) > 2) return false;

        var primary = track.Queries()[0];
        var expected = CreditSeparator().Split(primary.Artist);
        var actual = artists.SelectMany(artist => CreditSeparator().Split(artist)).ToArray();
        if (expected.Length > 1 && expected.Length == actual.Length &&
            expected.Select(LyricsMatcher.Normalize).Order(StringComparer.Ordinal)
                .SequenceEqual(actual.Select(LyricsMatcher.Normalize).Order(StringComparer.Ordinal)))
            return Check(primary.Artist);
        return artists.Any(Check);

        bool Check(string name)
        {
            if (SameTransliteratedArtist(primary.Artist, name) || SameTransliteratedArtist(name, primary.Artist))
                name = primary.Artist;
            var candidate = new LyricsCandidate { ArtistName = name, TrackName = title, Duration = duration };
            return LyricsMatcher.IsExact(track, candidate) ||
                query.Fragment && LyricsMatcher.IsFragmentMatch(track, primary, candidate) && LyricsMatcher.Matches(track, candidate);
        }
    }
}
