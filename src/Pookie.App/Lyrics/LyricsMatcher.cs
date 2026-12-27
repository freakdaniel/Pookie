using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pookie.Lyrics;

/// <summary>Compares recording metadata while preserving version-specific differences</summary>
public static partial class LyricsMatcher
{
    // Fold styled Unicode letters before parsing tags or building provider queries.
    private static string CompatibleText(string? text) => (text ?? "").Normalize(NormalizationForm.FormKC);
    /// <summary>Converts text to the comparison form used for recording matching</summary>
    /// <param name="text">Recording metadata to normalize</param>
    /// <returns>Comparison key for the supplied text</returns>
    public static string Normalize(string? text)
    {
        var value = CompatibleText(text).ToLowerInvariant().Replace('ё', 'е');
        var normalized = new StringBuilder(value.Length);
        var inWord = false;
        foreach (var rune in value.EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune))
            {
                if (!inWord && normalized.Length > 0) normalized.Append(' ');
                inWord = true;
            }
            else if (!inWord || Rune.GetUnicodeCategory(rune) is not
                (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark))
            { inWord = false; continue; }
            if (rune.IsBmp) normalized.Append((char)rune.Value);
            else normalized.Append(rune.ToString());
        }
        return normalized.ToString();
    }
    internal static bool SameLyrics(string plain, string timed)
    {
        // Dice similarity over distinct adjacent word pairs ignores punctuation,
        // line breaks and repeated choruses while retaining local word order.
        static HashSet<(string, string)> Pairs(string text)
        {
            var words = Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var pairs = new HashSet<(string, string)>();
            for (var i = 1; i < words.Length; i++) pairs.Add((words[i - 1], words[i]));
            return pairs;
        }

        var left = Pairs(plain);
        var right = Pairs(timed);
        var common = right.Count(left.Contains);
        return common >= 8 && 2d * common / (left.Count + right.Count) >= .85;
    }

    /// <summary>Removes production credits and normalizes speed tags for provider queries</summary>
    /// <param name="text">Title as supplied by the uploader</param>
    /// <returns>Title suitable for a provider search</returns>
    public static string SearchTitle(string text) => FoldSpeedTags(Production().Replace(CompatibleText(text), "")).Trim();
    /// <summary>Removes parenthetical text and collapses whitespace for fallback searches</summary>
    /// <param name="text">Title containing optional version details</param>
    /// <returns>Text without parenthetical qualifiers</returns>
    public static string WithoutParentheses(string text)
    {
        text = CompatibleText(text);
        // Remove nested groups from the inside out, retaining the title around them.
        while (Parentheses().IsMatch(text)) text = Parentheses().Replace(text, " ");
        return Whitespace().Replace(text, " ").Trim();
    }
    private static IEnumerable<LyricsQuery> MatchingQueries(LyricsIdentity identity) =>
        identity.Queries().Concat(identity.Queries(stripParentheses: true)).Distinct();
    private static LyricsCandidate AlignMetadata(LyricsIdentity identity, LyricsCandidate candidate) =>
        MatchingQueries(identity).Any(query => NormalizeTitle(query.Title).Length > 0 && Normalize(query.Artist).Length > 0 &&
            NormalizeTitle(query.Title) == NormalizeTitle(candidate.ArtistName) && Normalize(query.Artist) == Normalize(candidate.TrackName))
            ? candidate with { TrackName = candidate.ArtistName, ArtistName = candidate.TrackName } : candidate;
    internal static (string Artist, string Title)? SplitArtistTitle(string text)
    {
        // Separators in an edit credit or bracketed metadata cannot split artist/title.
        var suffix = SpeedTags(text).FirstOrDefault();
        var depth = 0;
        var scanned = 0;
        foreach (Match separator in ArtistSeparator().Matches(text))
        {
            // "Song - speed up / nightcore" has no embedded artist. Keep "Artist - Speed" unambiguous.
            if (suffix.Length > 0 && (separator.Index >= suffix.Index ||
                suffix.Compound && separator.Index + separator.Length == suffix.Index)) break;
            while (scanned < separator.Index)
            {
                var character = text[scanned++];
                if (character is '(' or '[' or '{') depth++;
                else if (character is ')' or ']' or '}') depth = Math.Max(0, depth - 1);
            }
            if (depth != 0) continue;
            var artist = text[..separator.Index].Trim();
            var title = text[(separator.Index + separator.Length)..].Trim();
            if (artist.Length > 0 && title.Length > 0) return (artist, title);
        }
        return null;
    }
    private static string NormalizeTitle(string? title) => Normalize(FoldSpeedTags(CompatibleText(title), canonical: true));
    private static string Versions(string text)
    {
        text = CompatibleText(text);
        // Names in "by Live/Remix" are credits, not recording-version flags.
        var versionText = FoldSpeedTags(text, canonical: true);
        return string.Join(',', Version().Matches(versionText.ToLowerInvariant()).Select(match => Whitespace().Replace(match.Value, " "))
            .Concat(SpeedTags(text).Select(_ => "spedup")).Distinct().Order());
    }

    private static string FoldSpeedTags(string text, bool canonical = false)
    {
        foreach (var tag in SpeedTags(text).Reverse())
        {
            var end = tag.Index + tag.Length;
            var separator = end < text.Length && text[end] is '(' or '[' or '{' ? " " : "";
            text = text.Remove(tag.Index, tag.Length).Insert(tag.Index, (canonical ? "spedup" : tag.Value) + separator);
        }
        return text;
    }

    internal static bool HasNightcoreOrCompoundTag(string title) =>
        SpeedTags(CompatibleText(title)).Any(tag => tag.Compound ||
            tag.Value.Contains("nightcore", StringComparison.OrdinalIgnoreCase) || tag.Value.IndexOfAny(['⧸', '∕', '⁄', '—']) >= 0);

    private static IEnumerable<(int Index, int Length, string Value, bool Compound)> SpeedTags(string text)
    {
        var words = TagWord().Matches(text).Select(word => (Word: word, Value: FoldTagWord(word.Value)))
            .Where(word => word.Value.Length > 0).ToArray();
        var consumedUntil = 0;
        for (var index = 0; index < words.Length; index++)
        {
            var (word, value) = words[index];
            if (word.Index < consumedUntil) continue;
            var end = word.Index + word.Length;
            if (index + 1 < words.Length)
            {
                var next = words[index + 1];
                if ((value, next.Value) is ("speed" or "sped", "up") or ("nightcore", "edit" or "version") &&
                    IsTagSpace(text[end..next.Word.Index]))
                {
                    value += " " + next.Value;
                    end = next.Word.Index + next.Word.Length;
                }
            }
            if (value is not ("speed" or "speedup" or "speed up" or "spedup" or "sped up" or
                "nightcore" or "nightcore edit" or "nightcore version")) continue;

            var start = word.Index;
            var effectPrefix = EffectPrefix().Match(text[..start]);
            if (effectPrefix.Success)
            {
                start = effectPrefix.Index;
                value = effectPrefix.Value + value;
            }
            var speedEnd = end;
            var suffix = EffectSuffix().Match(text[end..]);
            end += suffix.Length;
            var credit = EditorCredit().Match(text[end..]);
            if (credit.Success && Normalize(credit.Groups["editor"].Value).Length > 0) end += credit.Length;
            value += text[speedEnd..end];

            var prefix = text[..start];
            var opening = prefix.LastIndexOfAny(['(', '[', '{']);
            var closing = prefix.LastIndexOfAny([')', ']', '}']);
            // A bracketed tag occupies its group; "(tg: speed)" is uploader metadata.
            if (opening > closing)
            {
                if (Normalize(prefix[(opening + 1)..]).Length != 0) continue;
                prefix = prefix[..opening];
            }
            // Only known effect chains and an optional editor credit can extend the suffix.
            if (Normalize(WithoutParentheses(prefix)).Length == 0 ||
                Normalize(WithoutParentheses(text[end..])).Length != 0) continue;
            foreach (var rune in text.AsSpan(end).EnumerateRunes())
            {
                if (!Rune.IsWhiteSpace(rune) && !IsTagMark(rune) && Rune.GetUnicodeCategory(rune) is not
                    (UnicodeCategory.MathSymbol or UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol or UnicodeCategory.OtherSymbol)) break;
                end += rune.Utf16SequenceLength;
            }
            consumedUntil = end;
            yield return (start, end - start, value, suffix.Groups["alias"].Success);
        }
    }

    private static bool IsTagMark(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or
        UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format;

    private static bool IsTagSpace(string text)
    {
        foreach (var rune in text.EnumerateRunes()) if (!Rune.IsWhiteSpace(rune) && !IsTagMark(rune)) return false;
        return true;
    }

    private static string FoldTagWord(string text)
    {
        var folded = new StringBuilder();
        foreach (var rune in text.Normalize(NormalizationForm.FormD).EnumerateRunes())
        {
            if (IsTagMark(rune)) continue;
            var lower = Rune.ToLowerInvariant(rune);
            // A deliberately small alphabet for speed-up tags, never applied to song/artist text.
            folded.Append(lower.Value switch
            {
                'ꜱ' or 'ѕ' => "s",
                'ᴘ' or 'р' or 'ρ' => "p",
                'ᴇ' or 'е' or 'ε' or 'є' => "e",
                'ᴅ' or 'ԁ' => "d",
                'ᴜ' or 'υ' or 'ս' => "u",
                _ => lower.ToString()
            });
        }
        return folded.ToString();
    }

    /// <summary>Returns a candidate original recording identity when a speed tag can be removed</summary>
    /// <param name="identity">Metadata of the requested recording</param>
    /// <returns>Inferred original identity, or null without a recognized speed tag</returns>
    public static LyricsIdentity? SpedUpOriginal(LyricsIdentity identity)
    {
        // In "Artist - Speed", Speed is the entire song name, not a suffix.
        if (!SpeedTags(identity.Queries()[0].Title).Any()) return null;
        var title = SearchTitle(identity.Title);
        var tags = SpeedTags(title).ToArray();
        if (tags.Length == 0) return null;
        foreach (var tag in tags.Reverse()) title = title.Remove(tag.Index, tag.Length);
        title = EmptyGroup().Replace(title, " ");
        title = Whitespace().Replace(title, " ").Trim(' ', '-', '—', '–', '_', '+', '#', '|');
        return Normalize(WithoutParentheses(title)).Length > 0 ? identity with { Title = title } : null;
    }

    /// <summary>Selects a compatible original recording for a sped-up version, or null</summary>
    /// <param name="identity">Metadata of the requested recording</param>
    /// <param name="candidates">Available provider matches</param>
    /// <returns>Best matching original recording, or null if none qualifies</returns>
    public static LyricsCandidate? ChooseSpedUpOriginal(LyricsIdentity identity, IEnumerable<LyricsCandidate> candidates) =>
        ChooseSpedUpOriginal(identity, candidates, null);

    internal static LyricsCandidate? ChooseSpedUpOriginal(LyricsIdentity identity, IEnumerable<LyricsCandidate> candidates,
        LyricsDocument? cached)
    {
        var original = SpedUpOriginal(identity);
        if (original == null) return null;
        var ranked = candidates.Select(candidate => AlignMetadata(original, candidate)).DistinctBy(candidate => candidate.Id)
            .Select(candidate => (Candidate: candidate, Score: OriginalScore(original, candidate), Document: candidate.ToDocument()))
            .Where(item => item.Score >= 0 && !item.Document.Instrumental && !string.IsNullOrWhiteSpace(item.Document.PlainText))
            .OrderByDescending(item => CanScale(identity, item.Candidate, item.Document))
            .ThenByDescending(item => item.Score)
            .ThenBy(item => item.Candidate.Duration)
            .ThenBy(item => item.Candidate.Id)
            .ToArray();
        if (ranked.Length == 0) return null;
        var best = cached == null ? ranked[0] : ranked.FirstOrDefault(item => item.Candidate.Id == cached.ProviderId);
        // A provider can edit an existing result. Never migrate an unrelated timeline.
        if (cached != null && (best.Candidate == null ||
            !SpedUpDocument(identity, best.Candidate).Lines.SequenceEqual(cached.Lines))) return null;
        if (ranked.Length < 4 || !CanScale(identity, best.Candidate, best.Document) ||
            !HasUnaccountedTail(identity.Duration, best.Document, identity.Duration / best.Candidate.Duration)) return best.Candidate;

        // LRCLIB sometimes attaches the same LRC to shorter edits. Only change
        // the time base when several distinct releases support one duration
        // and that group contains the very same unscaled lines.
        var title = Normalize(best.Document.Title);
        var artist = Normalize(best.Document.Artist);
        var text = Normalize(best.Document.PlainText);
        var durations = ranked.Where(item => item.Score == best.Score && CanScale(identity, item.Candidate, item.Document) &&
                Normalize(item.Document.Title) == title && Normalize(item.Document.Artist) == artist &&
                Normalize(item.Document.PlainText) == text)
            .GroupBy(item => Math.Round(item.Candidate.Duration))
            .OrderByDescending(group => group.Count()).ToArray();
        if (durations.Length < 2 || durations[0].Count() < 3 || durations[0].Count() == durations[1].Count() ||
            durations[0].Key - best.Candidate.Duration <= 2) return best.Candidate;
        // The same song can have short and extended arrangements with identical words.
        if (durations[0].Any(item => Math.Abs(item.Document.Lines[^1].Start - best.Document.Lines[^1].Start) >= 8))
            return best.Candidate;
        return durations[0].FirstOrDefault(item => item.Document.Lines.SequenceEqual(best.Document.Lines)).Candidate
            ?? best.Candidate;
    }

    // Keep near-end markers and the existing waveform correction for small drifts.
    internal static bool HasUnaccountedTail(double duration, LyricsDocument document, double factor = 1) =>
        document.Lines.Length > 0 && duration - document.Lines[^1].Start * factor >= 8;

    private static double OriginalScore(LyricsIdentity identity, LyricsCandidate candidate)
    {
        var targetKnown = identity.Duration > 0 && double.IsFinite(identity.Duration);
        var sourceKnown = candidate.Duration > 0 && double.IsFinite(candidate.Duration);
        if (!double.IsFinite(candidate.Duration) || candidate.Duration < 0) return -1;
        if (targetKnown && sourceKnown && (candidate.Duration <= identity.Duration || candidate.Duration > identity.Duration * 2)) return -1;
        // Duration cannot establish the original recording, so require a much
        // closer title/artist match before estimating its playback rate.
        return Score(identity with { Duration = sourceKnown ? candidate.Duration : 0 }, candidate, .94, .9);
    }

    private static bool CanScale(LyricsIdentity identity, LyricsCandidate candidate, LyricsDocument document) =>
        identity.TimingAvailable && identity.Duration > 0 && double.IsFinite(identity.Duration) &&
        candidate.Duration > identity.Duration && candidate.Duration <= identity.Duration * 2 &&
        double.IsFinite(candidate.Duration) && document.Status == LyricsStatus.Synced &&
        document.Lines[^1].Start <= candidate.Duration + 2;

    /// <summary>Scales synchronized lines when timing is reliable and falls back to untimed text otherwise</summary>
    /// <param name="identity">Metadata of the requested recording</param>
    /// <param name="candidate">Provider result to evaluate</param>
    /// <returns>Lyrics adjusted for the requested playback speed</returns>
    public static LyricsDocument SpedUpDocument(LyricsIdentity identity, LyricsCandidate candidate)
    {
        var document = candidate.ToDocument();
        if (SpedUpOriginal(identity) == null) return document;
        if (!CanScale(identity, candidate, document)) return document with { Lines = [] };
        var factor = identity.Duration / candidate.Duration;
        return document.ScaleTiming(factor);
    }

    private static readonly char[] TitleSeparators = ['/', '⧸', '∕', '⁄'];

    private static bool IsSinglePart(string requested, string recording)
    {
        var title = CompatibleText(recording);
        if (title.IndexOfAny(TitleSeparators) < 0) return false;
        // Slashes inside "speed up / nightcore" belong to a single version tag.
        title = FoldSpeedTags(title, canonical: true);
        var key = NormalizeTitle(requested);
        return key != Normalize(title) && title.Split(TitleSeparators).Any(part => Normalize(part) == key);
    }

    internal static (string Title, string Artist, bool SpedUp)? ShortTitleKey(LyricsIdentity identity)
    {
        if (!identity.TimingAvailable || !double.IsFinite(identity.Duration) || identity.Duration <= 0) return null;
        var original = SpedUpOriginal(identity);
        var query = (original ?? identity).Queries()[0];
        var title = Normalize(query.Title);
        var artist = Normalize(query.Artist);
        if (title.Length is < 6 or > 240 || artist is "" or "unknown" or "unknown artist" ||
            query.Title.IndexOfAny(TitleSeparators) >= 0 || Versions(query.Title).Length != 0 ||
            IntroVersion().IsMatch(query.Title)) return null;
        return (title, artist, original != null);
    }

    // A shortened title identifies only the first song. Require an unambiguous full
    // title and tighter timing evidence than for a known full-length original.
    internal static LyricsDocument? ChooseCompoundTitle(LyricsIdentity identity, IEnumerable<LyricsCandidate> candidates)
    {
        if (ShortTitleKey(identity) is not { } key) return null;
        var matches = new List<LyricsCandidate>();
        string? fullTitle = null;
        foreach (var candidate in candidates.DistinctBy(item => item.Id))
        {
            var title = CompatibleText(candidate.TrackName);
            var slash = title.IndexOfAny(TitleSeparators);
            if (slash < 0 || Normalize(title[..slash]) != key.Title || Normalize(candidate.ArtistName) != key.Artist ||
                Versions(title).Length != 0 || IntroVersion().IsMatch(title) ||
                title.Split(TitleSeparators).Skip(1).Any(part => Normalize(part).Length == 0)) continue;

            var duration = candidate.Duration;
            if (!double.IsFinite(duration) || duration <= 0) continue;
            if (key.SpedUp ? duration <= identity.Duration || duration > identity.Duration * 1.35
                           : Math.Abs(duration - identity.Duration) > 2) continue;

            var normalized = Normalize(title);
            if (fullTitle != null && fullTitle != normalized) return null;
            fullTitle = normalized;
            matches.Add(candidate);
        }

        return matches.Select(candidate => (Candidate: candidate, Document: key.SpedUp
                ? SpedUpDocument(identity, candidate) : candidate.ToDocument()))
            .Where(item => !item.Document.Instrumental && !string.IsNullOrWhiteSpace(item.Document.PlainText))
            .OrderByDescending(item => item.Document.Status == LyricsStatus.Synced)
            .ThenBy(item => Math.Abs(item.Candidate.Duration - identity.Duration))
            .ThenBy(item => item.Candidate.Id)
            .Select(item => item.Document).FirstOrDefault();
    }

    // Some uploaders append "+guest, guest" to the title. Keep this separate
    // from title normalization so a literal plus still wins the normal lookup.
    internal static (string Title, string[] Guests)? GuestCredits(string title)
    {
        var index = title.IndexOf(" +", StringComparison.Ordinal);
        if (index <= 0 || title.Length > 240) return null;
        var song = title[..index].Trim();
        var guests = title[(index + 2)..].Split([',', '+', '&'], StringSplitOptions.TrimEntries);
        if (Normalize(song).Length == 0 || Versions(song) != Versions(title) ||
            guests.Any(name => !name.Any(char.IsLetter))) return null;
        return (song, guests);
    }

    internal static LyricsCandidate? ChooseGuestMatch(LyricsIdentity identity, LyricsQuery query,
        string title, string[] guests, LyricsCandidate[] hits)
    {
        // A title fragment alone is ambiguous. Verify the complete credit and
        // recording duration before ranking the surviving releases.
        var matches = hits.Where(hit => Math.Abs(hit.Duration - identity.Duration) <= 2 &&
            NormalizeTitle(hit.TrackName) == NormalizeTitle(title) &&
            ArtistSimilarity(query.Artist, hit.ArtistName) == 1 &&
            guests.All(guest => ArtistSimilarity(guest, hit.ArtistName) == 1));
        return Choose(identity with { Title = title, Artist = query.Artist }, matches);
    }

    // Query fragments retrieve candidates. Compare the complete titles before using one.
    internal static IEnumerable<string> TitleFragments(string title)
    {
        var normalized = Normalize(WithoutParentheses(title));
        if (normalized.Length is < 8 or > 240) yield break;
        var words = normalized.Split(' ');
        if (words.Length == 1)
        {
            // Titles in unspaced scripts still have character boundaries.
            var letters = StringInfo.ParseCombiningCharacters(normalized);
            if (letters.Length < 8) yield break;
            var size = letters.Length / 2;
            var first = normalized[..letters[size]];
            var last = normalized[letters[^size]..];
            yield return first;
            if (last != first) yield return last;
            yield break;
        }
        var half = words.Length / 2;
        foreach (var part in new[] { string.Join(' ', words[..half]), string.Join(' ', words[^half..]) }.Distinct())
            if (part.Length >= 4) yield return part;
    }

    internal static bool CloseTitle(string expected, string actual)
    {
        if (Versions(expected) != Versions(actual)) return false;
        var left = Normalize(expected);
        var right = Normalize(actual);
        if (left == right) return left.Length != 0;
        if (left.Length is < 6 or > 240 || right.Length is < 6 or > 240) return false;
        var words = left.Split(' ');
        var other = right.Split(' ');
        if (words.Length != other.Length) return false;
        var changed = false;
        for (var i = 0; i < words.Length; i++)
        {
            if (words[i] == other[i]) continue;
            if (changed || words[i].Any(char.IsDigit) || other[i].Any(char.IsDigit) ||
                !OneLetterApart(words[i], other[i])) return false;
            changed = true;
        }
        return changed;
    }

    internal static bool OneLetterApart(string left, string right, int minimumLength = 4)
    {
        var a = StringInfo.ParseCombiningCharacters(left);
        var b = StringInfo.ParseCombiningCharacters(right);
        if (Math.Min(a.Length, b.Length) < minimumLength || Math.Abs(a.Length - b.Length) > 1) return false;
        int i = 0, j = 0, edits = 0;
        while (i < a.Length && j < b.Length)
        {
            var endA = i + 1 < a.Length ? a[i + 1] : left.Length;
            var endB = j + 1 < b.Length ? b[j + 1] : right.Length;
            if (left.AsSpan(a[i], endA - a[i]).SequenceEqual(right.AsSpan(b[j], endB - b[j])))
            { i++; j++; continue; }
            if (++edits > 1) return false;
            if (a.Length >= b.Length) i++;
            if (b.Length >= a.Length) j++;
        }
        return edits + a.Length - i + b.Length - j == 1;
    }

    internal static bool IsFragmentMatch(LyricsIdentity identity, LyricsQuery query, LyricsCandidate hit) =>
        Math.Abs(hit.Duration - identity.Duration) <= 2 && ArtistSimilarity(query.Artist, hit.ArtistName) == 1 &&
        CloseTitle(query.Title, hit.TrackName);

    internal static LyricsCandidate? ChooseFragmentMatch(LyricsIdentity identity, LyricsQuery query, LyricsCandidate[] hits)
    {
        var matches = hits.Where(hit => IsFragmentMatch(identity, query, hit)).ToArray();
        if (matches.Select(hit => Normalize(hit.TrackName)).Distinct().Skip(1).Any()) return null;
        return Choose(identity, matches);
    }

    /// <summary>Tests whether a provider result meets the minimum recording match requirements</summary>
    /// <param name="identity">Metadata of the requested recording</param>
    /// <param name="candidate">Provider result to evaluate</param>
    /// <returns>True if the candidate is compatible with the recording</returns>
    public static bool Matches(LyricsIdentity identity, LyricsCandidate candidate) => Score(identity, candidate) >= 0;
    /// <summary>Checks the stricter metadata match used to prefer direct results</summary>
    /// <param name="identity">Metadata of the requested recording</param>
    /// <param name="candidate">Provider result to evaluate</param>
    /// <returns>True if the candidate meets the exact match criteria</returns>
    public static bool IsExact(LyricsIdentity identity, LyricsCandidate candidate)
    {
        candidate = AlignMetadata(identity, candidate);
        return Matches(identity, candidate) && ExactMetadata(identity, candidate);
    }

    internal static bool MissingIntroVersion(string requested, string? actual) =>
        IntroVersion().IsMatch(requested) && !IntroVersion().IsMatch(actual ?? "");

    private static bool ExactMetadata(LyricsIdentity identity, LyricsCandidate candidate) =>
        Math.Abs(identity.Duration - candidate.Duration) <= 2 &&
        !MissingIntroVersion(identity.Title, candidate.TrackName) &&
        MatchingQueries(identity).Any(query => NormalizeTitle(query.Title) == NormalizeTitle(candidate.TrackName) &&
            ArtistSimilarity(query.Artist, candidate.ArtistName) == 1);

    internal static bool CanStopSearch(LyricsIdentity identity, LyricsCandidate? chosen)
    {
        if (chosen == null || !ExactMetadata(identity, chosen)) return false;
        if (chosen.Instrumental) return true;
        // LRCLIB often reports whole seconds. A more distant match or a copied
        // timeline extending past the recording warrants comparing other releases.
        var document = chosen.ToDocument();
        return document.Status == LyricsStatus.Synced && Math.Abs(identity.Duration - chosen.Duration) <= .5 &&
            !LyricsTiming.Overruns(document, identity.Duration);
    }

    /// <summary>Returns the highest-ranked acceptable candidate, or null when none match</summary>
    /// <param name="identity">Metadata of the requested recording</param>
    /// <param name="candidates">Available provider matches</param>
    /// <returns>Preferred compatible result, or null if no result qualifies</returns>
    public static LyricsCandidate? Choose(LyricsIdentity identity, IEnumerable<LyricsCandidate> candidates) => candidates
        .Select(candidate => AlignMetadata(identity, candidate))
        .DistinctBy(candidate => candidate.Id)
        .Select(candidate => (Candidate: candidate, Score: Score(identity, candidate), Document: candidate.ToDocument()))
        .Where(item => item.Score >= 0 && (item.Document.Instrumental || !string.IsNullOrWhiteSpace(item.Document.PlainText)))
        // Within exact matches prefer a timeline that fits, then the closest
        // duration. Album credit breaks ties between otherwise equal releases.
        .OrderByDescending(item => item.Document.Status == LyricsStatus.Synced)
        .ThenBy(item => item.Document.Status == LyricsStatus.Synced && ExactMetadata(identity, item.Candidate) &&
            !LyricsTiming.Overruns(item.Document, identity.Duration)
                ? Math.Abs(identity.Duration - item.Candidate.Duration) : double.PositiveInfinity)
        .ThenByDescending(item => item.Score)
        .ThenBy(item => Math.Abs(identity.Duration - item.Candidate.Duration))
        .ThenBy(item => item.Candidate.Id)
        .Select(item => item.Candidate).FirstOrDefault();

    private static double Score(LyricsIdentity identity, LyricsCandidate candidate, double titleMinimum = .78, double artistMinimum = .75)
    {
        candidate = AlignMetadata(identity, candidate);
        var primary = identity.Queries()[0].Title;
        if (Versions(primary) != Versions(candidate.TrackName ?? "")) return -1;
        // Repeated words can otherwise give one part a high fuzzy score and bypass
        // the ambiguity and duration checks for compound titles.
        if (IsSinglePart(primary, candidate.TrackName ?? "")) return -1;
        var tolerance = Math.Clamp(identity.Duration * .05, 5, 15);
        var durationKnown = identity.Duration > 0 && double.IsFinite(identity.Duration);
        var difference = Math.Abs(identity.Duration - candidate.Duration);
        if (durationKnown && (!double.IsFinite(candidate.Duration) || candidate.Duration <= 0 || difference > tolerance)) return -1;
        var best = -1d;
        foreach (var query in MatchingQueries(identity))
        {
            var title = Similarity(NormalizeTitle(query.Title), NormalizeTitle(candidate.TrackName));
            var artist = ArtistSimilarity(query.Artist, candidate.ArtistName);
            if (title < titleMinimum || artist < artistMinimum || !durationKnown && (title < 1 || artist < 1)) continue;
            var duration = durationKnown ? 1 - difference / tolerance : .5;
            var album = string.IsNullOrWhiteSpace(identity.Album) ? .5 : Similarity(Normalize(identity.Album), Normalize(candidate.AlbumName));
            best = Math.Max(best, title * .4 + artist * .25 + duration * .3 + album * .05);
        }
        return best;
    }

    private static double ArtistSimilarity(string expected, string? actual)
    {
        var normalized = Normalize(expected);
        if (normalized.Length == 0 || normalized is "unknown artist" or "unknown") return 0;
        var parts = Regex.Split(actual ?? "", @"\s*(?:&|,|\bfeat\.?|\bft\.?)\s*", RegexOptions.IgnoreCase);
        return Math.Max(Similarity(normalized, Normalize(actual)), parts.Max(artist => Similarity(normalized, Normalize(artist))));
    }

    private static double Similarity(string left, string right)
    {
        if (left.Length == 0 || right.Length == 0) return 0;
        if (left == right) return 1;
        // Bounded edit distance handles small spelling differences without accepting
        // an unrelated uploader or a different recording solely by its duration.
        if (left.Length > 256 || right.Length > 256) return 0;
        var previous = Enumerable.Range(0, right.Length + 1).ToArray();
        var current = new int[right.Length + 1];
        for (var i = 1; i <= left.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= right.Length; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (left[i - 1] == right[j - 1] ? 0 : 1));
            (previous, current) = (current, previous);
        }
        var edit = 1 - previous[right.Length] / (double)Math.Max(left.Length, right.Length);
        var a = left.Split(' ').ToHashSet(); var b = right.Split(' ').ToHashSet();
        var tokens = 2d * a.Intersect(b).Count() / (a.Count + b.Count);
        return Math.Max(edit, tokens);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
    [GeneratedRegex(@"\([^()]*\)")]
    private static partial Regex Parentheses();
    [GeneratedRegex(@"[\[(]\s*prod\.?[^\])]*[\])]", RegexOptions.IgnoreCase)]
    private static partial Regex Production();
    [GeneratedRegex(@"[\p{L}\p{Nd}\p{M}\p{Cf}]+")]
    private static partial Regex TagWord();
    [GeneratedRegex(@"\s+[—–-]\s+")]
    private static partial Regex ArtistSeparator();
    private const string Effect = @"(?:reverb(?:ed)?|echo|bass\s*boost(?:ed)?|8d(?:\s+audio)?)(?:\s+(?:edit|version))?(?![\p{L}\p{Nd}])";
    private const string EffectSeparator = @"(?:[+&/⧸∕⁄,|–—-]|\band\b|\bx\b)";
    private const string EffectJoin = @"(?:\s*(?:" + EffectSeparator + @"|\bwith\b)\s*|\s+)";
    private const string SpeedAlias = @"(?<alias>nightcore(?:\s+(?:edit|version))?|speed(?:\s*up)?|sped\s*up)(?![\p{L}\p{Nd}])";
    [GeneratedRegex("^(?:" + EffectJoin + "(?:" + Effect + "|" + SpeedAlias + "))*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EffectSuffix();
    [GeneratedRegex(@"(?<![\p{L}\p{Nd}])" + Effect + "(?:" + EffectJoin + Effect + @")*\s*" + EffectSeparator + @"\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EffectPrefix();
    [GeneratedRegex(@"^(?:\s+|\s*[-–—|,]\s*)by\s+(?<editor>[^()\[\]{}]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EditorCredit();
    [GeneratedRegex(@"\(\s*\)|\[\s*\]|\{\s*\}")]
    private static partial Regex EmptyGroup();
    // Uploaders often mix languages and reverse the words in "concert intro".
    // A standalone song title like "Intro" is not a version tag.
    [GeneratedRegex(@"\b(?:tour\s+(?:version|edit)|(?:extended|long|concert|with|с|концертное|длинное)\s+(?:intro|интро)|(?:intro|интро)\s+(?:version|edit|concert))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntroVersion();
    [GeneratedRegex(@"\b(?:slowed(?:\s*down)?|remix|live|cover|instrumental|acoustic|nightcore)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Version();
}
