using System.Net;
using System.Text.Json;
using Pookie.App;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Lyrics.Tests;

public sealed class LyricsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "pookie-lyrics-test-" + Guid.NewGuid().ToString("N"));
    private readonly LyricsIdentity track = new(17, "Песня", "Артист", 180);
    private static LyricsCandidate Candidate(long id = 1) => new()
    { Id = id, TrackName = "Песня", ArtistName = "Артист", Duration = 180, SyncedLyrics = "[00:01.00]Первая\n[00:04.00]Вторая", PlainLyrics = "Первая\nВторая" };
    private LyricsService Service(ILyricsProvider provider, TimeProvider? clock = null) => new(provider, Path.Combine(root, "Cache"), clock ?? new Clock());

    [Fact] public void LrcGroupsSimultaneousLinesPreservesChorusAndAppliesFileOffset()
    {
        var document = LrcParser.Parse("[ar:Artist]\n[offset:+500]\n[00:01.250][00:09.00]Припев\n[00:01.250]Другая строка\n[00:04.00]\n[00:70.00]bad", null, "test", null, "", "");
        Assert.Equal(3, document.Lines.Length); Assert.Equal(.75, document.Lines[0].Start);
        Assert.Equal("Припев\nДругая строка", document.Lines[0].Text);
        Assert.Equal("", document.Lines[1].Text); Assert.Equal("Припев", document.Lines[2].Text);
        Assert.Equal(-1, document.ActiveLine(.7)); Assert.Equal(0, document.ActiveLine(1));
        Assert.Equal(2, document.ActiveLine(10)); Assert.Equal(0, document.ActiveLine(2));
    }

    [Fact] public void PlainTextAndMalformedLrcDoNotInventTimestamps()
    {
        var document = LrcParser.Parse("[ti:test]\nПросто текст", null, "test", null, "", "");
        Assert.Empty(document.Lines); Assert.Equal("Просто текст", document.PlainText);
        Assert.Equal(LyricsStatus.Plain, document.Status);
    }

    [Fact] public void EnhancedLrcHidesWordMarkersAndKeepsLineTiming()
    {
        var document = LrcParser.Parse("""
            [offset:+500]
            [00:02.00][00:09.00]<00:02.00>Первая <00:02.55>строка <3<00:03.00>
            [00:04.00]<00:04.00>
            [00:05.00]<00:05.00>По<00:05.2>слогам<00:06.00>
            """, null, LrcRedSearch.Name, null, "", "");
        Assert.Equal(new[] { 1.5, 3.5, 4.5, 8.5 }, document.Lines.Select(line => line.Start));
        Assert.Equal(new[] { "Первая строка <3", "", "Послогам", "Первая строка <3" },
            document.Lines.Select(line => line.Text));
        Assert.Equal("Первая строка <3\n\nПослогам\nПервая строка <3", document.PlainText);
        Assert.Equal(2, document.ActiveLine(4.6));
    }

    [Theory]
    [InlineData("[ti:Тест]\n<00:02>Строка<00:04.000>", null)]
    [InlineData(null, "<00:02>Строка<00:04.000>")]
    public void PlainLyricsAlsoHideWordMarkers(string? lrc, string? plain)
    {
        var document = LrcParser.Parse(lrc, plain, LrcRedSearch.Name, null, "", "");
        Assert.Equal(LyricsStatus.Plain, document.Status);
        Assert.Equal("Строка", document.PlainText);
    }

    [Fact] public void MatchingAllowsSmallDurationDifferencesButRejectsOtherVersionsAndUnrelatedArtists()
    {
        Assert.True(LyricsMatcher.Matches(track with { Title = "Артист — Песня [prod. Person]", Artist = "Uploader" }, Candidate()));
        Assert.True(LyricsMatcher.Matches(track with { Duration = 185 }, Candidate()));
        Assert.False(LyricsMatcher.Matches(track with { Duration = 200 }, Candidate()));
        Assert.False(LyricsMatcher.Matches(track with { Title = "Песня (Sped Up)", Duration = 145 }, Candidate()));
        Assert.False(LyricsMatcher.Matches(track with { Artist = "Uploader" }, Candidate()));
        Assert.True(LyricsMatcher.Matches(track, Candidate() with { ArtistName = "Артист & Другой" }));
        Assert.False(LyricsMatcher.Matches(track, Candidate() with { Duration = double.NaN }));
    }

    [Fact] public void RankingPrefersSyncedThenClosestDurationAndBreaksTiesDeterministically()
    {
        var plain = Candidate() with { SyncedLyrics = null };
        var timed = Candidate(2) with { Duration = 184 };
        var nearest = Candidate(3) with { Duration = 180.5 };
        Assert.Equal(2, LyricsMatcher.Choose(track, [plain, timed])!.Id);
        Assert.Equal(3, LyricsMatcher.Choose(track, [plain, timed, nearest])!.Id);
        Assert.Equal(1, LyricsMatcher.Choose(track, [Candidate(2) with { SyncedLyrics = "[00:06]Другая" }, Candidate()])!.Id);
        Assert.Equal(1, LyricsMatcher.Choose(track, [Candidate(), Candidate(2)])!.Id);
    }

    [Fact] public void SmallSpellingDifferencesAreScoredWithoutAcceptingUnrelatedSongs()
    {
        var identity = track with { Title = "Ночная история", Artist = "Исполнитель" };
        Assert.True(LyricsMatcher.Matches(identity, Candidate() with { TrackName = "Ночная исторя", ArtistName = "Исполнитель" }));
        Assert.False(LyricsMatcher.Matches(identity, Candidate() with { TrackName = "Другая песня", ArtistName = "Исполнитель" }));
    }

    [Fact] public async Task FragmentRecoversMisspellingAfterCachedMissWithoutBroadeningTheArtist()
    {
        var identity = new LyricsIdentity(1745121285, "Даже моя бейби не знает", "Poshlaya Molly", 208.065);
        var hit = Candidate(11045564) with { TrackName = "Даже моя бэйби не знает", ArtistName = identity.Artist, Duration = 208 };
        var provider = new Provider { SearchResult = (title, artist) => title == "даже моя" && artist == identity.Artist
            ? [hit with { Id = 1, ArtistName = "Another Artist" }, hit with { Id = 2, Duration = 213 }, hit] : [] };
        var cache = Path.Combine(root, "Cache");
        var clock = new Clock();
        using var service = new LyricsService(provider, cache, clock);
        await File.WriteAllTextAsync(Path.Combine(cache, $"{identity.TrackId}-{identity.Fingerprint}.json"),
            JsonSerializer.Serialize(new LyricsCacheRecord(identity.Fingerprint, clock.GetUtcNow(), new(LyricsStatus.NotFound),
                SelectionVersion: 3), LyricsJson.Default.LyricsCacheRecord));
        Assert.Equal(hit.Id, (await service.ResolveAsync(identity, default)).Document?.ProviderId);
        Assert.Equal(("даже моя", identity.Artist), provider.Searches.Last());
    }

    [Theory]
    [InlineData("The Weekend - House Of Balloons (𝙉𝙞𝙜𝙝𝙩𝙘𝙤𝙧𝙚 & ℝ𝕖𝕧𝕖𝕣𝕓)", 366.864, 7)]
    [InlineData("The Weekend - House Of Balloons speed up", 366.864, 5)]
    [InlineData("The Weekend - House Of Balloons", 412.5, 5)]
    public async Task ShortTitleRechecksCachedMissAndOnlyScalesSpeedEdits(string title, double duration, int version)
    {
        var identity = new LyricsIdentity(1937461631, title, "Uploader", duration);
        var hit = Candidate(41888817) with
        {
            TrackName = "House Of Balloons / Glass Table Girls", ArtistName = "The weekend", Duration = 412
        };
        var provider = new Provider { SearchResult = (song, artist) =>
            song == "House Of Balloons" && artist == "The Weekend" ? [hit] : [] };
        using var service = Service(provider);
        var miss = new LyricsCacheRecord(identity.Fingerprint, DateTimeOffset.UtcNow, new(LyricsStatus.NotFound), SelectionVersion: version);
        await File.WriteAllTextAsync(Path.Combine(root, "Cache", $"{identity.TrackId}-{identity.Fingerprint}.json"),
            JsonSerializer.Serialize(miss, LyricsJson.Default.LyricsCacheRecord));

        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(LyricsStatus.Synced, result.Status);
        Assert.Equal(hit.Id, result.Document!.ProviderId);
        Assert.Equal(hit.TrackName, result.Document.Title);
        Assert.Equal(duration < 412 ? 4 * duration / 412 : 4, result.Document.Lines[1].Start, 6);
        var calls = provider.Calls;
        var cached = await service.ResolveAsync(identity, default);
        Assert.Equal(result.Document.Lines, cached.Document!.Lines);
        Assert.Equal(calls, provider.Calls);
    }

    [Fact] public async Task CompoundTitleNeedsOneContinuationAndCannotDisplaceAFullMatch()
    {
        var identity = track with { Title = "Первая песня" };
        var hit = Candidate() with { TrackName = "Первая песня / Вторая песня" };
        var duplicate = hit with { Id = 2, TrackName = "Первая песня／Вторая песня", Duration = 181 };
        var provider = new Provider { Search = [duplicate, hit] };
        using var service = Service(provider);
        Assert.Equal(hit.Id, (await service.ResolveAsync(identity, default)).Document?.ProviderId);
        provider.Search = [hit, duplicate with { TrackName = "Первая песня ∕ Другая песня" }];
        Assert.Equal(LyricsStatus.NotFound, (await service.ResolveAsync(identity, default, force: true)).Status);
        provider.Search = [hit, Candidate(3) with { TrackName = identity.Title, SyncedLyrics = null }];
        Assert.Equal(3, (await service.ResolveAsync(identity, default, force: true)).Document?.ProviderId);
    }

    [Theory]
    [InlineData("Первая песня / Вторая песня", "Другой артист", 180)]
    [InlineData("Первая песня / Вторая песня", "Артист", 183)]
    [InlineData("Первая песня / Вторая песня", "Артист", 0)]
    [InlineData("Первая песня / Вторая песня (Live)", "Артист", 180)]
    [InlineData("Первая песня / Remix", "Артист", 180)]
    [InlineData("Первая песня / ", "Артист", 180)]
    [InlineData("Первая песня и ещё / Вторая песня", "Артист", 180)]
    [InlineData("Вторая песня / Первая песня", "Артист", 180)]
    public void ShortTitleRequiresExactFirstPartArtistVersionAndDuration(string title, string artist, double duration)
    {
        var candidate = Candidate() with { TrackName = title, ArtistName = artist, Duration = duration };
        Assert.Null(LyricsMatcher.ChooseCompoundTitle(track with { Title = "Первая песня" }, [candidate]));
    }

    [Fact] public void CompoundSpeedEditRejectsAnExcerptOrUnknownTiming()
    {
        var identity = track with { Title = "Первая песня (nightcore)" };
        var candidate = Candidate() with { TrackName = "Первая песня / Вторая песня", Duration = 210 };
        Assert.Null(LyricsMatcher.ChooseCompoundTitle(identity with { Duration = 110 }, [candidate]));
        Assert.Null(LyricsMatcher.ChooseCompoundTitle(identity with { Duration = 0 }, [candidate]));
        Assert.Null(LyricsMatcher.ChooseCompoundTitle(identity with { TimingAvailable = false }, [candidate]));
        Assert.Null(LyricsMatcher.ChooseCompoundTitle(identity, [candidate with { Duration = 175 }]));
    }

    [Fact] public async Task GuestCreditsInUploadTitleRecoverCachedMissAndPreferClosestSyncedRelease()
    {
        var identity = new LyricsIdentity(2053367544, "распять +madk1d, greyrock", "tewiq", 118.361);
        var hit = Candidate(41093254) with { TrackName = "распять", ArtistName = "greyrock, tewiq, madk1d", Duration = 119 };
        var provider = new Provider { SearchResult = (title, artist) => title == hit.TrackName && artist == identity.Artist
            ? [hit with { Id = 1, ArtistName = "tewiq", Duration = 118 }, hit with { Id = 2, Duration = 120 }, hit] : [] };
        using var service = Service(provider);
        await File.WriteAllTextAsync(Path.Combine(root, "Cache", $"{identity.TrackId}-{identity.Fingerprint}.json"),
            JsonSerializer.Serialize(new LyricsCacheRecord(identity.Fingerprint, DateTimeOffset.UtcNow, new(LyricsStatus.NotFound),
                SelectionVersion: 5), LyricsJson.Default.LyricsCacheRecord));
        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(LyricsStatus.Synced, result.Status);
        Assert.Equal(hit.Id, result.Document!.ProviderId);
        Assert.Equal((hit.TrackName, identity.Artist), provider.Searches.Last());
        var calls = provider.Calls;
        await service.ResolveAsync(identity, default);
        Assert.Equal(calls, provider.Calls);
    }

    [Theory]
    [InlineData("Песня", "Другой, Гость, Дуэт", 180)]
    [InlineData("Песня", "Артист, Гость", 180)]
    [InlineData("Песня (Live)", "Артист, Гость, Дуэт", 180)]
    [InlineData("Песня", "Артист, Гость, Дуэт", 183)]
    public async Task StrippingGuestCreditsRequiresAllArtistsTitleAndDuration(string title, string artist, double duration)
    {
        var identity = track with { Title = "Песня +Гость, Дуэт" };
        using var service = Service(new Provider { Search = [Candidate() with { TrackName = title, ArtistName = artist, Duration = duration }] });
        Assert.Equal(LyricsStatus.NotFound, (await service.ResolveAsync(identity, default)).Status);
    }

    [Fact] public async Task LiteralPlusTitleWinsWithoutTryingGuestCredits()
    {
        var identity = track with { Title = "Love + War" };
        var provider = new Provider { Exact = Candidate() with { TrackName = identity.Title } };
        using var service = Service(provider);
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(identity, default)).Status);
        Assert.Empty(provider.Searches);
        Assert.Null(LyricsMatcher.GuestCredits("Song + Remix"));
        Assert.Null(LyricsMatcher.GuestCredits("Song + 1"));
    }

    [Theory]
    [InlineData("Ma dernière chansson", "Ma dernière chanson", true)]
    [InlineData("さくらが咲いている", "さくらの咲いている", true)]
    [InlineData("Album track 12", "Album track 13", false)]
    [InlineData("Goodnight moon", "Goodnight moon (Live)", false)]
    [InlineData("Sun", "Son", false)]
    public void SpellingComparisonUsesTheWholeTitle(string expected, string actual, bool close)
        => Assert.Equal(close, LyricsMatcher.CloseTitle(expected, actual));

    [Fact] public void UnspacedTitleFragmentsRetainWholeCharacters()
        => Assert.Equal(new[] { "𠮷野の桜", "咲いてる" }, LyricsMatcher.TitleFragments("𠮷野の桜が咲いてる"));

    [Fact] public void CombiningMarksRemainPartOfWords()
        => Assert.Equal("तेरी कहानी", LyricsMatcher.Normalize("तेरी कहानी"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LyricPhraseHitsMustIdentifyOneRecording(bool ambiguous)
    {
        var identity = new LyricsIdentity(1745121285, "Даже моя бейби не знает", "Poshlaya Molly", 208.065);
        var calls = new List<string>();
        using var http = new HttpClient(new Handler(request =>
        {
            var uri = request.RequestUri!;
            calls.Add(uri.PathAndQuery);
            if (uri.AbsolutePath == "/search.json")
            {
                var hits = new List<LrcRedHit>();
                if (uri.Query.StartsWith("?in=lyrics"))
                {
                    hits.Add(new("Другая песня", "Пошлая Молли", "RUZZZ2600001", 208));
                    hits.Add(new("Даже моя бэйби не знает", "Другой артист", "RUZZZ2600002", 208));
                    hits.Add(new("Даже моя бэйби не знает", "Пошлая Молли", "RUZZZ2600003", 220));
                    hits.Add(new("Даже моя бэйби не знает", "Пошлая Молли", "FR59R2697892", 208));
                    if (ambiguous) hits.Add(new("Даже моя бейба не знает", "Пошлая Молли", "RUZZZ2600004", 207));
                }
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new LrcRedResults([.. hits]), LrcRedJson.Default.LrcRedResults)) };
            }
            Assert.Equal("/s/FR59R2697892.lrc", uri.AbsolutePath);
            return new(HttpStatusCode.OK) { Content = new StringContent("[00:02]Test") };
        }));
        var result = await new LrcRedSearch(http).FindLyricsAsync(identity, "Existing text", default);
        if (ambiguous) Assert.Null(result); else Assert.Equal(LyricsStatus.Synced, result?.Status);
        Assert.Single(calls, path => path.StartsWith("/search.json?in=lyrics"));
        Assert.Equal(ambiguous ? 3 : 4, calls.Count);
    }

    [Theory]
    [InlineData("love on the internet world", true)]
    [InlineData("love in the internet world", false)]
    public async Task VerifiedLyricCompetesWithExactTitleByPopularity(string query, bool exact)
    {
        var song = new SoundCloudTrack { Id = 1, Title = "INTERNET LOVE", Duration = 132900,
            User = new() { Username = "IVOXYGEN" }, PlaybackCount = 9200000 };
        var clip = song with { Id = 2, Title = query, Duration = 19000, PlaybackCount = 1600 };
        var unrelated = song with { Id = 3, Title = "Drop Dead", Duration = 225000, PlaybackCount = 15000000,
            User = new() { Username = "Olivia Rodrigo" } };
        var hit = new LrcRedHit("Internet Love", "IVOXYGEN", "QZNMY2341882", 132.923, "A truncated preview…");
        var weak = new LrcRedHit("Drop Dead", "Olivia Rodrigo", null, 225, "Unrelated lyrics");
        var queries = new List<string>();
        using var http = new HttpClient(new Handler(request =>
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/s/QZNMY2341882.lrc")
                return new(HttpStatusCode.OK) { Content = new StringContent("[00:46.00]<00:46.00>Love on the internet world") };
            Assert.Equal("/search.json", uri.AbsolutePath);
            var term = Uri.UnescapeDataString(uri.Query.Split("&q=")[1]);
            queries.Add(term);
            var hits = new LrcRedResults([term == "love in the internet world" ? weak : hit]);
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(hits, LrcRedJson.Default.LrcRedResults)) };
        }));
        var matches = await new LrcRedSearch(http).FindAsync(query, (metadata, _) =>
        {
            var track = metadata == "IVOXYGEN Internet Love" ? song : unrelated;
            return Task.FromResult(new LibraryPage([LibraryItem.FromTrack(track)], null));
        }, default);
        Assert.Equal(exact ? LyricPhraseMatch.Exact : LyricPhraseMatch.Near, matches[0].Phrase);
        Assert.Equal(exact ? new[] { query } : [query, "the internet world"], queries);
        var regular = new LibraryPage([LibraryItem.FromTrack(clip), LibraryItem.FromTrack(unrelated), LibraryItem.FromTrack(song)], "cursor");
        var merged = SearchPresentation.MergeSearchResults(regular, matches, query);
        Assert.Equal(new long[] { 1, 2, 3 }, merged.Items.Select(item => item.Track!.Id));
        Assert.True(merged.Items[0].MatchedByLyrics);
        Assert.Equal("cursor", merged.NextHref);
        var popularTitle = LibraryItem.FromTrack(clip with { PlaybackCount = 12000000 });
        Assert.Equal(popularTitle, SearchPresentation.MergeSearchResults(new([popularTitle], null), matches, query).Items[0]);
        Assert.Equal(clip.Id, SearchPresentation.MergeSearchResults(regular, [new(matches[0].Item, LyricPhraseMatch.Unverified)], query).Items[0].Track!.Id);
    }

    [Fact] public void BrokenSyncedDataDoesNotOutrankValidTimestamps()
    {
        Assert.Equal(2, LyricsMatcher.Choose(track, [Candidate() with { SyncedLyrics = "Без меток" }, Candidate(2) with { Duration = 181 }])!.Id);
    }

    [Fact] public async Task ExactSyncedMatchIsCachedAndDuplicatesMakeNoNewRequest()
    {
        var provider = new Provider { Exact = Candidate() }; using var service = Service(provider);
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default)).Status);
        await service.ResolveAsync(track, default); Assert.Equal(1, provider.Calls);
    }

    [Fact] public async Task CompareNearDirectHitWithCloserSyncedReleasesBeforeUsingAlbumAsTieBreaker()
    {
        var direct = Candidate() with { Duration = 181, AlbumName = "Album" };
        var provider = new Provider { Exact = direct, Search = [direct, Candidate(2), Candidate(3) with { Duration = 179 }] };
        using var service = Service(provider);
        var result = await service.ResolveAsync(track with { Duration = 180.25, Album = "Album" }, default);
        Assert.Equal(2, result.Document!.ProviderId);
        Assert.Equal(2, provider.Calls);
    }

    [Fact] public async Task ExactDurationWithLateVocalsStillSearchesForAUsableTimeline()
    {
        var direct = Candidate() with { SyncedLyrics = "[00:01]First\n[03:12]Last" };
        var usable = Candidate(2) with { Duration = 181, SyncedLyrics = "[00:01]First\n[02:52]Last\n[03:12]" };
        var provider = new Provider { Exact = direct, Search = [direct, usable, Candidate(3) with { Duration = 179.5, SyncedLyrics = null }] };
        using var service = Service(provider);
        var result = await service.ResolveAsync(track, default);
        Assert.Equal(usable.Id, result.Document!.ProviderId);
        Assert.Equal(LyricsStatus.Synced, result.Status);
    }

    [Fact] public async Task PlainExactLookupStillSearchesForTimedLyrics()
    {
        var provider = new Provider { Exact = Candidate() with { SyncedLyrics = null }, Search = [Candidate(2) with { Duration = 181 }] };
        using var service = Service(provider);
        var result = await service.ResolveAsync(track, default);
        Assert.Equal(LyricsStatus.Synced, result.Status); Assert.Equal(2, result.Document!.ProviderId); Assert.Equal(2, provider.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TimedFallbackUpgradesOlderMissingOrPlainCacheAndKeepsItsSource(bool plain)
    {
        var identity = track with { Isrc = "USAAA2600001" };
        var primary = new Provider { Exact = plain ? Candidate() with { SyncedLyrics = null } : null };
        var requests = 0;
        using var http = new HttpClient(new Handler(request =>
        {
            requests++;
            Assert.Equal("https://lrc.red/s/USAAA2600001.lrc", request.RequestUri!.AbsoluteUri);
            Assert.StartsWith("Pookie/", request.Headers.UserAgent.ToString());
            return new(HttpStatusCode.OK) { Content = new StringContent("[00:02.50]Строка\n[00:07.00]Вторая") };
        }));
        var clock = new Clock();
        var cache = Path.Combine(root, "Cache");
        using var service = new LyricsService(primary, cache, new LrcRedSearch(http).FindLyricsAsync, clock);
        var older = new LyricsCacheRecord(identity.Fingerprint, clock.GetUtcNow(),
            plain ? new(LyricsStatus.Plain, primary.Exact!.ToDocument()) : new(LyricsStatus.NotFound), SelectionVersion: 1);
        await File.WriteAllTextAsync(Path.Combine(cache, $"{identity.TrackId}-{identity.Fingerprint}.json"),
            JsonSerializer.Serialize(older, LyricsJson.Default.LyricsCacheRecord));

        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(LyricsStatus.Synced, result.Status);
        Assert.Equal(LrcRedSearch.Name, result.Document!.Source);
        Assert.Equal(2.5, result.Document.Lines[0].Start);
        Assert.Equal(LrcRedSearch.Name, (await service.ResolveAsync(identity, default)).Document!.Source);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task TimedFallbackChecksVersionArtistAndDurationAfterIsrcMiss()
    {
        var identity = new LyricsIdentity(18, "Пачка сигарет", "Кино", 266) { Isrc = "ru-zzz-26-00001" };
        var requests = new List<string>();
        using var http = new HttpClient(new Handler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            requests.Add(path);
            return path switch
            {
                "/s/RUZZZ2600001.lrc" => new(HttpStatusCode.NotFound),
                "/search.json" => new(HttpStatusCode.OK) { Content = new StringContent("""
                    {"hits":[
                        {"title":"Пачка сигарет (Live)","artist":"Kino","isrc":"RUZZZ2600002","duration":266},
                        {"title":"Пачка сигарет","artist":"Другой артист","isrc":"RUZZZ2600003","duration":266},
                        {"title":"Пачка сигарет","artist":"Kino","isrc":"RUZZZ2600004","duration":200},
                        {"title":"Пачка сигарет","artist":"Kino","isrc":"RUB421401328","duration":266.018}
                    ]}
                    """) },
                "/s/RUB421401328.lrc" => new(HttpStatusCode.OK) { Content = new StringContent("[00:10.00]Тест") },
                _ => throw new InvalidOperationException(path)
            };
        }));
        var result = await new LrcRedSearch(http).FindLyricsAsync(identity, "Existing text", default);
        Assert.Equal(LrcRedSearch.Name, result!.Source);
        Assert.Equal(new[] { "/s/RUZZZ2600001.lrc", "/search.json", "/s/RUB421401328.lrc" }, requests);
    }

    [Theory]
    [InlineData("обязательно", 163.52, false, true, 1, LyricsStatus.Synced)]
    [InlineData("обязательно", 163.52, false, false, 1, LyricsStatus.Plain)]
    [InlineData("обязательно", 163.52, true, true, 0, LyricsStatus.Plain)]
    [InlineData("обязательно", 164.579, false, true, 0, LyricsStatus.Plain)]
    [InlineData("обязательно (Live)", 163.52, false, true, 0, LyricsStatus.Plain)]
    public async Task ArtistAliasNeedsUniqueRecordingAndMatchingPlainLyrics(string title, double duration,
        bool ambiguous, bool sameText, int expectedDownloads, LyricsStatus expected)
    {
        var identity = new LyricsIdentity(1638724344, "обязательно", "ПОЛМАТЕРИ", 163.579, "Music Virus Bot");
        const string plain = "За окном уже светло, на столе остывает чай.\nМы идём по тихой улице и видим первый снег.";
        var primary = new Provider { Exact = new LyricsCandidate
        {
            Id = 9975747, TrackName = identity.Title, ArtistName = identity.Artist, Duration = 164, PlainLyrics = plain
        } };
        var downloads = 0;
        using var http = new HttpClient(new Handler(request =>
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/search.json")
            {
                var hits = new List<LrcRedHit>();
                if (!uri.Query.StartsWith("?in=lyrics"))
                {
                    hits.Add(new(title, "плм", "DGA0M2329208", duration));
                    if (ambiguous && uri.Query.Contains("%20")) hits.Add(new(title, "Другой", "RUZZZ2600002", duration));
                }
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
                    new LrcRedResults([.. hits]), LrcRedJson.Default.LrcRedResults)) };
            }
            Assert.Equal("/s/DGA0M2329208.lrc", uri.AbsolutePath);
            downloads++;
            return new(HttpStatusCode.OK) { Content = new StringContent(sameText
                ? "[00:02]за окном уже светло\n[00:06]на столе остывает чай мы идем по тихой улице и видим белый снег"
                : "[00:02]За окном уже светло\n[00:06]Город просыпается под шум дождя") };
        }));
        var clock = new Clock();
        var cache = Path.Combine(root, "Cache");
        using var service = new LyricsService(primary, cache, new LrcRedSearch(http).FindLyricsAsync, clock);
        var old = new LyricsCacheRecord(identity.Fingerprint, clock.GetUtcNow(),
            new(LyricsStatus.Plain, primary.Exact.ToDocument()), SelectionVersion: 4);
        await File.WriteAllTextAsync(Path.Combine(cache, $"{identity.TrackId}-{identity.Fingerprint}.json"),
            JsonSerializer.Serialize(old, LyricsJson.Default.LyricsCacheRecord));

        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(expected, result.Status);
        Assert.Equal(expected == LyricsStatus.Synced ? LrcRedSearch.Name : LrclibClient.Name, result.Document!.Source);
        if (expected == LyricsStatus.Plain) Assert.Equal(plain, result.Document.PlainText);
        else Assert.Equal(2, result.Document.Lines[0].Start);
        Assert.Equal(expected, (await service.ResolveAsync(identity, default)).Status);
        Assert.Equal(expectedDownloads, downloads);
    }

    [Fact]
    public void RepeatedShortPhraseDoesNotConfirmAnArtistAlias()
    {
        var chorus = string.Join(' ', Enumerable.Repeat("один и тот же припев", 10));
        Assert.False(LyricsMatcher.SameLyrics(chorus, chorus));
    }

    [Fact]
    public async Task TimedFallbackFailureKeepsPlainLrclibAndLeavesTheLookupRetryable()
    {
        var primary = new Provider { Exact = Candidate() with { SyncedLyrics = null } };
        var calls = 0;
        using var service = new LyricsService(primary, Path.Combine(root, "Cache"), (_, primaryText, _) =>
        {
            Assert.Equal(primary.Exact.PlainLyrics, primaryText);
            if (++calls == 1) throw new HttpRequestException("offline");
            return Task.FromResult<LyricsDocument?>(LrcParser.Parse("[00:02.00]Тест", null, LrcRedSearch.Name, null, track.Title, track.Artist));
        });
        var plain = await service.ResolveAsync(track, default);
        Assert.Equal(LyricsStatus.Plain, plain.Status);
        Assert.Equal(LrclibClient.Name, plain.Document!.Source);
        var synced = await service.ResolveAsync(track, default);
        Assert.Equal(LyricsStatus.Synced, synced.Status);
        Assert.Equal(LrcRedSearch.Name, synced.Document!.Source);
    }

    [Fact]
    public async Task SyncedLrclibAndPreviewsSkipTheTimedFallback()
    {
        var primary = new Provider { Exact = Candidate() };
        using var service = new LyricsService(primary, Path.Combine(root, "Cache"),
            (_, _, _) => throw new InvalidOperationException("Unexpected timed fallback."));
        Assert.Equal(LrclibClient.Name, (await service.ResolveAsync(track, default)).Document!.Source);
        primary.Exact = Candidate() with { SyncedLyrics = null };
        var preview = await service.ResolveAsync(track with { TimingAvailable = false }, default);
        Assert.Equal(LyricsStatus.Plain, preview.Status);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task UntimedLrcRedTextFillsMissingLyricsWithoutReplacingPlainLrclib(bool primaryHasText, bool timingAvailable)
    {
        // This SoundCloud upload has no published ISRC and is about three seconds shorter.
        var identity = new LyricsIdentity(18, "Але? Ало!", "BUSHIDO ZHO", 158.054, TimingAvailable: timingAvailable);
        var primary = new Provider
        {
            Exact = primaryHasText ? new LyricsCandidate
            {
                TrackName = identity.Title, ArtistName = identity.Artist, Duration = 158, PlainLyrics = "Текст LRCLIB"
            } : null
        };
        var clock = new Clock();
        var cache = Path.Combine(root, "Cache");
        var downloads = 0;
        using var http = new HttpClient(new Handler(request =>
        {
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/search.json":
                    return new(HttpStatusCode.OK) { Content = new StringContent("""
                        {"hits":[{"title":"Але? Ало!","artist":"BUSHIDO ZHO","isrc":"RUAGW2623506","duration":161.184}]}
                        """) };
                case "/s/RUAGW2623506.lrc":
                    downloads++;
                    return new(HttpStatusCode.OK) { Content = new StringContent("[ti:Але? Ало!]\n[ar:BUSHIDO ZHO]\n\nПервая строка\nВторая строка") };
                default:
                    throw new InvalidOperationException(request.RequestUri.AbsolutePath);
            }
        }));
        using var service = new LyricsService(primary, cache, new LrcRedSearch(http).FindLyricsAsync, clock);
        var old = new LyricsCacheRecord(identity.Fingerprint, clock.GetUtcNow(), new(LyricsStatus.NotFound), SelectionVersion: 2);
        await File.WriteAllTextAsync(Path.Combine(cache, $"{identity.TrackId}-{identity.Fingerprint}.json"),
            JsonSerializer.Serialize(old, LyricsJson.Default.LyricsCacheRecord));

        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(LyricsStatus.Plain, result.Status);
        Assert.Empty(result.Document!.Lines);
        Assert.Equal(primaryHasText ? LrclibClient.Name : LrcRedSearch.Name, result.Document.Source);
        Assert.Equal(primaryHasText ? "Текст LRCLIB" : "Первая строка\nВторая строка", result.Document.PlainText);
        var cached = await service.ResolveAsync(identity, default);
        Assert.Equal(result.Status, cached.Status);
        Assert.Equal(result.Document.Source, cached.Document!.Source);
        Assert.Equal(result.Document.PlainText, cached.Document.PlainText);
        Assert.Equal(1, downloads);
    }

    [Fact] public void SwappedProviderMetadataCanWinOnlyWhenBothFieldsAndDurationMatch()
    {
        var identity = new LyricsIdentity(1041847174, "Не помню", "T-Fest", 260.415, "Не помню");
        var plain = Candidate(6559965) with { TrackName = identity.Title, ArtistName = identity.Artist, Duration = 260, SyncedLyrics = null };
        var swapped = plain with { Id = 14129935, TrackName = identity.Artist, ArtistName = identity.Title, SyncedLyrics = "[00:20.34]Тестовая строка" };
        var selected = LyricsMatcher.Choose(identity, [plain, swapped])!;
        Assert.Equal(swapped.Id, selected.Id); Assert.True(LyricsMatcher.IsExact(identity, swapped));
        Assert.Equal(identity.Title, selected.ToDocument().Title); Assert.Equal(identity.Artist, selected.ToDocument().Artist);
        Assert.False(LyricsMatcher.Matches(identity, swapped with { Duration = 283 }));
        Assert.False(LyricsMatcher.Matches(identity, swapped with { TrackName = "Другой исполнитель" }));
        Assert.False(LyricsMatcher.Matches(identity, swapped with { ArtistName = "Другая песня" }));
        Assert.False(LyricsMatcher.Matches(identity, swapped with { ArtistName = "Не помню (remix)" }));
    }

    [Theory]
    [InlineData(LyricsStatus.Plain)]
    [InlineData(LyricsStatus.NotFound)]
    public async Task SwappedSearchUpgradesOlderFallbackCacheAndThenKeepsTheSyncedResult(LyricsStatus status)
    {
        var identity = new LyricsIdentity(1041847174, "Не помню", "T-Fest", 260.415, "Не помню");
        var plain = Candidate(6559965) with { TrackName = identity.Title, ArtistName = identity.Artist, Duration = 260, SyncedLyrics = null };
        var swapped = plain with { Id = 14129935, TrackName = identity.Artist, ArtistName = identity.Title, SyncedLyrics = "[00:20.34]Тестовая строка" };
        var provider = new Provider { Exact = plain, SearchResult = (title, artist) =>
            title == identity.Artist && artist == identity.Title ? [swapped] : [plain] };
        using var service = Service(provider);
        var old = System.Text.Json.JsonSerializer.Serialize(new { fingerprint = identity.Fingerprint, at = DateTimeOffset.UtcNow,
            result = new LyricsResult(status, status == LyricsStatus.Plain ? plain.ToDocument() : null), complete = true },
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        await File.WriteAllTextAsync(Path.Combine(root, "Cache", $"{identity.TrackId}-{identity.Fingerprint}.json"), old);
        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(LyricsStatus.Synced, result.Status); Assert.Equal(swapped.Id, result.Document!.ProviderId);
        Assert.Equal(20.34, Assert.Single(result.Document.Lines).Start);
        Assert.Equal(new[] { (identity.Title, identity.Artist), (identity.Artist, identity.Title) }, provider.Searches);
        var calls = provider.Calls;
        Assert.Equal(result.Document.Lines, (await service.ResolveAsync(identity, default)).Document!.Lines);
        Assert.Equal(calls, provider.Calls);
    }

    [Fact] public async Task OlderSyncedCacheRemainsUsableWithoutAProviderRequest()
    {
        var provider = new Provider { Fail = true }; using var service = Service(provider);
        var old = System.Text.Json.JsonSerializer.Serialize(new { fingerprint = track.Fingerprint, at = DateTimeOffset.UtcNow,
            result = new LyricsResult(LyricsStatus.Synced, Candidate().ToDocument()), complete = true },
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        await File.WriteAllTextAsync(Path.Combine(root, "Cache", $"{track.TrackId}-{track.Fingerprint}.json"), old);
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default)).Status);
        Assert.Equal(0, provider.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CachedEnhancedLrcIsCleanedWithoutDownloadingAgain(bool timingAvailable)
    {
        var identity = track with { TimingAvailable = timingAvailable };
        const string marked = "<00:02.00>Старая <00:02.50>строка<00:03.00>";
        var document = new LyricsDocument(LrcRedSearch.Name, null, track.Title, track.Artist, marked, [new(2, marked)]);
        var clock = new Clock();
        var provider = new Provider { Fail = true };
        using var service = Service(provider, clock);
        var record = new LyricsCacheRecord(identity.Fingerprint, clock.GetUtcNow(), new(LyricsStatus.Synced, document), SelectionVersion: 3);
        await File.WriteAllTextAsync(Path.Combine(root, "Cache", $"{track.TrackId}-{identity.Fingerprint}.json"),
            JsonSerializer.Serialize(record, LyricsJson.Default.LyricsCacheRecord));

        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(timingAvailable ? LyricsStatus.Synced : LyricsStatus.Plain, result.Status);
        Assert.Equal(LrcRedSearch.Name, result.Document!.Source);
        Assert.Equal("Старая строка", result.Document.PlainText);
        if (timingAvailable) Assert.Equal(new LyricsLine(2, "Старая строка"), Assert.Single(result.Document.Lines));
        else Assert.Empty(result.Document.Lines);
        Assert.Equal(0, provider.Calls);
    }

    [Fact] public async Task OlderPlainCacheSurvivesAnOfflineRefreshAndCanBeUpgradedLater()
    {
        var plain = Candidate() with { SyncedLyrics = null };
        var provider = new Provider { Fail = true, Error = new HttpRequestException("offline", null, HttpStatusCode.Forbidden) };
        using var service = Service(provider);
        var path = Path.Combine(root, "Cache", $"{track.TrackId}-{track.Fingerprint}.json");
        var old = System.Text.Json.JsonSerializer.Serialize(new { fingerprint = track.Fingerprint, at = DateTimeOffset.UtcNow,
            result = new LyricsResult(LyricsStatus.Plain, plain.ToDocument()), complete = true },
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        await File.WriteAllTextAsync(path, old);
        Assert.Equal(LyricsStatus.Plain, (await service.ResolveAsync(track, default)).Status);
        Assert.Equal(old, await File.ReadAllTextAsync(path));
        provider.Fail = false; provider.Exact = Candidate(2);
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default)).Status);
    }

    [Fact] public async Task PlainOnlyRecordIsDisplayedWhenTimedSearchFindsNothing()
    {
        using var service = Service(new Provider { Exact = Candidate() with { SyncedLyrics = null } });
        var result = await service.ResolveAsync(track, default);
        Assert.Equal(LyricsStatus.Plain, result.Status); Assert.NotNull(result.Document);
        Assert.Equal("Первая\nВторая", result.Document.PlainText); Assert.Empty(result.Document.Lines);
    }

    [Fact] public async Task ParenthesizedUploaderSuffixRetriesCleanTitleAndReturnsPlainLyrics()
    {
        var identity = new LyricsIdentity(18, "whitek3d — White Buttowski (tg: whitek3d)", "whitek3d", 85);
        var record = new LyricsCandidate { Id = 23269745, TrackName = "White Buttowski", ArtistName = "whitek3d",
            AlbumName = "WHITEK3D FIRST FAME", Duration = 85, PlainLyrics = "Первая строка\nВторая строка" };
        var provider = new Provider { SearchResult = (title, _) => title == "White Buttowski" ? [record] : [] };
        using var service = Service(provider);
        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(LyricsStatus.Plain, result.Status); Assert.Equal(record.Id, result.Document!.ProviderId);
        Assert.Empty(result.Document.Lines); Assert.Equal(record.PlainLyrics, result.Document.PlainText);
        Assert.Equal("White Buttowski (tg: whitek3d)", Assert.Single(provider.Gets).Title);
        var normal = new[] { ("White Buttowski (tg: whitek3d)", "whitek3d"), (identity.Title, "whitek3d"),
            ("White Buttowski", "whitek3d"), ("whitek3d — White Buttowski", "whitek3d") };
        Assert.Equal(normal.Concat(normal.Select(query => (query.Item2, query.Item1))), provider.Searches);
        Assert.Equal(9, provider.Calls);
        await service.ResolveAsync(identity, default); Assert.Equal(9, provider.Calls);
    }

    [Fact] public async Task CleanTitleCanUpgradePlainResultToSyncedWithoutDiscardingPlainFallback()
    {
        var identity = track with { Title = "Песня (ссылка на канал)" };
        var provider = new Provider { Exact = Candidate() with { SyncedLyrics = null },
            SearchResult = (title, _) => title == "Песня" ? [Candidate(2)] : [] };
        using var service = Service(provider);
        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(LyricsStatus.Synced, result.Status); Assert.Equal(2, result.Document!.ProviderId);
        Assert.Equal(new[] { identity.Title, "Песня" }, provider.Searches.Select(query => query.Title));
    }

    [Fact] public async Task ExactOriginalSyncedRecordDoesNotTriggerCleanTitleSearch()
    {
        var identity = track with { Title = "Песня (название главы)" };
        var provider = new Provider { Exact = Candidate() with { TrackName = identity.Title } };
        using var service = Service(provider);
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(identity, default)).Status);
        Assert.Equal(1, provider.Calls); Assert.Empty(provider.Searches);
    }

    [Fact] public void ParenthesisFallbackHandlesMultipleNestedGroupsWithoutAcceptingWrongVersionOrDuration()
    {
        Assert.Equal("Артист — Песня", LyricsMatcher.WithoutParentheses("Артист — (канал (ссылка)) Песня (tg: artist)"));
        var identity = track with { Title = "Артист — Песня (ссылка на канал)" };
        Assert.True(LyricsMatcher.Matches(identity, Candidate() with { SyncedLyrics = null }));
        Assert.False(LyricsMatcher.Matches(identity, Candidate() with { Duration = 240 }));
        Assert.False(LyricsMatcher.Matches(identity, Candidate() with { ArtistName = "Другой артист" }));
        Assert.False(LyricsMatcher.Matches(track with { Title = "Песня (Sped Up) (tg: artist)" }, Candidate()));
    }

    [Fact] public async Task OlderNegativeCacheCannotSuppressNewTitleFallback()
    {
        var identity = track with { Title = "Песня (tg: artist)" };
        var provider = new Provider { SearchResult = (title, _) => title == "Песня" ? [Candidate() with { SyncedLyrics = null }] : [] };
        using var service = Service(provider);
        var oldFingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"v3-title-fallback\n{identity.Title}\n{identity.Artist}\n{identity.Duration:R}\n{identity.Album}\n{identity.TimingAvailable}"))));
        var payload = System.Text.Json.JsonSerializer.Serialize(new { fingerprint = oldFingerprint, at = DateTimeOffset.UtcNow,
            result = new LyricsResult(LyricsStatus.NotFound), complete = true }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        await File.WriteAllTextAsync(Path.Combine(root, "Cache", $"{identity.TrackId}-{oldFingerprint}.json"), payload);
        Assert.NotEqual(oldFingerprint, identity.Fingerprint);
        Assert.Equal(LyricsStatus.Plain, (await service.ResolveAsync(identity, default)).Status);
        Assert.Equal(5, provider.Calls);
    }

    [Fact] public async Task PartialPlainResultDoesNotCacheAwayAFailedTimedLookup()
    {
        var provider = new Provider { Exact = Candidate() with { SyncedLyrics = null }, SearchError = new HttpRequestException("no", null, HttpStatusCode.Forbidden) };
        using var service = Service(provider);
        Assert.Equal(LyricsStatus.Plain, (await service.ResolveAsync(track, default)).Status);
        provider.SearchError = null; provider.Search = [Candidate(2)];
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default)).Status);
        Assert.Equal(5, provider.Calls);
    }

    [Theory]
    [InlineData("spedup")]
    [InlineData("sped up")]
    [InlineData("speed up")]
    [InlineData("speedup")]
    [InlineData("𝙨𝙥𝙚𝙚𝙙 𝙪𝙥")]
    [InlineData("𝙨𝙥𝙚𝙙𝙪𝙥")]
    [InlineData("𝘴𝘱𝘦𝘥 𝘶𝘱")]
    [InlineData("ＳＰＥＥＤＵＰ")]
    [InlineData("𝓼𝓹𝓮𝓮𝓭 𝓾𝓹")]
    [InlineData("𝚜𝚙𝚎𝚎𝚍 𝚞𝚙")]
    [InlineData("ⓢⓟⓔⓔⓓ ⓤⓟ")]
    [InlineData("ˢᵖᵉᵉᵈ ᵘᵖ")]
    [InlineData("ꜱᴘᴇᴇᴅ ᴜᴘ")]
    [InlineData("s̲p̲e̲e̲d̲ u̲p̲")]
    [InlineData("śpêéd úp")]
    [InlineData("s\u200Bpe\u2060ed\u200Dup")]
    [InlineData("speed \u200B up")]
    [InlineData("ѕрееԁ υр")]
    [InlineData("ꜱᴘᴇᴇᴅ ♡")]
    [InlineData("speed♡")]
    [InlineData("speed ♥️")]
    [InlineData("speed 💕")]
    [InlineData("speed")]
    [InlineData("speed up + reverb")]
    [InlineData("spedup+reverb")]
    [InlineData("nightcore")]
    [InlineData("speed up⧸nightcore")]
    [InlineData("speed up / nightcore")]
    [InlineData("speed up nightcore")]
    [InlineData("nightcore + sped up")]
    [InlineData("nightcore version")]
    [InlineData("nightcore / speed")]
    [InlineData("speed up + nightcore edit")]
    [InlineData("nightcore∕speedup + reverb")]
    [InlineData("bass boosted ⁄ nightcore & echo by Editor")]
    [InlineData("speedup & reverb")]
    [InlineData("sped up and reverb")]
    [InlineData("speedup/reverb")]
    [InlineData("speed up x reverb")]
    [InlineData("speed up with reverb")]
    [InlineData("speed up reverb")]
    [InlineData("speed up + reverbed version")]
    [InlineData("speedup + echo")]
    [InlineData("speedup + bass boosted + reverb")]
    [InlineData("speedup + 8d audio")]
    [InlineData("reverb + speed up")]
    [InlineData("echo & reverb + spedup")]
    [InlineData("bass boosted + reverb + speedup")]
    [InlineData("speed up by Kannekii")]
    [InlineData("spedup - by @Kannekii")]
    [InlineData("speed up + reverb by Live Remix")]
    [InlineData("speed up by DJ Speed")]
    [InlineData("speed up by DJ - Speed")]
    [InlineData("reverb + speed up by DJ Speedup")]
    [InlineData("𝙨𝙥𝙚𝙚𝙙 𝙪𝙥 + reverb by Kannekii")]
    public void SpedUpAliasesDetectTrailingVersionAndMatchNativeLyrics(string tag)
    {
        var identity = track with { Title = $"Артист — Песня ({tag.ToUpperInvariant()}) (tg: artist)", Duration = 150 };
        Assert.Equal("Артист — Песня (tg: artist)", LyricsMatcher.SpedUpOriginal(identity)!.Title);
        Assert.True(LyricsMatcher.Matches(track with { Title = $"Песня ({tag})", Duration = 150 },
            Candidate() with { TrackName = "Песня (Sped Up)", Duration = 150 }));
        Assert.True(LyricsMatcher.IsExact(track with { Title = "Песня (Sped Up)", Duration = 150 },
            Candidate() with { TrackName = $"Песня ({tag})", Duration = 150 }));
        Assert.False(LyricsMatcher.Matches(track with { Title = $"Песня ({tag})" }, Candidate()));
        Assert.Null(LyricsMatcher.SpedUpOriginal(track with { Title = "Speed Up My Heart" }));
        Assert.Null(LyricsMatcher.SpedUpOriginal(track with { Title = "𝙨𝙥𝙚𝙚𝙙 𝙪𝙥 My Heart" }));
        Assert.Null(LyricsMatcher.SpedUpOriginal(track with { Title = "speedup" }));
        Assert.Null(LyricsMatcher.SpedUpOriginal(track with { Title = "Песня" }));
    }

    [Theory]
    [InlineData("Speed")]
    [InlineData("spedup")]
    [InlineData("Артист - Speed")]
    [InlineData("Артист - Nightcore")]
    [InlineData("Nightcore")]
    [InlineData("Nightcore Dreams")]
    [InlineData("Nightcore - Песня")]
    [InlineData("Песня (speed up⧸nightcore remix)")]
    [InlineData("Песня (tg: nightcore)")]
    [InlineData("Артист - speedup")]
    [InlineData("Speed Up My Heart")]
    [InlineData("The Speed of Sound")]
    [InlineData("Песня Speed Racer")]
    [InlineData("Песня superspeed")]
    [InlineData("Песня speed2")]
    [InlineData("Песня speed_up")]
    [InlineData("Песня (tg: speed)")]
    [InlineData("Песня (I love speed up)")]
    [InlineData("Песня (prod: speed)")]
    [InlineData("Песня ꜱᴘᴇᴇᴅ Racer")]
    [InlineData("Песня speed up + unknown effect")]
    [InlineData("Песня speed up + reverbish")]
    [InlineData("Песня speed up by")]
    [InlineData("Песня speed up by ♡")]
    [InlineData("Песня (tg: speed up by User)")]
    [InlineData("Speed Up by the River")]
    [InlineData("Песня reverb")]
    public void SpeedWordsInSongNamesAndMetadataDoNotStartAdaptation(string title)
    {
        var identity = track with { Title = title };
        Assert.Null(LyricsMatcher.SpedUpOriginal(identity));
        var query = identity.Queries()[0];
        var candidate = Candidate() with { TrackName = query.Title, ArtistName = query.Artist };
        Assert.True(LyricsMatcher.IsExact(identity, candidate));
    }

    [Theory]
    [InlineData("ЗНАК - Toxi$,Дора speed up + reverb", "ЗНАК - Toxi$,Дора")]
    [InlineData("дети немой страны (speed up by Kannekii)", "дети немой страны")]
    [InlineData("Песня speedup & reverb by Someone (tg: channel)", "Песня (tg: channel)")]
    [InlineData("Песня [reverb + speedup by DJ Speed]", "Песня")]
    [InlineData("Песня speed up + reverb (Live)", "Песня (Live)")]
    [InlineData("Песня - speed up / nightcore", "Песня")]
    [InlineData("Песня (Remix) (nightcore)", "Песня (Remix)")]
    [InlineData("Артист — Песня (speed up⧸nightcore)", "Артист — Песня")]
    public void CompoundSpeedEditsRemoveOnlyEffectsAndEditorCredits(string title, string expected)
    {
        Assert.Equal(expected, LyricsMatcher.SpedUpOriginal(track with { Title = title })!.Title);
    }

    [Theory]
    [InlineData("Песня (speedup - by @Kannekii)")]
    [InlineData("Песня speedup by DJ - Speed")]
    [InlineData("Песня (tg: editor - nickname)")]
    public void EditorAndMetadataSeparatorsDoNotReplaceTheArtist(string title)
    {
        var identity = track with { Title = title };
        Assert.Equal("Артист", identity.Queries()[0].Artist);
        Assert.Equal(LyricsMatcher.SearchTitle(title), identity.Queries()[0].Title);
        var embedded = identity with { Title = "Настоящий артист — " + title };
        Assert.Equal("Настоящий артист", embedded.Queries()[0].Artist);
        Assert.Equal(LyricsMatcher.SearchTitle(title), embedded.Queries()[0].Title);
    }

    [Fact]
    public async Task NightcoreRechecksCachedMissAndScalesOriginalOnce()
    {
        var identity = new LyricsIdentity(2055192708, "greyrock, tewiq, madk1d - распять (speed up⧸nightcore)", "madk1d", 100.859);
        var original = Candidate(41093254) with { TrackName = "распять", ArtistName = "greyrock, tewiq, madk1d", Duration = 119 };
        var provider = new Provider { SearchResult = (title, artist) =>
            title == original.TrackName && artist == original.ArtistName ? [original] : [] };
        using var service = Service(provider);
        var miss = new LyricsCacheRecord(identity.Fingerprint, DateTimeOffset.UtcNow, new(LyricsStatus.NotFound), SelectionVersion: 5);
        await File.WriteAllTextAsync(Path.Combine(root, "Cache", $"{identity.TrackId}-{identity.Fingerprint}.json"),
            JsonSerializer.Serialize(miss, LyricsJson.Default.LyricsCacheRecord));

        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(LyricsStatus.Synced, result.Status);
        Assert.Equal(original.Id, result.Document!.ProviderId);
        Assert.Equal(identity.Duration / original.Duration, result.Document.Lines[0].Start, 6);
        var calls = provider.Calls;
        var cached = await service.ResolveAsync(identity, default);
        Assert.Equal(result.Document.Lines, cached.Document!.Lines);
        Assert.Equal(calls, provider.Calls);
    }

    [Theory]
    [InlineData("speed up⧸nightcore", true)]
    [InlineData("nightcore", false)]
    [InlineData("speed up + reverb by Kannekii", true)]
    [InlineData("reverb + speed up by Kannekii", true)]
    [InlineData("speed up + reverb", false)]
    [InlineData("speed up by DJ Speed", false)]
    public async Task CompoundEditsResolveOriginalScaleOrKeepPlainAndRefreshPreviousCache(string tag, bool synced)
    {
        var identity = track with { Title = $"Артист — Песня ({tag})", Duration = 150 };
        var original = Candidate() with { SyncedLyrics = synced ? "[01:00]Первая\n[01:30]Вторая" : null };
        var provider = new Provider { SearchResult = (title, artist) => title == "Песня" && artist == "Артист" ? [original] : [] };
        using var service = Service(provider);
        var oldFingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"v6-speed-tags\n{identity.Title}\n{identity.Artist}\n{identity.Duration:R}\n{identity.Album}\n{identity.TimingAvailable}"))));
        var payload = System.Text.Json.JsonSerializer.Serialize(new { fingerprint = oldFingerprint, at = DateTimeOffset.UtcNow,
            result = new LyricsResult(LyricsStatus.NotFound), complete = true }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        await File.WriteAllTextAsync(Path.Combine(root, "Cache", $"{identity.TrackId}-{oldFingerprint}.json"), payload);

        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(synced ? LyricsStatus.Synced : LyricsStatus.Plain, result.Status);
        Assert.Equal(synced ? new[] { 50d, 75d } : [], result.Document!.Lines.Select(line => line.Start));
        Assert.Contains(("Песня", "Артист"), provider.Searches);
        Assert.DoesNotContain(provider.Searches, query => query.Artist.Contains("Kannekii", StringComparison.Ordinal));
        var calls = provider.Calls;
        Assert.Equal(result.Document.Lines, (await service.ResolveAsync(identity, default)).Document!.Lines);
        Assert.Equal(calls, provider.Calls);
    }

    [Fact] public async Task CompoundNativeLyricsRemainUnscaledAndPreserveSeparateRecordingVersions()
    {
        var identity = track with { Title = "Песня (speed up + reverb by Live Remix)", Duration = 150 };
        var native = Candidate() with { TrackName = "Песня (spedup)", Duration = 150, SyncedLyrics = "[01:00]Первая" };
        using var service = Service(new Provider { Exact = native });
        Assert.Equal(60, Assert.Single((await service.ResolveAsync(identity, default)).Document!.Lines).Start);
        Assert.Null(LyricsMatcher.ChooseSpedUpOriginal(identity with { Title = "Песня (Live) speedup + reverb by Remix" }, [Candidate()]));
        Assert.Null(LyricsMatcher.ChooseSpedUpOriginal(identity with { Title = "Песня (Remix) speedup by Live" }, [Candidate()]));
    }

    [Fact] public void SpeedTagFoldingPreservesArtistAndSongLettersAndOtherVersionTags()
    {
        const string title = "ѕрееԁ — Café (ꜱᴘᴇᴇᴅ ᴜᴘ ♡) (tg: uploader)";
        Assert.Equal("ѕрееԁ — Café (speed up) (tg: uploader)", LyricsMatcher.SearchTitle(title));
        var identity = track with { Title = title, Duration = 150 };
        Assert.Equal("ѕрееԁ — Café (tg: uploader)", LyricsMatcher.SpedUpOriginal(identity)!.Title);
        Assert.Equal("ѕрееԁ", identity.Queries()[0].Artist);
        var remix = track with { Title = "Песня (Remix) speed ♡", Duration = 150 };
        Assert.Null(LyricsMatcher.ChooseSpedUpOriginal(remix, [Candidate()]));
        Assert.Equal(1, LyricsMatcher.ChooseSpedUpOriginal(remix, [Candidate() with { TrackName = "Песня (Remix)" }])!.Id);
        Assert.Equal("Песня", LyricsMatcher.SpedUpOriginal(track with { Title = "Песня (spedup) (speed up ♡)" })!.Title);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BareSpeedWithHeartFindsEmbeddedArtistOriginalAndRefreshesPreviousCache(bool synced)
    {
        var identity = new LyricsIdentity(19, "кис кис - мальчик speed ♡", "даша", 150);
        var original = Candidate() with { TrackName = "мальчик", ArtistName = "КИС-КИС",
            SyncedLyrics = synced ? "[01:00]Первая\n[01:30]Вторая" : null };
        var provider = new Provider { SearchResult = (title, artist) => title == "мальчик" && artist == "кис кис" ? [original] : [] };
        using var service = Service(provider);
        var oldFingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"v5-unicode\n{identity.Title}\n{identity.Artist}\n{identity.Duration:R}\n{identity.Album}\n{identity.TimingAvailable}"))));
        var payload = System.Text.Json.JsonSerializer.Serialize(new { fingerprint = oldFingerprint, at = DateTimeOffset.UtcNow,
            result = new LyricsResult(LyricsStatus.NotFound), complete = true }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        await File.WriteAllTextAsync(Path.Combine(root, "Cache", $"{identity.TrackId}-{oldFingerprint}.json"), payload);

        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(synced ? LyricsStatus.Synced : LyricsStatus.Plain, result.Status);
        Assert.Equal(synced ? new[] { 50d, 75d } : [], result.Document!.Lines.Select(line => line.Start));
        Assert.Contains(("мальчик", "кис кис"), provider.Searches);
        Assert.Contains(provider.Gets, query => query.Title == "мальчик speed" && query.Artist == "кис кис");
        var calls = provider.Calls;
        Assert.Equal(result.Status, (await service.ResolveAsync(identity, default)).Status);
        Assert.Equal(calls, provider.Calls);
    }

    [Fact] public async Task DecoratedNativeSpeedUpLyricsKeepTheirOwnTimestamps()
    {
        var identity = track with { Title = "Песня (ѕрееԁ υр ♡)", Duration = 150 };
        var provider = new Provider { Exact = Candidate() with { TrackName = "Песня (spedup)", Duration = 150,
            SyncedLyrics = "[01:00]Первая\n[01:30]Вторая" } };
        using var service = Service(provider);
        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(LyricsStatus.Synced, result.Status);
        Assert.Equal(new[] { 60d, 90d }, result.Document!.Lines.Select(line => line.Start));
        Assert.Empty(provider.Searches);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StyledSpeedUpSearchFindsOriginalAndIgnoresOlderNegativeCache(bool synced)
    {
        var identity = new LyricsIdentity(18, "Дипинс - Этажи (𝙨𝙥𝙚𝙚𝙙 𝙪𝙥)", "wqombo", 150);
        var original = Candidate() with { TrackName = "Этажи", ArtistName = "Дипинс",
            SyncedLyrics = synced ? "[01:00]Первая\n[01:30]Вторая" : null };
        var provider = new Provider { SearchResult = (title, artist) => title == "Этажи" && artist == "Дипинс" ? [original] : [] };
        using var service = Service(provider);
        var oldFingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"v4-spedup\n{identity.Title}\n{identity.Artist}\n{identity.Duration:R}\n{identity.Album}\n{identity.TimingAvailable}"))));
        var payload = System.Text.Json.JsonSerializer.Serialize(new { fingerprint = oldFingerprint, at = DateTimeOffset.UtcNow,
            result = new LyricsResult(LyricsStatus.NotFound), complete = true }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        await File.WriteAllTextAsync(Path.Combine(root, "Cache", $"{identity.TrackId}-{oldFingerprint}.json"), payload);

        Assert.Equal("Дипинс - Этажи", LyricsMatcher.SpedUpOriginal(identity)!.Title);
        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(synced ? LyricsStatus.Synced : LyricsStatus.Plain, result.Status);
        Assert.Equal(synced ? new[] { 50d, 75d } : [], result.Document!.Lines.Select(line => line.Start));
        Assert.Equal("Первая\nВторая", result.Document.PlainText);
        Assert.Contains(provider.Gets, query => query.Title == "Этажи (speed up)" && query.Artist == "Дипинс");
        Assert.DoesNotContain(provider.Searches, query => query.Title.Contains("𝙨", StringComparison.Ordinal));
        Assert.Contains(("Этажи", "Дипинс"), provider.Searches);
    }

    [Fact] public async Task SpedUpOriginalScalesAllGroupsAndIsNotScaledAgainFromCache()
    {
        var identity = track with { Title = "Песня (spedup)", Duration = 150 };
        var original = Candidate() with { SyncedLyrics = "[offset:+1000]\n[00:01]Начало\n[01:01]\n[02:01]Финал", PlainLyrics = null };
        var provider = new Provider { SearchResult = (title, _) => title == "Песня" ? [original] : [] };
        using var service = Service(provider);
        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(LyricsStatus.Synced, result.Status);
        Assert.Equal(new[] { 0d, 50d, 100d }, result.Document!.Lines.Select(line => line.Start));
        Assert.Equal("", result.Document.Lines[1].Text); Assert.Equal(1, result.Document.ActiveLine(50));
        var calls = provider.Calls;
        var cached = await service.ResolveAsync(identity, default);
        Assert.Equal(result.Document.Lines, cached.Document!.Lines); Assert.Equal(calls, provider.Calls);
        Assert.Equal(1, provider.Searches.Count(query => query.Title == "Песня"));
    }

    [Fact] public async Task SpedUpSearchWithoutBracketsFallsBackToOriginalPlainText()
    {
        var provider = new Provider { SearchResult = (title, _) => title == "Песня" ? [Candidate() with { SyncedLyrics = null }] : [] };
        using var service = Service(provider);
        var result = await service.ResolveAsync(track with { Title = "Песня #speedup", Duration = 150 }, default);
        Assert.Equal(LyricsStatus.Plain, result.Status); Assert.Empty(result.Document!.Lines);
        Assert.Equal("Первая\nВторая", result.Document.PlainText);
        Assert.Equal(new[] { ("Песня #speedup", "Артист"), ("Песня", "Артист"), ("Артист", "Песня #speedup") }, provider.Searches);
    }

    [Fact] public async Task NativeSpedUpTimestampsRemainUnscaledAndAvoidOriginalSearch()
    {
        var identity = track with { Title = "Песня (speedup)", Duration = 150 };
        var native = Candidate() with { TrackName = "Песня (sped up)", Duration = 150, SyncedLyrics = "[01:00]Строка" };
        var provider = new Provider { Exact = native };
        using var service = Service(provider);
        var result = await service.ResolveAsync(identity, default);
        Assert.Equal(LyricsStatus.Synced, result.Status); Assert.Equal(60, Assert.Single(result.Document!.Lines).Start);
        Assert.Equal(1, provider.Calls);
    }

    [Fact] public async Task AdaptedOriginalCanUpgradeNativePlainButCannotReplaceItWithAnotherPlain()
    {
        var identity = track with { Title = "Песня (sped up)", Duration = 150 };
        var native = Candidate(2) with { TrackName = identity.Title, Duration = 150, SyncedLyrics = null, PlainLyrics = "Текст ускоренной версии" };
        var provider = new Provider { Exact = native, SearchResult = (title, _) => title == "Песня" ? [Candidate()] : [] };
        using var service = Service(provider);
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(identity, default)).Status);
        provider.SearchResult = (title, _) => title == "Песня" ? [Candidate() with { SyncedLyrics = null }] : [];
        var plain = await service.ResolveAsync(identity, default, force: true);
        Assert.Equal(LyricsStatus.Plain, plain.Status); Assert.Equal(2, plain.Document!.ProviderId);
    }

    [Fact] public void OriginalSpeedEstimateRejectsDifferentArtistsVersionsAndImplausibleRates()
    {
        var identity = track with { Title = "Песня (Sped Up)", Duration = 150 };
        Assert.Null(LyricsMatcher.ChooseSpedUpOriginal(identity, [Candidate() with { Duration = 120 }]));
        Assert.Null(LyricsMatcher.ChooseSpedUpOriginal(identity, [Candidate() with { Duration = 301 }]));
        Assert.Null(LyricsMatcher.ChooseSpedUpOriginal(identity, [Candidate() with { Duration = double.NaN }]));
        Assert.Null(LyricsMatcher.ChooseSpedUpOriginal(identity, [Candidate() with { ArtistName = "Другой артист" }]));
        Assert.Null(LyricsMatcher.ChooseSpedUpOriginal(identity, [Candidate() with { TrackName = "Песня (Remix)" }]));
        Assert.Null(LyricsMatcher.ChooseSpedUpOriginal(identity, [Candidate() with { TrackName = "Песня (Live)" }]));
        Assert.Null(LyricsMatcher.ChooseSpedUpOriginal(identity, [Candidate() with { TrackName = "Песенка" }]));
        Assert.Null(LyricsMatcher.ChooseSpedUpOriginal(track, [Candidate()]));
    }

    [Fact] public async Task UnknownDurationPreviewAndInvalidOriginalTimestampsFallBackToPlain()
    {
        foreach (var identity in new[] { track with { Title = "Песня spedup", Duration = 0 },
            track with { Title = "Песня spedup", Duration = 150, TimingAvailable = false } })
        {
            using var service = Service(new Provider { SearchResult = (title, _) => title == "Песня" ? [Candidate()] : [] });
            var result = await service.ResolveAsync(identity, default, force: true);
            Assert.Equal(LyricsStatus.Plain, result.Status); Assert.Empty(result.Document!.Lines);
        }
        var broken = Candidate() with { SyncedLyrics = "[10:00]Строка" };
        Assert.Empty(LyricsMatcher.SpedUpDocument(track with { Title = "Песня spedup", Duration = 150 }, broken).Lines);
        Assert.Equal(1, LyricsMatcher.SpedUpDocument(track with { Duration = 150 }, Candidate()).Lines[0].Start);
    }

    [Fact] public async Task FailedOriginalLookupIsUnavailableAndCanRecoverWithoutNegativeCache()
    {
        var identity = track with { Title = "Песня spedup", Duration = 150 };
        var provider = new Provider { SearchResult = (title, _) => title == "Песня"
            ? throw new HttpRequestException("no", null, HttpStatusCode.Forbidden) : [] };
        using var service = Service(provider);
        Assert.Equal(LyricsStatus.Unavailable, (await service.ResolveAsync(identity, default)).Status);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "Cache")));
        provider.SearchResult = (title, _) => title == "Песня" ? [Candidate()] : [];
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(identity, default)).Status);
    }

    [Fact] public async Task NightcoreUsesCorroboratedOriginalDurationAndRepairsOldTimingOnce()
    {
        var identity = new LyricsIdentity(1312683085, "КАКАЯ РАЗНИЦА - Рассвет (Nightcore)", "NIX", 96.078);
        var edit = Candidate(38750689) with
        {
            TrackName = "Рассвет", ArtistName = "Какая Разница", Duration = 110,
            SyncedLyrics = "[00:01.17]Первая\n[00:49.92]Вторая\n[01:17.30]"
        };
        var original = edit with { Id = 3975921, Duration = 125 };
        var hits = new[] { edit, original, original with { Id = 5, Duration = 125.1 },
            original with { Id = 6, SyncedLyrics = "[00:01.20]Первая\n[00:49.95]Вторая\n[01:17.99]" } };
        Assert.Equal(original.Id, LyricsMatcher.ChooseSpedUpOriginal(identity, hits.Reverse())!.Id);

        var provider = new Provider { Search = hits, Fail = true };
        using var service = Service(provider);
        var previous = LyricsMatcher.SpedUpDocument(identity, edit);
        var cached = new LyricsCacheRecord(identity.Fingerprint, DateTimeOffset.UtcNow,
            new(LyricsStatus.Synced, previous), SelectionVersion: 7);
        await File.WriteAllTextAsync(Path.Combine(root, "Cache", $"{identity.TrackId}-{identity.Fingerprint}.json"),
            JsonSerializer.Serialize(cached, LyricsJson.Default.LyricsCacheRecord));
        Assert.Equal(previous.Lines, (await service.ResolveAsync(identity, default)).Document!.Lines);
        provider.Fail = false;
        var updated = (await service.ResolveAsync(identity, default)).Document!;
        Assert.Equal(original.Id, updated.ProviderId);
        Assert.Equal(49.92 * identity.Duration / 125, updated.Lines[1].Start, 6);
        Assert.Equal(previous.PlainText, updated.PlainText);
        Assert.Equal(updated.Lines, (await service.ResolveAsync(identity, default)).Document!.Lines);
        Assert.Equal(2, provider.Calls);
    }

    [Fact] public async Task SpeedEditWithAnEndMarkerKeepsExistingWaveformTimingWithoutARequest()
    {
        var identity = new LyricsIdentity(1302834352, "Дипинс - Этажи (𝙨𝙥𝙚𝙚𝙙 𝙪𝙥)", "Uploader", 119.85);
        var hit = Candidate(39799453) with
        {
            TrackName = "Этажи", ArtistName = "Дипинс", Duration = 150,
            SyncedLyrics = "[00:07.64]Первая\n[01:08.02]Вторая\n[02:30.11]"
        };
        var previous = LyricsMatcher.SpedUpDocument(identity, hit);
        var cached = new LyricsCacheRecord(identity.Fingerprint, DateTimeOffset.UtcNow,
            new(LyricsStatus.Synced, previous), SelectionVersion: 5);
        var provider = new Provider();
        using var service = Service(provider);
        await File.WriteAllTextAsync(Path.Combine(root, "Cache", $"{identity.TrackId}-{identity.Fingerprint}.json"),
            JsonSerializer.Serialize(cached, LyricsJson.Default.LyricsCacheRecord));
        Assert.Equal(previous.Lines, (await service.ResolveAsync(identity, default)).Document!.Lines);
        Assert.Equal(0, provider.Calls);
    }

    [Fact] public void SpeedDurationNeedsIndependentIdsMatchingTimelineAndUnambiguousTiming()
    {
        var identity = track with { Title = "Песня (speed up)", Duration = 120 };
        var edit = Candidate() with { Duration = 150 };
        var a = edit with { Id = 2, Duration = 165 };
        var b = a with { Id = 3 };
        var c = a with { Id = 4 };
        Assert.Equal(edit.Id, LyricsMatcher.ChooseSpedUpOriginal(identity, [edit, a, b, b])!.Id);
        Assert.Equal(edit.Id, LyricsMatcher.ChooseSpedUpOriginal(identity, [edit, a, b, c with { PlainLyrics = "Другой текст" }])!.Id);
        Assert.Equal(edit.Id, LyricsMatcher.ChooseSpedUpOriginal(identity, [edit, a, b, c with { SyncedLyrics = "[02:30]Вторая" }])!.Id);
        Assert.Equal(edit.Id, LyricsMatcher.ChooseSpedUpOriginal(identity,
            [edit, a, b, c, edit with { Id = 5 }, edit with { Id = 6 }])!.Id);
        var nearEnd = new[] { edit, a, b, c }.Select(hit => hit with { SyncedLyrics = "[00:01]Первая\n[02:29]Вторая" });
        Assert.Equal(edit.Id, LyricsMatcher.ChooseSpedUpOriginal(identity, nearEnd)!.Id);
    }

    [Fact] public void PlausibleOriginalRankingPrefersUsableTimestampsThenStableMetadataMatch()
    {
        var identity = track with { Title = "Песня spedup", Duration = 150 };
        var plain = Candidate() with { SyncedLyrics = null };
        var timed = Candidate(2) with { Duration = 190 };
        Assert.Equal(2, LyricsMatcher.ChooseSpedUpOriginal(identity, [plain, timed])!.Id);
        Assert.Equal(1, LyricsMatcher.ChooseSpedUpOriginal(identity, [Candidate(2), Candidate()])!.Id);
    }

    [Fact] public async Task AutomaticSelectionUsesDurationAndNeverRequiresUserChoice()
    {
        var provider = new Provider { Search = [Candidate(), Candidate(2) with { Duration = 179.5, SyncedLyrics = "[00:06]Другая" }] };
        using var service = Service(provider);
        var result = await service.ResolveAsync(track with { Duration = 179 }, default);
        Assert.Equal(LyricsStatus.Synced, result.Status); Assert.Equal(2, result.Document!.ProviderId);
        Assert.InRange(provider.Calls, 2, 3);
    }

    [Fact] public async Task SignatureChangeInvalidatesOldAutomaticSelection()
    {
        var provider = new Provider { Exact = Candidate() }; using var service = Service(provider);
        await service.ResolveAsync(track, default); provider.Exact = null;
        Assert.Equal(LyricsStatus.NotFound, (await service.ResolveAsync(track with { Duration = 145 }, default)).Status);
        Assert.Equal(4, provider.Calls);
    }

    [Fact] public async Task PreviewGetsPlainTextEvenWhenSyncedRecordExists()
    {
        using var service = Service(new Provider { Exact = Candidate() });
        var result = await service.ResolveAsync(track with { TimingAvailable = false }, default);
        Assert.Equal(LyricsStatus.Plain, result.Status); Assert.Empty(result.Document!.Lines);
    }

    [Fact] public async Task TransientFailuresRetryAutomaticallyWithIncreasingDelay()
    {
        var provider = new Provider { Exact = Candidate(), Failures = 3 }; var clock = new Clock();
        using var service = Service(provider, clock);
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default)).Status);
        Assert.Equal(4, provider.Calls);
        Assert.Equal(new[] { 750d, 2000d, 4000d }, clock.Delays.Select(delay => delay.TotalMilliseconds));
    }

    [Fact] public async Task TimeoutRetriesButCallerCancellationStopsRequests()
    {
        var provider = new Provider { Exact = Candidate(), Failures = 1, Error = new TaskCanceledException() };
        using var service = Service(provider);
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default)).Status);
        Assert.Equal(2, provider.Calls);
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ResolveAsync(track, cancel.Token));
        Assert.Equal(2, provider.Calls);
    }

    [Fact] public async Task FailedExactRequestCanRecoverThroughSearchWithoutAButton()
    {
        var provider = new Provider { GetError = new HttpRequestException("no", null, HttpStatusCode.Forbidden), Search = [Candidate()] };
        using var service = Service(provider);
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default)).Status); Assert.Equal(2, provider.Calls);
    }

    [Fact] public async Task NetworkFailuresNeverCreateNegativeCache()
    {
        var provider = new Provider { Fail = true }; using var service = Service(provider);
        Assert.Equal(LyricsStatus.Unavailable, (await service.ResolveAsync(track, default)).Status);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "Cache")));
        provider.Fail = false; provider.Exact = Candidate();
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default)).Status);
    }

    [Fact] public async Task NotFoundIsCachedButFreshResolutionCanCheckAgain()
    {
        var provider = new Provider(); using var service = Service(provider);
        Assert.Equal(LyricsStatus.NotFound, (await service.ResolveAsync(track, default)).Status);
        await service.ResolveAsync(track, default); Assert.Equal(3, provider.Calls);
        provider.Exact = Candidate(); Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default, true)).Status);
    }

    [Fact] public async Task CancelledNonCooperativeReplyCannotWriteCacheOrBlockNextRequest()
    {
        var completion = new TaskCompletionSource<LyricsCandidate?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider { Pending = completion.Task };
        using var service = Service(provider); using var cancel = new CancellationTokenSource();
        var first = service.ResolveAsync(track, cancel.Token); var second = service.ResolveAsync(track, cancel.Token);
        Assert.Equal(1, provider.Calls); cancel.Cancel(); completion.SetResult(Candidate());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        await Task.Delay(50); Assert.Empty(Directory.GetFiles(Path.Combine(root, "Cache")));
        provider.Pending = null; provider.Exact = Candidate();
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default)).Status);
    }

    [Fact] public async Task NullDurationDoesNotDiscardOtherSearchResultsOrSupplySpeedTiming()
    {
        const string results = """
            [
              {"id":1,"trackName":"Красавица","artistName":"Ярче Солнца","duration":161.5,"plainLyrics":"Текст"},
              {"id":36205277,"trackName":"Красавица","artistName":"Ярче Солнца","duration":null,"syncedLyrics":"[00:02]Текст"},
              {"id":6595576,"trackName":"Красавица","artistName":"Ярче Солнца","duration":209,"syncedLyrics":"[01:44.50]Текст"}
            ]
            """;
        using var http = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = new StringContent(results) }));
        using var client = new LrclibClient(http);
        var candidates = await client.SearchAsync("Красавица", "Ярче Солнца", default);
        Assert.Equal(new[] { 161.5, 0, 209 }, candidates.Select(item => item.Duration));
        var identity = new LyricsIdentity(1481711422, "ЯРЧЕ СОЛНЦА - КРАСАВИЦА (speed up)", "Татьяна♡", 159.948);
        Assert.Equal(LyricsStatus.Plain, LyricsMatcher.SpedUpDocument(identity, candidates[1]).Status);
        var original = LyricsMatcher.ChooseSpedUpOriginal(identity, candidates);
        Assert.Equal(6595576, original!.Id);
        Assert.Equal(79.974, Assert.Single(LyricsMatcher.SpedUpDocument(identity, original).Lines).Start, 3);
    }

    [Fact] public async Task ExactResponseWithNullDurationKeepsTheText()
    {
        using var http = new HttpClient(new Handler(_ => new(HttpStatusCode.OK)
            { Content = new StringContent("""{"duration":null,"plainLyrics":"Текст"}""") }));
        using var client = new LrclibClient(http);
        var candidate = await client.GetAsync(track.Queries()[0], default);
        Assert.Equal(0, candidate!.Duration);
        Assert.Equal("Текст", candidate.PlainLyrics);
    }

    [Fact] public async Task ClientUsesIndependentCredentialsAndEscapesMetadata()
    {
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal("lrclib.net", request.RequestUri!.Host); Assert.Contains("%26", request.RequestUri.Query);
            Assert.Null(request.Headers.Authorization); Assert.False(request.Headers.Contains("Cookie"));
            Assert.Contains("Pookie", request.Headers.UserAgent.ToString());
            return new(HttpStatusCode.OK) { Content = new StringContent("[]") };
        }));
        using var client = new LrclibClient(http); Assert.Empty(await client.SearchAsync("Title & Other", "Artist", default));
    }

    [Fact] public async Task ClientHonors429CooldownAndRejectsLargeResponses()
    {
        var calls = 0;
        using var http = new HttpClient(new Handler(_ =>
        {
            calls++; var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(60)); return response;
        }));
        using var client = new LrclibClient(http);
        await Assert.ThrowsAsync<LyricsRateLimitException>(() => client.SearchAsync("a", "b", default));
        await Assert.ThrowsAsync<LyricsRateLimitException>(() => client.SearchAsync("a", "b", default)); Assert.Equal(1, calls);
        using var bigHttp = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[LrclibClient.MaxResponseBytes + 1]) }));
        using var bigClient = new LrclibClient(bigHttp);
        await Assert.ThrowsAsync<InvalidDataException>(() => bigClient.SearchAsync("a", "b", default));
    }

    [Fact] public async Task BackendWaitsForRateLimitBeforeRetrying()
    {
        var clock = new Clock();
        var provider = new Provider { Exact = Candidate(), Failures = 1, Error = new LyricsRateLimitException(TimeSpan.FromSeconds(4)) };
        using var service = Service(provider, clock);
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default)).Status);
        Assert.Equal(TimeSpan.FromSeconds(4), Assert.Single(clock.Delays));
    }

    [Fact] public async Task CorruptedCacheAndFailedWritesDoNotPreventShowingText()
    {
        using var service = Service(new Provider { Exact = Candidate() });
        var file = Path.Combine(root, "Cache", $"{track.TrackId}-{track.Fingerprint}.json");
        await File.WriteAllTextAsync(file, "broken");
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default)).Status);
        File.Delete(file); Directory.CreateDirectory(file);
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default)).Status);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "Cache"), "*.tmp"));
    }

    [Fact] public void FingerprintChangesMatchingRulesAndDoesNotDependOnSystemLanguage()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            var fingerprint = (track with { Duration = 180.25 }).Fingerprint;
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
            Assert.Equal(fingerprint, (track with { Duration = 180.25 }).Fingerprint);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    }

    [Fact] public async Task ExpiredTextRemainsReadableOfflineWithoutOverwritingCache()
    {
        var clock = new Clock(); var provider = new Provider { Exact = Candidate() }; using var service = Service(provider, clock);
        await service.ResolveAsync(track, default);
        var cacheFile = Directory.GetFiles(Path.Combine(root, "Cache")).Single(); var original = await File.ReadAllTextAsync(cacheFile);
        clock.At += TimeSpan.FromDays(31); provider.Fail = true;
        Assert.Equal(LyricsStatus.Synced, (await service.ResolveAsync(track, default)).Status);
        Assert.Equal(original, await File.ReadAllTextAsync(cacheFile));
    }

    [Fact] public async Task InstrumentalMatchDoesNotBecomePlainTextOrNeedSearch()
    {
        var provider = new Provider { Exact = Candidate() with { Instrumental = true, SyncedLyrics = null, PlainLyrics = null } };
        using var service = Service(provider); var result = await service.ResolveAsync(track, default);
        Assert.Equal(LyricsStatus.Instrumental, result.Status); Assert.Empty(result.Document!.Lines); Assert.Equal(1, provider.Calls);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset At = DateTimeOffset.UtcNow;
        public List<TimeSpan> Delays = [];
        public override DateTimeOffset GetUtcNow() => At;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        { Delays.Add(dueTime); At += dueTime; return new Timer(callback, state, TimeSpan.FromMilliseconds(1), Timeout.InfiniteTimeSpan); }
    }
    private sealed class Provider : ILyricsProvider
    {
        public int Calls, Failures;
        public LyricsCandidate? Exact; public LyricsCandidate[] Search = []; public bool Fail;
        public Exception Error = new HttpRequestException(); public Exception? GetError, SearchError;
        public Task<LyricsCandidate?>? Pending;
        public Func<string, string, LyricsCandidate[]>? SearchResult;
        public List<LyricsQuery> Gets = [];
        public List<(string Title, string Artist)> Searches = [];
        private void Send() { Calls++; if (Fail || Failures-- > 0) throw Error; }
        public Task<LyricsCandidate?> GetAsync(LyricsQuery query, CancellationToken token)
        { Send(); Gets.Add(query); if (GetError != null) throw GetError; return Pending ?? Task.FromResult(Exact); }
        public Task<LyricsCandidate[]> SearchAsync(string title, string artist, CancellationToken token)
        { Send(); Searches.Add((title, artist)); if (SearchError != null) throw SearchError; return Task.FromResult(SearchResult?.Invoke(title, artist) ?? Search); }
    }
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(send(request)); }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
