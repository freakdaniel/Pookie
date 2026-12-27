using Pookie.App.Storage;

namespace Pookie.Lyrics;

internal static partial class LyricsTiming
{
    // Called only for an explicitly tagged intro with a studio timeline. The
    // last stamp need not mark the end, so test up to six seconds of trailing audio.
    private static (int First, int Last) StudioLengths(LyricsResult result, double duration, double rate)
    {
        var last = result.Document!.Lines[^1].Start;
        return ((int)Math.Ceiling(Math.Max(60, last) * rate),
            (int)Math.Floor(Math.Min(last + 6, duration - 8) * rate));
    }

    // A cut confirmed by the recording itself stays stable as cache entries turn over.
    internal static LyricsResult? MatchIntroCut(LyricsResult result, double duration, float[] samples)
    {
        var rate = samples.Length / duration;
        var (first, end) = StudioLengths(result, duration, rate);
        if (end < first) return null;
        var repeat = FindRepeats(result.Document!.Lines).FirstOrDefault(r => r.Start <= 2 && r.Count >= 5 && r.Span >= 16);
        if (repeat.Count == 0) return null;
        var envelope = Envelope(samples);
        var cut = FindCut(envelope, samples.Length - end, samples.Length - first, rate);
        if (cut < 0 || !ConfirmsRepeat(envelope, repeat, cut, rate)) return null;
        return Shift(result, cut / rate);
    }

    internal static async Task<LyricsResult?> MatchCachedIntroAsync(LyricsResult result, double duration, float[] samples,
        WaveformDiskCache cache, CancellationToken token)
    {
        var rate = samples.Length / duration;
        var (first, end) = StudioLengths(result, duration, rate);
        if (end < first) return null;
        var last = result.Document!.Lines[^1].Start;
        var envelope = Envelope(samples);
        var offsets = new List<int>();
        var scores = new double[samples.Length];
        await foreach (var other in cache.RecentAsync(token).ConfigureAwait(false))
        {
            if (other.Length < 4 * last || other.Length > 4096 || other.AsSpan().SequenceEqual(samples)) continue;
            Array.Clear(scores);
            CompareRecording(envelope, Envelope(other), first, end, scores);
            var best = Array.IndexOf(scores, scores.Max());
            if (scores[best] < .84) continue;
            // Reject competing peaks within one recording, including a matching outro.
            var ambiguous = false;
            for (var i = 0; i < scores.Length; i++)
                if (Math.Abs(i - best) > rate && scores[i] >= scores[best] - .06) { ambiguous = true; break; }
            if (!ambiguous) offsets.Add(best);
        }
        if (offsets.Count > 0)
        {
            // Uploads can trim a fraction of a second from the same master.
            offsets.Sort();
            var median = offsets[offsets.Count / 2];
            if (offsets.Count(i => Math.Abs(i - median) <= rate) <= offsets.Count / 2) return null;
            return Shift(result, median / rate);
        }
        return null;
    }

    private static LyricsResult Shift(LyricsResult result, double offset)
    {
        if (offset == 0) return result;
        var document = result.Document!;
        var lines = document.Lines.Select(line => line with { Start = line.Start + offset }).ToArray();
        return result with { Document = document with { Lines = lines } };
    }

    private static void CompareRecording(float[] target, float[] other, int first, int end, double[] scores)
    {
        // SoundCloud distributes a fixed number of samples over the entire
        // recording. Resample the candidate to the target's time base.
        var buffer = new float[end];
        for (var length = first; length <= end; length++)
        {
            for (var i = 0; i < length; i++) buffer[i] = other[i * other.Length / length];
            CompareAt(0, length);
            CompareAt(target.Length - length, length);
        }

        void CompareAt(int offset, int length)
        {
            var a = target.AsSpan(offset, length);
            var b = buffer.AsSpan(0, length);
            var score = Correlation(a, b);
            if (score < .78 || score <= scores[offset]) return;
            // A common silent tail or one loud drop must not dominate the match.
            var part = length / 4;
            for (var i = 0; i < 4; i++)
                if (Correlation(a.Slice(i * part, part), b.Slice(i * part, part)) < .6) return;
            scores[offset] = score;
        }
    }

    private static int FindCut(float[] samples, int from, int to, double rate)
    {
        var window = (int)Math.Round(.65 * rate);
        var strengths = new double[to - from + 1];
        for (var i = from; i <= to; i++)
        {
            double change = 0;
            for (var j = 0; j < window; j++) change += samples[i + j] - samples[i - window + j];
            strengths[i - from] = Math.Abs(change) / window;
        }
        var peak = strengths.Max();
        var best = Array.IndexOf(strengths, peak);
        if (peak < .25) return -1;
        for (var i = 0; i < strengths.Length; i++)
            if (Math.Abs(i - best) > window && strengths[i] > peak * .75) return -1;
        return from + best;
    }

    private static bool ConfirmsRepeat(float[] samples, Repeat repeat, int cut, double rate)
    {
        // The first bars often have a different arrangement on the reprise.
        var start = (int)Math.Round((repeat.Start + repeat.Span * .2) * rate);
        var length = (int)Math.Round(repeat.Span * .8 * rate);
        var lag = (int)Math.Round(repeat.Interval * rate);
        var padding = (int)Math.Round(3 * rate);
        if (length < 80 || cut + start + lag + length + padding > samples.Length) return false;

        var first = Ranks(samples.AsSpan(cut + start, length));
        var second = Ranks(samples.AsSpan(cut + start + lag - padding, length + 2 * padding));
        var original = Ranks(samples.AsSpan(start, length));
        var reprise = Ranks(samples.AsSpan(start + lag - padding, length + 2 * padding));
        double best = 0, rival = 0;
        var position = 0;
        for (var i = 0; i <= padding * 2; i++)
        {
            var score = Correlation(first, second.AsSpan(i, length));
            if (Math.Abs(i - padding) > Math.Max(1, lag * .006)) rival = Math.Max(rival, score);
            else
            {
                rival = Math.Max(rival, Correlation(original, reprise.AsSpan(i, length)));
                if (score > best) { best = score; position = i; }
            }
        }
        var half = length / 2;
        return best >= .4 && best - rival >= .12 &&
            Correlation(first.AsSpan(0, half), second.AsSpan(position, half)) >= .3 &&
            Correlation(first.AsSpan(half), second.AsSpan(position + half, length - half)) >= .3;
    }

    // Spearman correlation limits the influence of a few loud or quiet
    // transients on heavily compressed tracks. Equal samples share a rank.
    private static float[] Ranks(ReadOnlySpan<float> samples)
    {
        var values = samples.ToArray();
        var indices = Enumerable.Range(0, values.Length).ToArray();
        Array.Sort(values, indices);
        var ranks = new float[values.Length];
        for (var i = 0; i < values.Length;)
        {
            var end = i + 1;
            while (end < values.Length && values[i] == values[end]) end++;
            var rank = (i + end - 1) * .5f;
            while (i < end) ranks[indices[i++]] = rank;
        }
        return ranks;
    }
}
