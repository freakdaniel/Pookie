namespace Pookie.Lyrics;

internal static class LyricsTiming
{
    internal static bool CanCheck(LyricsResult result, double duration) =>
        result is { Status: LyricsStatus.Synced, Document.Lines: { Length: >= 4 } lines } &&
        duration >= 60 && double.IsFinite(duration) &&
        (HasBreaks(lines, duration) || lines.Length is >= 6 and <= 256 &&
            (lines[^1].Start <= duration * 1.2 || Overruns(result.Document, duration)) &&
            lines.Where(line => line.Text.Length > 0)
                .GroupBy(line => line.Text, StringComparer.OrdinalIgnoreCase).Count(group => group.Skip(1).Any()) >= 3);

    private static bool HasBreaks(LyricsLine[] lines, double duration) =>
        lines[^1].Text.Length == 0 && Math.Abs(lines[^1].Start - duration) <= duration * .05 &&
        lines.Any(line => line.Text.Length == 0 && line.Start > duration * .3 && line.Start < duration * .8);

    internal static bool Overruns(LyricsDocument document, double duration, double factor = 1) =>
        duration > 0 && double.IsFinite(duration) &&
        document.Lines.Any(line => line.Text.Length > 0 && line.Start * factor > duration + 2);

    // Keep the provider data intact. Both seek and highlighting use this display copy.
    internal static LyricsResult ForDisplay(LyricsResult result, double duration, double factor = 1)
    {
        if (result is not { Status: LyricsStatus.Synced, Document: { } document } ||
            !double.IsFinite(duration) || duration <= 0) return result;
        if (Overruns(document, duration, factor))
            return new(LyricsStatus.Plain, document with { Lines = [] });
        return factor == 1 ? result : result with { Document = document.ScaleTiming(factor) };
    }

    internal static LyricsResult Align(LyricsResult result, double duration, ReadOnlySpan<float> samples) =>
        ForDisplay(result, duration, Analyze(result, duration, samples).Factor);

    internal readonly record struct Estimate(double Factor, double[]? Unconfirmed = null);
    private static readonly Estimate Unchanged = new(1);

    internal static Estimate Analyze(LyricsResult result, double duration, ReadOnlySpan<float> samples)
    {
        if (!CanCheck(result, duration) || samples.Length < duration * 4) return Unchanged;
        var lines = result.Document!.Lines;
        if (HasBreaks(lines, duration) && BreakScale(lines, duration, samples) is { } scale)
            return new(scale);
        if (lines.Length is < 6 or > 256 || samples.Length > 4096 || lines[^1].Start > duration * 1.2) return Unchanged;
        var repeats = FindRepeats(lines);
        if (repeats.Count == 0) return Unchanged;

        var envelope = Envelope(samples);

        var last = lines.Last(line => line.Text.Length > 0).Start;
        var overrun = last > duration + 2;
        var peaks = new List<Peak>();
        foreach (var repeat in repeats)
        {
            var peak = Measure(repeat, duration, envelope);
            if (peak.Score < .55 || peak.Margin < .035) continue;
            var drift = Math.Abs(peak.Factor - 1);
            // A strong match at the original rate vetoes spurious tempo changes
            // caused by repeating accompaniment or a different verse structure.
            if (drift < .01 && peak.Score > .6 && peak.Margin > .08) return Unchanged;
            if (peak.Factor is < .84 or > 1.16 || drift < .014 || drift * last < 2 ||
                peak.Factor * last > duration) continue;
            // A missing tail is not evidence that the whole song was sped up.
            // Require both entrances and corroboration before moving all lines.
            if (overrun && !StrongEntrances(peak, last, duration, envelope)) continue;
            peaks.Add(peak);
        }

        var ranked = peaks.OrderByDescending(p => p.Score * p.Margin).ToArray();
        if (ranked.Length == 0) return Unchanged;
        foreach (var peak in ranked)
            if (!overrun && peak is { Score: >= .65, Margin: >= .12, Factor: <= .97 } &&
                StrongEntrances(peak, last, duration, samples)) return new(peak.Factor);

        // Several instrumental breaks can be cut independently. Require the
        // vocal boundaries above, since repeating backing loops can still match.
        var breaks = 0;
        for (var i = 1; i < lines.Length - 1; i++)
            if (lines[i].Text.Length == 0 && lines[i + 1].Start - lines[i].Start >= 4 && ++breaks == 2)
                return Unchanged;

        // Two independent distances between choruses can establish the rate
        // without contacting the provider. Overlapping copies of one interval cannot.
        foreach (var p in ranked)
        {
            if (ranked.Any(q => Math.Abs(q.Interval - p.Interval) > 5 && Math.Abs(q.Factor - p.Factor) <= .005))
                return new(p.Factor);
        }
        return new(1, ranked.Select(p => p.Factor).ToArray());
    }

    private static double? BreakScale(LyricsLine[] lines, double duration, ReadOnlySpan<float> samples)
    {
        var second = (int)Math.Round(samples.Length / duration);

        // A sustained drop into a quiet outro suggests where the last vocal
        // ends. A fade or extra silence alone is insufficient to retime lyrics.
        var outro = samples.Length;
        while (outro > 0 && samples[outro - 1] < .75f) outro--;
        if (outro < samples.Length * .85 || samples.Length - outro < 5 * second ||
            !Loud(samples.Slice(outro - second, second))) return null;

        var factor = duration * outro / samples.Length / lines[^1].Start;
        if (factor is < .85 or > .97) return null;

        // Independently require a mid-song break to land on an abrupt silence
        // at the same rate, with sound continuing at its original timestamp.
        for (var i = 1; i < lines.Length - 1; i++)
        {
            var gap = lines[i];
            if (gap.Text.Length != 0 || gap.Start < duration * .3 || gap.Start > duration * .8 ||
                lines[i + 1].Start - gap.Start < 2) continue;
            var original = (int)Math.Round(gap.Start / duration * samples.Length);
            if (!Loud(samples.Slice(original, second))) continue;
            var expected = (int)Math.Round(gap.Start / lines[^1].Start * outro);
            for (var start = expected - second / 2; start <= expected + second / 2; start++)
            {
                if (samples[start] > .2f || samples[start - 1] <= .2f ||
                    samples.Slice(start, second).ContainsAnyExceptInRange(0f, .2f) ||
                    samples.Slice(start - second, second).ContainsAnyExceptInRange(.3f, 1f)) continue;
                return factor;
            }
        }
        return null;
    }

    private static bool Loud(ReadOnlySpan<float> samples) => !samples.ContainsAnyExceptInRange(.75f, 1f);

    private static float[] Envelope(ReadOnlySpan<float> samples)
    {
        // Undo the display curve in WaveformData.Parse before measuring correlation.
        var envelope = new float[samples.Length];
        for (var i = 0; i < samples.Length; i++)
            envelope[i] = (float)(1 - Math.Pow(1 - samples[i], 1.5));
        return envelope;
    }

    // A shortened release can stop during a reprise. Establish the rate from
    // the part shared by both recordings, never from their total durations.
    internal static LyricsResult? TrimEnding(LyricsResult result, double duration, ReadOnlySpan<float> samples)
    {
        if (!CanCheck(result, duration) || samples.Length < duration * 4 || samples.Length > 4096 ||
            result.Document is not { Lines.Length: <= 256 } document || !Overruns(document, duration)) return null;

        var envelope = Envelope(samples);
        var factor = 0d;
        var through = 0d;
        var repeats = FindRepeats(document.Lines);
        foreach (var repeat in repeats)
        {
            if (repeat.Start > duration / 3 || repeat.Interval < duration / 2) continue;
            // A matching fragment of a longer chorus cannot override a mismatch
            // across the complete section.
            if (repeats.Any(longer => longer.Count > repeat.Count && longer.Start <= repeat.Start &&
                longer.End >= repeat.End && Math.Abs(longer.Interval - repeat.Interval) < 1)) continue;
            var peak = Measure(repeat, duration, envelope, ending: true);
            if (peak.Score < .7 || peak.Margin < .08) continue;
            if (factor != 0 && Math.Abs(factor - peak.Factor) > .005) return null;
            factor = peak.Factor;
            through = Math.Max(through, repeat.End);
        }
        if (factor == 0) return null;

        // Keep only the confirmed prefix. Don't flash a new line in the last
        // second, or stretch the removed verse over the surviving chorus.
        if (Math.Abs(factor - 1) < .005) factor = 1;
        var lines = document.Lines.TakeWhile(line => line.Start <= through && line.Start * factor <= duration - 1)
            .Select(line => line with { Start = line.Start * factor }).ToArray();
        return result with { Document = document with { Lines = lines, PlainText = string.Join('\n', lines.Select(l => l.Text)) } };
    }

    private readonly record struct Repeat(double Start, double Span, double Interval, int Count, double End);
    private readonly record struct Peak(double Interval, double Factor, double Score, double Margin, int Start, int Lag);

    private static List<Repeat> FindRepeats(LyricsLine[] lines)
    {
        var words = lines.Where(line => line.Text.Length != 0)
            .Select(line => (line.Start, Key: LyricsMatcher.Normalize(line.Text).Replace(" ", ""))).ToArray();
        var options = new List<Repeat>();
        for (var i = 0; i + 5 < words.Length; i++)
        {
            if (words[i].Key.Length == 0) continue;
            for (var j = i + 3; j + 2 < words.Length; j++)
            {
                var interval = words[j].Start - words[i].Start;
                if (interval < 25 || words[i].Key != words[j].Key) continue;
                var count = 0;
                var total = 0d;
                while (i + count < j && j + count < words.Length)
                {
                    var first = words[i + count];
                    var second = words[j + count];
                    var distance = second.Start - first.Start;
                    if (first.Key != second.Key || Math.Abs(distance - interval) > 1) break;
                    total += distance;
                    count++;
                }
                if (count < 3) continue;
                var span = words[i + count - 1].Start - words[i].Start;
                if (span < 5 || words.Skip(i).Take(count).Select(w => w.Key).Distinct().Take(3).Count() < 3) continue;
                options.Add(new(words[i].Start, span, total / count, count, words[j + count - 1].Start));
            }
        }
        var selected = new List<Repeat>();
        foreach (var r in options.OrderByDescending(r => r.Count).ThenByDescending(r => r.Span))
        {
            if (selected.Any(q => Math.Abs(q.Interval - r.Interval) < 1 && Math.Abs(q.Start - r.Start) < r.Span)) continue;
            selected.Add(r);
            if (selected.Count == 5) break;
        }
        return selected;
    }

    private static Peak Measure(Repeat repeat, double duration, ReadOnlySpan<float> samples, bool ending = false)
    {
        // Compare both sides of normal speed, including competing backing loops.
        var interval = repeat.Interval * samples.Length / duration;
        var min = (int)Math.Round(.76 * interval);
        var max = (int)Math.Round(1.2 * interval);
        var scores = new double[max - min];
        var bestLag = 0;
        var bestStart = 0;
        double best = 0;
        for (var lag = min; lag < max; lag++)
        {
            var factor = lag / interval;
            if (ending && (Math.Abs(factor - 1) > .04 || Math.Abs(duration - repeat.End * factor) > 6)) continue;
            var rate = lag / repeat.Interval;
            var start = Math.Max(0, (int)Math.Round((repeat.Start - 1) * rate));
            var end = Math.Min(samples.Length - lag, (int)Math.Round((repeat.Start + repeat.Span + 3) * rate));
            if (end - start < Math.Max(55, .85 * repeat.Span * rate)) continue;
            var first = samples[start..end];
            var second = samples[(start + lag)..(end + lag)];
            var score = Correlation(first, second);
            if (ending)
            {
                // A backing loop can produce a higher peak one bar away. Check
                // the entrances and require agreement across both halves.
                var onset = (int)Math.Round(repeat.Start * rate);
                var secondLength = (int)Math.Round(samples.Length / duration);
                var middle = first.Length / 2;
                if (!HasEntrance(samples, onset, secondLength, .02) ||
                    !HasEntrance(samples, onset + lag, secondLength, .06) ||
                    Correlation(first[..middle], second[..middle]) < .5 ||
                    Correlation(first[middle..], second[middle..]) < .5) continue;
            }
            scores[lag - min] = score;
            if (score <= best) continue;
            best = score;
            bestLag = lag;
            bestStart = (int)Math.Round(repeat.Start * rate);
        }
        // Neighboring samples belong to the same peak.
        var runnerUp = 0d;
        for (var i = 0; i < scores.Length; i++)
            if (Math.Abs(i + min - bestLag) > 3) runnerUp = Math.Max(runnerUp, scores[i]);
        return new(repeat.Interval, bestLag / interval, best, best - runnerUp, bestStart, bestLag);
    }

    private static bool StrongEntrances(Peak peak, double lastVocal, double duration, ReadOnlySpan<float> samples)
    {
        var secondLength = (int)Math.Round(samples.Length / duration);
        if (!HasEntrance(samples, peak.Start, secondLength) ||
            !HasEntrance(samples, peak.Start + peak.Lag, secondLength)) return false;
        // Only move the last sung line if its original timestamp falls in
        // a quiet tail (or past the end) and the new one has audible signal.
        var factor = peak.Factor;
        var original = (int)Math.Round(lastVocal / duration * samples.Length);
        var corrected = (int)Math.Round(original * factor);
        if (corrected + secondLength > samples.Length) return false;
        double before = 0, after = 0;
        for (var i = 0; i < secondLength; i++)
        {
            if (original + i < samples.Length) before += samples[original + i];
            after += samples[corrected + i];
        }
        return before / secondLength < .35 && (after - before) / secondLength > .2;
    }

    private static bool HasEntrance(ReadOnlySpan<float> samples, int start, int second, double threshold = .12)
    {
        if (start < 3 * second || start + 2 * second > samples.Length) return false;
        // Leave a second for a pickup before the first timestamped line.
        double rise = 0;
        for (var i = 0; i < 2 * second; i++) rise += samples[start + i] - samples[start - 3 * second + i];
        return rise / (2 * second) >= threshold;
    }

    private static double Correlation(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        double x = 0, y = 0, xx = 0, yy = 0, xy = 0;
        for (var i = 0; i < a.Length; i++)
        {
            double left = a[i], right = b[i];
            x += left; y += right;
            xx += left * left; yy += right * right; xy += left * right;
        }
        var varianceX = xx - x * x / a.Length;
        var varianceY = yy - y * y / a.Length;
        return varianceX > 0 && varianceY > 0 ? (xy - x * y / a.Length) / Math.Sqrt(varianceX * varianceY) : 0;
    }
}
