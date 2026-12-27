using Pookie.App.Storage;
using Pookie.SoundCloud;
using System.Text.Json;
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

    private static LyricsCandidate Studio(long id) => new()
    {
        Id = id, Duration = 108, ArtistName = "Artist", TrackName = "Song",
        SyncedLyrics = """
            [00:10]First
            [00:12]One
            [00:15]Two
            [00:18]Three
            [00:21]Four
            [00:24]Five
            [00:38]Verse
            [01:12]One
            [01:15]Two
            [01:18]Three
            [01:21]Four
            [01:24]Five
            [01:45]Last
            [01:47]
            """
    };

    private static float[] WithExtraTime(int intro, int duration = 126)
    {
        var random = new Random(31);
        var samples = Enumerable.Range(0, duration * 10).Select(_ => .5f + .5f * random.NextSingle()).ToArray();
        var start = (12 + intro) * 10;
        Array.Fill(samples, .1f, start - 30, 30);
        Array.Copy(samples, start - 10, samples, start + 590, 160);
        return samples;
    }

    [Theory]
    [InlineData("Song (Tour Version)", 126, 18)]
    [InlineData("Artist — Song (Extended Intro)", 126, 18)]
    [InlineData("Artist - Song (с intro concert)", 117, 9)]
    [InlineData("Artist - Song (Intro Concert)", 117, 9)]
    [InlineData("Song (Concert Intro)", 117, 9)]
    [InlineData("Song (с интро)", 117, 9)]
    [InlineData("Song (Tour Version)", 126, 0)]
    public async Task ExtraTimeShiftsEveryLineOnlyWhenTheChorusMoves(string title, int duration, int intro)
    {
        var raw = new LyricsResult(LyricsStatus.Synced, Studio(1).ToDocument());
        var track = new LyricsIdentity(1, title, "Artist", duration);
        var provider = new Provider(Studio(1), Studio(2), Studio(3) with { Duration = 125 });
        using var service = new LyricsService(provider, cache);
        var samples = WithExtraTime(intro, duration);
        Assert.Equal(LyricsStatus.Plain, LyricsTiming.InitialDisplay(raw, track).Status);
        var result = await service.AlignAsync(raw, track, samples, default);
        Assert.Equal(LyricsStatus.Synced, result.Status);
        Assert.Equal(raw.Document!.Lines.Select(l => l.Start + intro), result.Document!.Lines.Select(l => l.Start));
        Assert.Equal(-1, result.Document.ActiveLine(9.9 + intro));
        Assert.Equal(1, result.Document.ActiveLine(12 + intro));
        Assert.Equal(10, raw.Document.Lines[0].Start);
        Assert.Same(result, await service.AlignAsync(result, track, samples, default));
        Assert.Equal(1, provider.Searches);
    }

    [Fact]
    public async Task UntaggedIntroNeedsBothAWaveformMatchAndIndependentDurations()
    {
        var raw = new LyricsResult(LyricsStatus.Synced, Studio(1).ToDocument());
        var provider = new Provider(Studio(1), Studio(2), Studio(3) with { Duration = 117 });
        using var service = new LyricsService(provider, cache);
        var track = new LyricsIdentity(1, "Song", "Artist", 117);
        Assert.Same(raw, await service.AlignAsync(raw, track, WithExtraTime(0, 117), default));
        Assert.Same(raw, await service.AlignAsync(raw, track, new float[1170], default));
        Assert.Same(raw, await service.AlignAsync(raw, track, [], default));
        Assert.Equal(0, provider.Searches);

        var samples = WithExtraTime(9, 117);
        var shifted = await service.AlignAsync(raw, track, samples, default);
        Assert.Equal(raw.Document!.Lines.Select(l => l.Start + 9), shifted.Document!.Lines.Select(l => l.Start));
        Assert.Equal(-1, shifted.Document.ActiveLine(18.9));
        Assert.Equal(0, shifted.Document.ActiveLine(19));
        Assert.Same(shifted, await service.AlignAsync(shifted, track, samples, default));
        Assert.Equal(shifted.Document.Lines, (await service.AlignAsync(raw, track, samples, default)).Document!.Lines);
        Assert.Equal(1, provider.Searches);

        using var ambiguous = new LyricsService(new Provider(Studio(1), Studio(2) with { Duration = 117 }), cache);
        Assert.Same(raw, await ambiguous.AlignAsync(raw, track, samples, default));
    }

    [Fact]
    public async Task ExtraTimeAndRepeatedBeatDoNotProveASlowdownWithoutBothEntrances()
    {
        var raw = new LyricsResult(LyricsStatus.Synced, Studio(1).ToDocument());
        var provider = new Provider(Studio(1), Studio(2));
        using var service = new LyricsService(provider, cache);
        var track = new LyricsIdentity(1, "Song", "Artist", 117);
        // The entire 108-second waveform plays over 117 seconds. Both copies
        // match, but initially only the first has a clear entrance.
        var samples = WithExtraTime(0, 108);
        Array.Fill(samples, .9f, 690, 20);
        Assert.Same(raw, await service.AlignAsync(raw, track, samples, default));
        Array.Fill(samples, .1f, 690, 20);
        var slower = await service.AlignAsync(raw, track, samples, default);
        Assert.Equal(12 * 117d / 108, slower.Document!.Lines[1].Start, 3);
        Assert.Equal(72 * 117d / 108, slower.Document.Lines[7].Start, 3);
    }

    [Fact]
    public async Task UnverifiedTourTimingDoesNotEnableHighlightingOrSeek()
    {
        var raw = new LyricsResult(LyricsStatus.Synced, Studio(1).ToDocument());
        var track = new LyricsIdentity(1, "Song (Tour Version)", "Artist", 126);
        using var service = new LyricsService(new Provider(Studio(1), Studio(2)), cache);
        var missing = await service.AlignAsync(raw, track, [], default);
        Assert.Equal(LyricsStatus.Plain, missing.Status);
        Assert.Equal(raw.Document!.PlainText, missing.Document!.PlainText);
        Assert.Empty(missing.Document.Lines);
        Assert.Equal(LyricsStatus.Plain, (await service.AlignAsync(raw, track, new float[1260], default)).Status);
        using var inconclusive = new LyricsService(new Provider(Studio(1), Studio(1)), cache);
        Assert.Equal(LyricsStatus.Plain, (await inconclusive.AlignAsync(raw, track, WithExtraTime(18), default)).Status);
        Assert.Same(raw, LyricsTiming.InitialDisplay(raw, track with { Title = "Song" }));
        Assert.Same(raw, LyricsTiming.InitialDisplay(raw, track with { Title = "Intro" }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CachedRecordingDistinguishesIntroFromOutroWithoutRepeatedLyrics(bool intro)
    {
        var paths = new AppDataPaths(cache);
        var disk = new WaveformDiskCache(paths);
        var random = new Random(7);
        var studio = Enumerable.Range(0, 1080).Select(_ => random.Next(20, 200)).ToArray();
        var extra = Enumerable.Range(0, 460).Select(_ => random.Next(20, 200)).ToArray();
        static byte[] Encode(int[] samples) => JsonSerializer.SerializeToUtf8Bytes(new { height = 200, samples });
        var recording = Encode(intro ? [.. extra, .. studio] : [.. studio, .. extra]);
        using var json = JsonDocument.Parse(recording);
        var samples = WaveformData.Parse(json.RootElement);
        await disk.WriteAsync("tour", recording, default);
        await disk.WriteAsync("broken", "{"u8.ToArray(), default);
        var raw = new LyricsResult(LyricsStatus.Synced,
            LrcParser.Parse("[00:01]First\n[00:43]Verse\n[01:47]Last", null, LrclibClient.Name, 1, "Song", "Artist"));
        var identity = new LyricsIdentity(1, "Song (Tour Version)", "Artist", 154);
        var provider = new Provider();
        using var service = new LyricsService(provider, paths.Cache) { Waveforms = disk };
        Assert.Equal(LyricsStatus.Plain, (await service.AlignAsync(raw, identity, samples, default)).Status);
        await disk.WriteAsync("studio", Encode(studio), default);
        var aligned = await service.AlignAsync(raw, identity, samples, default);
        Assert.Equal(LyricsStatus.Synced, aligned.Status);
        Assert.Equal(intro ? 47 : 1, aligned.Document!.Lines[0].Start);
        Assert.Equal(intro ? 153 : 107, aligned.Document.Lines[^1].Start);
        Assert.Equal(1, raw.Document!.Lines[0].Start);
        Assert.Equal(0, provider.Searches);
    }

    [Fact]
    public async Task ATrimmedCachedUploadDoesNotMoveAnAlreadyConfirmedIntro()
    {
        var paths = new AppDataPaths(cache);
        var disk = new WaveformDiskCache(paths);
        var raw = new LyricsResult(LyricsStatus.Synced, Studio(1).ToDocument());
        var track = new LyricsIdentity(1, "Song (Tour Version)", "Artist", 126);
        var samples = WithExtraTime(18);
        using var service = new LyricsService(new Provider(Studio(1), Studio(2)), paths.Cache) { Waveforms = disk };
        var before = await service.AlignAsync(raw, track, samples, default);
        Assert.Equal(28, before.Document!.Lines[0].Start);

        // A second upload trimmed 200 ms from the beginning of the studio recording.
        var shorter = samples[182..].Select(x => (int)Math.Round((1 - Math.Pow(1 - x, 1.5)) * 1000)).ToArray();
        await disk.WriteAsync("trimmed", JsonSerializer.SerializeToUtf8Bytes(new { height = 1000, samples = shorter }), default);
        using var offline = new LyricsService(new Provider(), paths.Cache) { Waveforms = disk };
        var fallback = await offline.AlignAsync(raw, track, samples, default);
        Assert.Equal(28.2, fallback.Document!.Lines[0].Start, 3);

        var after = await service.AlignAsync(raw, track, samples, default);
        Assert.Equal(before.Document.Lines, after.Document!.Lines);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task TourWithoutCachedRecordingNeedsBothCutAndRepeatedPassage(bool cut, bool repeat, bool sync)
    {
        var raw = new LyricsResult(LyricsStatus.Synced, LrcParser.Parse("""
            [00:00.50]One
            [00:06.50]Two
            [00:12.50]Three
            [00:18.50]Four
            [00:24.50]Five
            [00:40]Verse
            [01:00.50]One
            [01:06.50]Two
            [01:12.50]Three
            [01:18.50]Four
            [01:24.50]Five
            [01:47]Last
            """, null, LrclibClient.Name, 1, "Song", "Artist"));
        var random = new Random(61);
        var samples = Enumerable.Range(0, 1540).Select(_ => .55f + .3f * random.NextSingle()).ToArray();
        if (cut) Array.Fill(samples, .1f, 0, 460);
        if (repeat) Array.Copy(samples, 500, samples, 1100, 210);
        var track = new LyricsIdentity(1, "Song (Tour Version)", "Artist", 154);
        var provider = new Provider();
        using var service = new LyricsService(provider, cache);
        var aligned = await service.AlignAsync(raw, track, samples, default);
        if (!sync)
        {
            Assert.Equal(LyricsStatus.Plain, aligned.Status);
            Assert.Empty(aligned.Document!.Lines);
            return;
        }
        Assert.Equal(LyricsStatus.Synced, aligned.Status);
        Assert.Equal(46.5, aligned.Document!.Lines[0].Start);
        Assert.Equal(-1, aligned.Document.ActiveLine(46.4));
        Assert.Equal(0, aligned.Document.ActiveLine(46.5));
        Assert.Equal(0, provider.Searches);
        Assert.Same(aligned, await service.AlignAsync(aligned, track, samples, default));

        // Two equally plausible cuts around a short pause are ambiguous.
        Array.Fill(samples, .8f, 0, 440);
        Array.Fill(samples, .8f, 460, 10);
        Assert.Equal(LyricsStatus.Plain, (await service.AlignAsync(raw, track, samples, default)).Status);
    }

    [Fact]
    public async Task PreferTourSpecificLyricsEvenWhenStudioMetadataIsCloser()
    {
        var track = new LyricsIdentity(1, "Song (Tour Version)", "Artist", 126);
        var studio = Studio(1) with { Duration = 126 };
        var tour = Studio(2) with { TrackName = track.Title, Duration = 125 };
        Assert.False(LyricsMatcher.CanStopSearch(track, studio));
        Assert.Equal(tour.Id, LyricsMatcher.Choose(track, [studio, tour])!.Id);
        var raw = new LyricsResult(LyricsStatus.Synced, tour.ToDocument());
        Assert.Same(raw, LyricsTiming.InitialDisplay(raw, track));
        using var service = new LyricsService(new Provider(), cache);
        Assert.Same(raw, await service.AlignAsync(raw, track, [], default));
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
