using Pookie.App.Storage;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Pookie.Lyrics;

public sealed partial class LyricsService
{
    internal WaveformDiskCache? Waveforms { get; init; }

    // Keep corroborating durations in memory. The disk cache always holds the
    // original document, so reopening a song never compounds a correction.
    private sealed record TimingReferences(double[] Durations, LyricsDocument? Replacement);
    private readonly ConcurrentDictionary<(long Id, int Timeline, string Track), TimingReferences> timingReferences = new();

    internal async Task<LyricsResult> AlignAsync(LyricsResult result, LyricsIdentity identity, float[] samples, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var duration = identity.Duration;
        if (!identity.TimingAvailable || result is not { Status: LyricsStatus.Synced, Document: { } document })
            return Prepare(result, identity);

        var checkIntro = LyricsTiming.NeedsIntroCheck(result, identity);
        async Task<LyricsResult> CachedIntroOrPlainAsync()
        {
            if (Waveforms != null && await LyricsTiming.MatchCachedIntroAsync(result, duration, samples, Waveforms, token)
                .ConfigureAwait(false) is { } cached) return cached;
            return LyricsTiming.InitialDisplay(result, identity);
        }

        if (checkIntro)
        {
            if (samples.Length < duration * 4 || samples.Length > 4096 || document.Lines.Length > 256 ||
                document.Lines[^1].Start < 54) return LyricsTiming.InitialDisplay(result, identity);
            if (LyricsTiming.MatchIntroCut(result, duration, samples) is { } cut) return cut;
            if (document.Source != LrclibClient.Name || document.ProviderId == null || !LyricsTiming.CanCheck(result, duration))
                return await CachedIntroOrPlainAsync().ConfigureAwait(false);
        }
        var estimate = checkIntro ? new LyricsTiming.Estimate(1) : LyricsTiming.Analyze(result, duration, samples);
        var display = LyricsTiming.ForDisplay(result, duration, estimate.Factor);
        LyricsResult LocalResult() => display.Status == LyricsStatus.Plain
            ? LyricsTiming.TrimEnding(result, duration, samples) ?? display : display;
        if (document.Source != LrclibClient.Name) return LocalResult();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            if ((checkIntro || estimate.PossibleIntro || estimate.Unconfirmed != null || display.Status == LyricsStatus.Plain) &&
                document.ProviderId is long id)
            {
                var evidence = await FindReferencesAsync(id, identity, document, timeout.Token).ConfigureAwait(false);
                if (display.Status == LyricsStatus.Plain && evidence.Replacement != null)
                    return new(LyricsStatus.Synced, evidence.Replacement);
                var references = evidence.Durations;
                // A single matching release is enough only when the original
                // timeline is demonstrably impossible and the correction fits.
                var groups = references.GroupBy(value => value).OrderByDescending(group => group.Count()).ToArray();
                var consensus = groups.Length > 0 && groups[0].Count() >= 2 &&
                    (groups.Length == 1 || groups[0].Count() > groups[1].Count());
                if ((checkIntro || estimate.PossibleIntro) && consensus)
                {
                    var aligned = LyricsTiming.AlignIntro(result, identity, groups[0].Key, samples);
                    // Only use another upload when the existing timing could not be verified.
                    if (checkIntro ? aligned.Status == LyricsStatus.Synced : !ReferenceEquals(aligned, result)) return aligned;
                }
                foreach (var factor in estimate.Unconfirmed ?? [])
                {
                    var expected = duration / factor;
                    if (consensus ? Math.Abs(expected - groups[0].Key) <= 1 :
                        display.Status == LyricsStatus.Plain && references.Any(d => Math.Abs(expected - d) <= .5))
                        return LyricsTiming.ForDisplay(result, duration, factor);
                }
            }
        }
        catch (Exception error) when (IsProviderFailure(error, token)) { }
        if (checkIntro) return await CachedIntroOrPlainAsync().ConfigureAwait(false);
        if (display.Status == LyricsStatus.Plain && lyricsFallback != null)
        {
            try
            {
                // A cut may have a completely different structure. Look for an
                // independent, version-specific transcript before dropping sync.
                var alternative = await lyricsFallback(identity, document.PlainText, timeout.Token).ConfigureAwait(false);
                timeout.Token.ThrowIfCancellationRequested();
                if (alternative is { Status: LyricsStatus.Synced } && !LyricsTiming.Overruns(alternative, duration))
                    return new(LyricsStatus.Synced, alternative);
            }
            catch (Exception error) when (IsProviderFailure(error, token)) { }
        }
        token.ThrowIfCancellationRequested();
        return LocalResult();
    }

    private async Task<TimingReferences> FindReferencesAsync(long id, LyricsIdentity identity, LyricsDocument document, CancellationToken token)
    {
        var signature = new HashCode();
        foreach (var line in document.Lines) signature.Add(line.Start);
        var key = (id, signature.ToHashCode(), identity.Fingerprint);
        if (timingReferences.TryGetValue(key, out var cached)) return cached;

        var artist = Regex.Split(document.Artist, @",|&|;| feat\.", RegexOptions.IgnoreCase)[0].Trim();
        if (artist.Length == 0) return new([], null);
        var hits = await provider.SearchAsync(document.Title, artist, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var lines = document.Lines;
        var durations = new List<double>();
        foreach (var hit in hits.DistinctBy(hit => hit.Id))
        {
            if (!(hit.Duration > 0) || !double.IsFinite(hit.Duration) || hit.Instrumental) continue;
            var other = hit.ToDocument().Lines;
            if (other.Length != lines.Length || other[^1].Start <= 0) continue;
            // Speed-tag handling may already have scaled the LRC. Compare the
            // entire timeline in the cached document's time base.
            var ratio = lines[^1].Start / other[^1].Start;
            if (ratio is < .45 or > 1.6) continue;
            if (lines.Where((line, i) => Math.Abs(line.Start - other[i].Start * ratio) >= .1).Any()) continue;
            durations.Add(Math.Round(hit.Duration * ratio));
        }
        // Cached matches predate the timeline check in the direct lookup.
        LyricsDocument? replacement = null;
        if (LyricsTiming.Overruns(document, identity.Duration) &&
            LyricsMatcher.Choose(identity, hits) is { } candidate && LyricsMatcher.IsExact(identity, candidate) &&
            candidate.ToDocument() is { Status: LyricsStatus.Synced } otherDocument &&
            !LyricsTiming.Overruns(otherDocument, identity.Duration))
            replacement = otherDocument;
        if (timingReferences.Count >= 512) timingReferences.Clear();
        return timingReferences[key] = new(durations.ToArray(), replacement);
    }
}
