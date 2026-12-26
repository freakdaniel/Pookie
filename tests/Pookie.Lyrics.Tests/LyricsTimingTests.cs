using Xunit;

namespace Pookie.Lyrics.Tests;

public sealed class LyricsTimingTests : IDisposable
{
    private readonly string cache = Path.Combine(Path.GetTempPath(), "lyrics-timing-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(cache)) Directory.Delete(cache, true); }

    private const double Duration = 245.891;

    private static LyricsResult Timed() => new(LyricsStatus.Synced,
        LrcParser.Parse("[00:49.28]One\n[02:52.17]\n[02:56.30]Two\n[03:58.70]Three\n[04:02.19]",
            null, LrclibClient.Name, 1, "Song", "Artist"));

    private static float[] Waveform(int pause = 1191, int outro = 1673)
    {
        var samples = Enumerable.Repeat(.9f, 1800).ToArray();
        Array.Fill(samples, .1f, pause, 13);
        Array.Fill(samples, .5f, outro, samples.Length - outro);
        return samples;
    }

    [Fact]
    public void MatchingBreakAndOutroCorrectProgressiveDriftWithoutChangingCachedLines()
    {
        var source = Timed();
        var result = LyricsTiming.Align(source, Duration, Waveform());
        var document = result.Document!;
        Assert.InRange(document.Lines[0].Start, 46.45, 46.55);
        Assert.InRange(document.Lines[1].Start, 162.4, 162.6);
        Assert.InRange(document.Lines[^1].Start, 228.5, 228.6);
        Assert.Equal(1, document.ActiveLine(163));
        Assert.Equal(2, document.ActiveLine(167));
        Assert.Equal(49.28, source.Document!.Lines[0].Start);
        Assert.Same(result, LyricsTiming.Align(result, Duration, Waveform()));
    }

    [Theory]
    [InlineData(1260, 1673)] // Break already on time.
    [InlineData(1191, 1800)] // No outro.
    [InlineData(1191, 1773)] // Outro already on time.
    [InlineData(1205, 1673)] // Break and outro imply different rates.
    public void InsufficientEvidencePreservesOriginalTiming(int pause, int outro)
    {
        var source = Timed();
        Assert.Same(source, LyricsTiming.Align(source, Duration, Waveform(pause, outro)));
    }

    [Fact]
    public void BreakDetectionRequiresReliableWaveformAndExplicitEndOfVocals()
    {
        var source = Timed();
        Assert.Same(source, LyricsTiming.Align(source, Duration, []));
        Assert.Same(source, LyricsTiming.Align(source, double.NaN, Waveform()));
        Assert.False(LyricsTiming.CanCheck(new(LyricsStatus.Plain), Duration));
        var lines = source.Document!.Lines;
        lines[^1] = lines[^1] with { Text = "Last line" };
        Assert.Same(source, LyricsTiming.Align(source, Duration, Waveform()));
    }

    private static LyricsResult RepeatedPassage() => new(LyricsStatus.Synced,
        LrcParser.Parse("""
            [00:09.98]Intro
            [00:44.34]One
            [00:46.48]Two
            [00:48.85]Three
            [00:51.09]Four
            [00:53.42]Five
            [00:57.18]Six
            [01:18.93]Verse
            [01:54.46]One
            [01:56.35]Two
            [01:58.76]Three
            [02:00.82]Four
            [02:03.39]Five
            [02:06.73]Six
            [02:27.45]Outro
            """, null, LrclibClient.Name, 2, "Song", "Artist"));

    private static float[] RepeatedWaveform(int lag, int length = 200, bool entrances = true)
    {
        var random = new Random(42);
        var samples = Enumerable.Range(0, 1800).Select(_ => .4f + .5f * random.NextSingle()).ToArray();
        var start = (int)Math.Round(44.34 * lag / 69.86);
        for (var i = start; i < start + length; i++)
            samples[i + lag] = .7f * samples[i] + .3f * samples[i + lag];
        Array.Fill(samples, .15f, 1750, 50);
        if (entrances)
        {
            Array.Fill(samples, .35f, start - 36, 36);
            Array.Fill(samples, .35f, start + lag - 36, 36);
        }
        return samples;
    }

    [Fact]
    public void RepeatedChorusCorrectsDriftWithoutSilenceOrExplicitGaps()
    {
        const double duration = 150.335;
        var source = RepeatedPassage();
        var samples = RepeatedWaveform(781);
        Assert.True(LyricsTiming.CanCheck(source, duration));
        var result = LyricsTiming.Align(source, duration, samples);
        var document = result.Document!;
        Assert.InRange(document.Lines[0].Start, 9.30, 9.34);
        Assert.InRange(document.Lines[8].Start, 106.84, 106.90);
        Assert.InRange(document.Lines[^1].Start, 137.65, 137.70);
        Assert.Equal(8, document.ActiveLine(107));
        Assert.Same(result, LyricsTiming.Align(result, duration, samples));
        Assert.Same(source, LyricsTiming.Align(source, 161, samples));
    }

    [Fact]
    public void WeakOrAmbiguousRepeatsPreserveTheProviderTiming()
    {
        var source = RepeatedPassage();
        const double duration = 150.335;
        Assert.Same(source, LyricsTiming.Align(source, duration, RepeatedWaveform(781, 0)));
        Assert.Same(source, LyricsTiming.Align(source, duration, RepeatedWaveform(781, 90)));
        Assert.Same(source, LyricsTiming.Align(source, duration, RepeatedWaveform(781, entrances: false)));
        var loudEnding = RepeatedWaveform(781);
        Array.Fill(loudEnding, .8f, 1750, 50);
        Assert.Same(source, LyricsTiming.Align(source, duration, loudEnding));
        var periodic = Enumerable.Range(0, 1800).Select(i => (i % 7) / 7f).ToArray();
        Assert.Same(source, LyricsTiming.Align(source, duration, periodic));
        var lines = source.Document!.Lines;
        for (var i = 1; i < lines.Length; i++) lines[i] = lines[i] with { Text = "One" };
        Assert.False(LyricsTiming.CanCheck(source, duration));
    }

    private sealed class Provider(params LyricsCandidate[] candidates) : ILyricsProvider
    {
        public int Searches;
        public Task<LyricsCandidate?> GetAsync(LyricsQuery query, CancellationToken token) => throw new InvalidOperationException();
        public Task<LyricsCandidate[]> SearchAsync(string title, string artist, CancellationToken token)
        {
            Searches++;
            return Task.FromResult(candidates);
        }
    }

    private static LyricsCandidate Reference(long id, double duration) => new()
    {
        Id = id, Duration = duration, ArtistName = "Artist", TrackName = "Song",
        SyncedLyrics = string.Join("\n", RepeatedPassage().Document!.Lines.Select(line =>
            FormattableString.Invariant($"[{(int)line.Start / 60:00}:{line.Start % 60:00.00}]{line.Text}")))
    };

    [Theory]
    [InlineData(821, 153)]
    [InlineData(855, 147)]
    public async Task CorroboratedSmallDriftWorksInEitherDirectionAndReusesEvidence(int lag, double reference)
    {
        // Leave room for the slower recording to fit its final line.
        var candidate = Reference(1, reference);
        candidate = candidate with { SyncedLyrics = candidate.SyncedLyrics!.Replace("02:27.45", "02:25.00") };
        var provider = new Provider(candidate, candidate with { Id = 2 }, candidate with { Id = 3, Duration = 150 });
        using var service = new LyricsService(provider, cache);
        var track = new LyricsIdentity(1, "Song", "Artist", 150);
        var raw = new LyricsResult(LyricsStatus.Synced, candidate.ToDocument());
        var samples = RepeatedWaveform(lag, entrances: false);
        var corrected = await service.AlignAsync(raw, track, samples, default);
        Assert.InRange(corrected.Document!.Lines[^1].Start, 145d * 150 / reference - .25, 145d * 150 / reference + .25);
        Assert.Equal(145, raw.Document!.Lines[^1].Start);
        Assert.Same(corrected, await service.AlignAsync(corrected, track, samples, default));
        Assert.Equal(corrected.Document.Lines, (await service.AlignAsync(raw, track, samples, default)).Document!.Lines);
        Assert.Equal(1, provider.Searches);
    }

    [Fact]
    public async Task MultipleInstrumentalBreaksRequireVocalBoundariesEvenWithMatchingReleaseLengths()
    {
        var original = Reference(1, 161);
        var candidate = original with { SyncedLyrics = original.SyncedLyrics!
            .Replace("[00:44", "[00:30.00]\n[00:44").Replace("[01:54", "[01:40.00]\n[01:54") };
        var provider = new Provider(candidate, candidate with { Id = 2 });
        using var service = new LyricsService(provider, cache);
        var raw = new LyricsResult(LyricsStatus.Synced, candidate.ToDocument());
        var track = new LyricsIdentity(1, "Song", "Artist", 150.335);
        Assert.Same(raw, await service.AlignAsync(raw, track, RepeatedWaveform(781, entrances: false), default));
        Assert.NotSame(raw, await service.AlignAsync(raw, track, RepeatedWaveform(781), default));
        Assert.Equal(0, provider.Searches);
    }

    [Fact]
    public async Task ExistingOverrunningCacheCanUseAnExactAlternativeWithoutAWaveform()
    {
        var song = Reference(3, 90) with { SyncedLyrics = "[00:03]Intro\n[01:26]Last" };
        using var service = new LyricsService(new Provider(song), cache);
        var result = await service.AlignAsync(RepeatedPassage(), new(1, "Song", "Artist", 90), [], default);
        Assert.Equal(song.Id, result.Document!.ProviderId);
        Assert.Equal(LyricsStatus.Synced, result.Status);
    }

    [Fact]
    public async Task AShorterTimelineAloneCannotJustifySelectingAnotherVersion()
    {
        var shortSong = Reference(3, 90) with { SyncedLyrics = "[00:03]Intro\n[01:26]Last" };
        var live = shortSong with { TrackName = "Song (Live)" };
        var differentLength = shortSong with { Id = 4, Duration = 94 };
        using var service = new LyricsService(new Provider(live, differentLength), cache);
        var raw = RepeatedPassage();
        var result = await service.AlignAsync(raw, new(1, "Song", "Artist", 90), [], default);
        Assert.Equal(LyricsStatus.Plain, result.Status);
        Assert.Equal(raw.Document!.PlainText, result.Document!.PlainText);
    }

    [Fact]
    public async Task DuplicateIdsAndConflictingDurationsCannotConfirmADrift()
    {
        var other = Reference(4, 153) with { SyncedLyrics = Reference(4, 153).SyncedLyrics!.Replace("00:09.98", "00:02.00") };
        var provider = new Provider(Reference(1, 153), Reference(1, 153), Reference(2, 150), other);
        using var service = new LyricsService(provider, cache);
        var raw = RepeatedPassage();
        Assert.Same(raw, await service.AlignAsync(raw, new(1, "Song", "Artist", 150), RepeatedWaveform(821), default));
        Assert.Equal(1, provider.Searches);
    }

    [Fact]
    public async Task TwoIndependentIntervalsCanConfirmDriftWithoutNetwork()
    {
        var lines = new List<LyricsLine>();
        var random = new Random(7);
        var samples = Enumerable.Range(0, 1800).Select(_ => random.NextSingle()).ToArray();
        foreach (var start in new[] { 10, 70, 150 })
        {
            for (var i = 0; i < 6; i++) lines.Add(new(start + i * 3, "Verse " + i));
            if (start != 10) Array.Copy(samples, 81, samples, 81 + (start - 10) * 9, 180);
        }
        var document = RepeatedPassage().Document! with { Lines = lines.ToArray() };
        var provider = new Provider();
        using var service = new LyricsService(provider, cache);
        var result = await service.AlignAsync(new(LyricsStatus.Synced, document), new(1, "Song", "Artist", 196), samples, default);
        Assert.Equal(147, result.Document!.Lines[12].Start, 2);
        Assert.Equal(0, provider.Searches);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImpossibleTimelineUsesMatchingFallbackOrKeepsTheText(bool found)
    {
        var raw = RepeatedPassage();
        var alternative = LrcParser.Parse("[00:05]First\n[01:23]Last", null, "other", null, "Song", "Artist");
        using var service = new LyricsService(new Provider(), cache, (_, _, _) =>
            Task.FromResult(found ? alternative : null));
        var result = await service.AlignAsync(raw, new(1, "Song", "Artist", 90), [], default);
        if (found) Assert.Same(alternative, result.Document);
        else
        {
            Assert.Equal(LyricsStatus.Plain, result.Status);
            Assert.Empty(result.Document!.Lines);
            Assert.Equal(raw.Document!.PlainText, result.Document.PlainText);
        }
        Assert.NotEmpty(raw.Document!.Lines);
    }

    [Fact]
    public async Task ShortenedOutroKeepsTheConfirmedPrefixAndDoesNotSqueezeInTheMissingVerse()
    {
        var source = CutSource();
        using var service = new LyricsService(new Provider(), cache);
        foreach (var factor in new[] { 1, .98, 1.02 })
        {
            var track = new LyricsIdentity(1, "Song", "Artist", 120 * factor);
            var samples = CutWaveform();
            var result = await service.AlignAsync(source, track, samples, default);
            Assert.Equal(LyricsStatus.Synced, result.Status);
            var document = result.Document!;
            Assert.Equal(11, document.Lines.Length);
            Assert.Equal(117 * factor, document.Lines[^1].Start, 3);
            Assert.Equal(6, document.ActiveLine(105 * factor + .1));
            Assert.DoesNotContain("Removed", document.PlainText);
            Assert.Same(result, await service.AlignAsync(result, track, samples, default));
        }
        Assert.Equal(13, source.Document!.Lines.Length);
        Assert.Contains("Removed", source.Document.PlainText);
    }

    private static LyricsResult CutSource() => new(LyricsStatus.Synced,
        LrcParser.Parse("""
            [00:15]One
            [00:18]Two
            [00:21]Three
            [00:24]Four
            [00:27]Five
            [00:42]Verse
            [01:45]One
            [01:48]Two
            [01:51]Three
            [01:54]Four
            [01:57]Five
            [02:03]Removed
            [02:45]End
            """, null, LrclibClient.Name, 3, "Song", "Artist"));

    private static float[] CutWaveform(int matched = 160)
    {
        var random = new Random(18);
        var samples = Enumerable.Range(0, 1200).Select(_ => .5f + .5f * random.NextSingle()).ToArray();
        Array.Fill(samples, .2f, 120, 25);
        Array.Fill(samples, .2f, 1020, 25);
        Array.Copy(samples, 140, samples, 1040, matched);
        return samples;
    }

    [Fact]
    public async Task VersionSpecificTranscriptWinsOverTrimmingAndOfflineCutStillWorks()
    {
        var source = CutSource();
        var release = Reference(4, 120) with { SyncedLyrics = "[00:14]New intro\n[01:58]New ending" };
        var track = new LyricsIdentity(1, "Song", "Artist", 120);
        using var online = new LyricsService(new Provider(release), cache);
        var exact = await online.AlignAsync(source, track, CutWaveform(), default);
        Assert.Equal(release.Id, exact.Document!.ProviderId);
        using var offline = new LyricsService(new Provider(), cache, (_, _, _) => throw new HttpRequestException());
        var trimmed = await offline.AlignAsync(source, track, CutWaveform(), default);
        Assert.Equal(117, trimmed.Document!.Lines[^1].Start);
        var preview = await offline.AlignAsync(source, track with { TimingAvailable = false }, CutWaveform(), default);
        Assert.Equal(LyricsStatus.Plain, preview.Status);
    }

    [Fact]
    public void AnOverrunAloneOrAPartialLoopDoesNotEstablishACut()
    {
        var source = CutSource();
        Assert.Null(LyricsTiming.TrimEnding(source, 120, []));
        Assert.Null(LyricsTiming.TrimEnding(source, 120, CutWaveform(80)));
        Assert.Null(LyricsTiming.TrimEnding(source, 120, new float[1200]));
        Assert.Null(LyricsTiming.TrimEnding(source, 165, CutWaveform()));
        Assert.Null(LyricsTiming.TrimEnding(source, 140, CutWaveform()));
        var unchanged = CutWaveform();
        Array.Fill(unchanged, 1f, 1020, 20);
        Assert.Null(LyricsTiming.TrimEnding(source, 120, unchanged));
    }

    [Fact]
    public async Task PreviewAndCancellationDoNotStartTimingSearch()
    {
        var provider = new Provider();
        using var service = new LyricsService(provider, cache);
        var track = new LyricsIdentity(1, "Song", "Artist", 150);
        var samples = RepeatedWaveform(821);
        var result = await service.AlignAsync(RepeatedPassage(), track with { TimingAvailable = false }, samples, default);
        Assert.Equal(LyricsStatus.Plain, result.Status);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.AlignAsync(RepeatedPassage(), track, samples, new CancellationToken(true)));
        Assert.Equal(0, provider.Searches);
    }
}
