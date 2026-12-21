using System.Net;
using Pookie.App.Playback;
using Pookie.Lyrics;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class CanvasClientTests
{
    private static readonly LyricsIdentity Recording = new(101, "Night", "Sky", 180) { Isrc = "US-RC1-22-04584" };
    private const string First = "1111111111111111111111", Second = "2222222222222222222222";
    private const string Video = "https://canvaz.scdn.co/sample.mp4";
    private static readonly byte[] Bytes = "\0\0\0\u0010ftypisom0000"u8.ToArray();
    private const string Metadata =
        """{"content":[{"isrc":"FRX282158497","href":"https://open.spotify.com/track/3333333333333333333333"},{"isrc":"USRC12204584","href":"https://open.spotify.com/track/1111111111111111111111"},{"isrc":"USRC12204584","href":"https://open.spotify.com/track/2222222222222222222222"}]}""";

    [Fact]
    public async Task IsrcSelectsMatchingReissueAfterMissingCanvas()
    {
        using var http = new HttpClient(new Handler(uri => uri.AbsoluteUri switch
        {
            "https://api.reccobeats.com/v1/track?ids=USRC12204584" => Json(Metadata),
            "https://canvas.auramusic.site/api/canvas?trackId=" + First => new(HttpStatusCode.NotFound),
            "https://canvas.auramusic.site/api/canvas?trackId=" + Second => Result(Second, Video),
            Video => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Bytes) { Headers = { ContentType = new("video/mp4") } } },
            _ => throw new InvalidOperationException(uri.AbsoluteUri)
        }));
        Assert.Equal(Bytes, await new CanvasClient(http).FindAsync(Recording, default));
    }

    [Theory]
    [InlineData("http://canvaz.scdn.co/sample.mp4")]
    [InlineData("https://canvaz.scdn.co.example.org/sample.mp4")]
    [InlineData("https://canvaz.scdn.co:444/sample.mp4")]
    [InlineData("https://canvaz.scdn.co/sample.jpg")]
    [InlineData("https://canvaz.scdn.co/playlist.m3u8")]
    public async Task UntrustedTargetsAndWrongTrackNeverReachDecoder(string url)
    {
        using var http = new HttpClient(new Handler(uri => uri.Host switch
        {
            "api.reccobeats.com" => Json(Metadata),
            "tools.wallstream.com" or "api.music.yandex.net" or "itunes.apple.com" => new(HttpStatusCode.NotFound),
            "canvas.auramusic.site" => uri.Query.EndsWith(First) ? Result(First, url) : Result(First, Video),
            _ => throw new InvalidOperationException(uri.AbsoluteUri)
        }));
        Assert.Null(await new CanvasClient(http).FindAsync(Recording, default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IsrcFallbackRequiresTheSameCodeAndSkipsDuplicateEditions(bool outage)
    {
        var firstRequests = 0;
        using var http = new HttpClient(new Handler(uri => uri.AbsoluteUri switch
        {
            "https://api.reccobeats.com/v1/track?ids=USRC12204584" => outage ? new(HttpStatusCode.ServiceUnavailable) :
                Json("""{"content":[{"isrc":"USRC12204584","href":"https://open.spotify.com/track/1111111111111111111111"}]}"""),
            "https://tools.wallstream.com/api/spotify/isrc?q=isrc%3AUSRC12204584" => Json("""
                {"items":{"tracks":{"items":[
                    {"id":"3333333333333333333333","external_ids":{"isrc":"FRX282158497"}},
                    {"id":"1111111111111111111111","external_ids":{"isrc":"USRC12204584"}},
                    {"id":"2222222222222222222222","external_ids":{"isrc":"USRC12204584"}}
                ]}}}
                """),
            "https://canvas.auramusic.site/api/canvas?trackId=" + First when ++firstRequests == 1 => Result(First, "https://i.scdn.co/image/still"),
            "https://canvas.auramusic.site/api/canvas?trackId=" + Second => Result(Second, Video),
            Video => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Bytes) { Headers = { ContentType = new("video/mp4") } } },
            _ => throw new InvalidOperationException(uri.AbsoluteUri)
        }));
        Assert.Equal(Bytes, await new CanvasClient(http).FindAsync(Recording, default));
        Assert.Equal(1, firstRequests);
    }

    [Theory]
    [InlineData("Клава Кока", "Klava Koka")]
    [InlineData("Люся Чеботина", "Lusia Chebotina")]
    [InlineData("ХЛЕБ", "HLEB")]
    [InlineData("Мумий Тролль", "Mumiy Troll")]
    [InlineData("Дора", "Дора")]
    public async Task ExactTextHitCanResolveVideoOnAnotherEdition(string artist, string credit)
    {
        using var http = new HttpClient(new Handler(uri => uri.AbsoluteUri switch
        {
            _ when uri.Host == "tools.wallstream.com" => Json($$$$$"""
                {"items":{"tracks":{"items":[
                    {"name":"Night","artists":[{"name":"Other"}],"id":"3333333333333333333333","duration_ms":180000,"external_ids":{"isrc":"FRX282158497"}},
                    {"name":"Night","artists":[{"name":"Other"},{"name":"{{{{{credit}}}}}"}],"id":"1111111111111111111111","duration_ms":180000,"external_ids":{"isrc":"USRC12204584"}}
                ]}}}
                """),
            "https://canvas.auramusic.site/api/canvas?trackId=" + First => new(HttpStatusCode.NotFound),
            "https://api.reccobeats.com/v1/track?ids=USRC12204584" => Json(Metadata),
            "https://canvas.auramusic.site/api/canvas?trackId=" + Second => Result(Second, Video),
            Video => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Bytes) { Headers = { ContentType = new("video/mp4") } } },
            _ => throw new InvalidOperationException(uri.AbsoluteUri)
        }));
        Assert.Equal(Bytes, await new CanvasClient(http).FindAsync(Recording with { Isrc = null, Artist = artist }, default));
    }

    private const string EmptySpotify = """{"items":{"tracks":{"items":[]}}}""";

    [Theory]
    [InlineData("VILLIAN", "madk1d")]
    [InlineData("madk1d", "VILLIAN")]
    public async Task DynastyFallsBackFromSoundCloudIsrcAndRequiresBothArtists(string first, string second)
    {
        var track = new LyricsIdentity(2405352657, "ДИНАСТИЯ", "VILLIAN & madk1d", 150.511) { Isrc = "QZMHL2662110" };
        const string id = "6MtUSSf9h4s2lKkkkXdu5J";
        var requests = new List<string>();
        using var http = new HttpClient(new Handler(uri =>
        {
            requests.Add(uri.Host);
            return uri.Host switch
            {
                "api.reccobeats.com" when uri.Query == "?ids=QZMHL2662110" => Json("""{"content":[]}"""),
                "tools.wallstream.com" when uri.Query == "?q=isrc%3AQZMHL2662110" => Json(EmptySpotify),
                "tools.wallstream.com" when Uri.UnescapeDataString(uri.Query) == "?q=VILLIAN & madk1d ДИНАСТИЯ" => Json($$$$"""
                    {"items":{"tracks":{"items":[
                        {"name":"ДИНАСТИЯ","artists":[{"name":"VILLIAN"},{"name":"Other"}],"duration_ms":150425,"id":"1111111111111111111111"},
                        {"name":"ДИНАСТИЯ","artists":[{"name":"madk1d"}],"duration_ms":150425,"id":"2222222222222222222222"},
                        {"name":"ДИНАСТИЯ","artists":[{"name":"{{{{first}}}}"},{"name":"{{{{second}}}}"}],"duration_ms":150425,
                         "external_ids":{"isrc":"RUAGW2626371"},"id":"{{{{id}}}}"}
                    ]}}}
                    """),
                "canvas.auramusic.site" when uri.Query == "?trackId=" + id => Result(id, Video),
                "canvaz.scdn.co" => Clip(),
                _ => throw new InvalidOperationException(uri.AbsoluteUri)
            };
        }));
        Assert.Equal(Bytes, await new CanvasClient(http).FindAsync(track, default));
        Assert.Equal(new[] { "api.reccobeats.com", "tools.wallstream.com", "tools.wallstream.com",
            "canvas.auramusic.site", "canvaz.scdn.co" }, requests);
    }

    [Theory]
    [InlineData("Night (official audio)", "Sky", "Sky Night", "Night", "Sky", 180000)]
    [InlineData("Sky", "Night", "Sky Night", "Night", "Sky", 180000)]
    [InlineData("Cloudy Nighht", "Sky", "Sky cloudy", "Cloudy Night", "Sky", 180000)]
    [InlineData("Night (sped up)", "Sky", "Sky Night", "Night", "Sky", 212000)]
    [InlineData("Sky - Night", "Uploader", "Uploader Sky - Night", "Night", "Sky", 180000)]
    [InlineData("Night", "Sky feat. Rain", "Sky Night", "Night", "Rain & Sky", 180000)]
    public async Task AlternativeTermsRetrieveButDoNotReplaceTheFullRecording(string title, string artist, string term,
        string hitTitle, string hitArtist, int duration)
    {
        var searched = new HashSet<string>();
        using var http = new HttpClient(new Handler(uri =>
        {
            if (uri.Host == "tools.wallstream.com")
            {
                var query = Uri.UnescapeDataString(uri.Query[3..]);
                Assert.True(searched.Add(query));
                if (query != term) return Json(EmptySpotify);
                return Json($$$$"""
                    {"items":{"tracks":{"items":[
                      {"name":"{{{{hitTitle}}}}","artists":[{"name":"{{{{hitArtist}}}}"}],"duration_ms":{{{{duration}}}},"id":"1111111111111111111111"}
                    ]}}}
                    """);
            }
            return uri.AbsoluteUri switch
            {
                "https://canvas.auramusic.site/api/canvas?trackId=" + First => Result(First, Video),
                Video => Clip(),
                _ => throw new InvalidOperationException(uri.AbsoluteUri)
            };
        }));
        Assert.Equal(Bytes, await new CanvasClient(http).FindAsync(new(1, title, artist, 180), default));
        Assert.InRange(searched.Count, 2, 8);
    }

    [Theory]
    [InlineData("Night (sped up)", "Night", 180000)]
    [InlineData("Night (sped up)", "Night", 361000)]
    [InlineData("Night (sped up)", "Night (Remix)", 210000)]
    [InlineData("Night (Live)", "Night", 180000)]
    [InlineData("Cloudy Night", "Cloudy", 180000)]
    [InlineData("Cloudy Night", "Cloudy Night", 182001)]
    public async Task FallbackRejectsOtherEditsDurationsAndPartialTitles(string title, string hitTitle, int duration)
    {
        using var http = new HttpClient(new Handler(uri => uri.Host switch
        {
            "tools.wallstream.com" => Json($$$$"""
                {"items":{"tracks":{"items":[
                  {"name":"{{{{hitTitle}}}}","artists":[{"name":"Sky"}],"duration_ms":{{{{duration}}}},"id":"1111111111111111111111"}
                ]}}}
                """),
            "api.music.yandex.net" or "itunes.apple.com" => new(HttpStatusCode.NotFound),
            _ => throw new InvalidOperationException(uri.AbsoluteUri)
        }));
        Assert.Null(await new CanvasClient(http).FindAsync(new(1, title, "Sky", 180), default));
    }

    [Fact]
    public async Task FragmentWithTwoPlausibleSpellingsIsAmbiguous()
    {
        using var http = new HttpClient(new Handler(uri => uri.Host switch
        {
            "tools.wallstream.com" => Json("""
                {"items":{"tracks":{"items":[
                  {"name":"Cloudy Night","artists":[{"name":"Sky"}],"duration_ms":180000,"id":"1111111111111111111111"},
                  {"name":"Cloudy Light","artists":[{"name":"Sky"}],"duration_ms":180000,"id":"2222222222222222222222"}
                ]}}}
                """),
            "api.music.yandex.net" or "itunes.apple.com" => new(HttpStatusCode.NotFound),
            _ => throw new InvalidOperationException(uri.AbsoluteUri)
        }));
        Assert.Null(await new CanvasClient(http).FindAsync(new(1, "Cloudy Sight", "Sky", 180), default));
    }

    [Fact]
    public async Task YandexRetriesCleanTitleAfterEmptySearch()
    {
        using var http = new HttpClient(new Handler(uri => uri.AbsoluteUri switch
        {
            _ when uri.Host == "tools.wallstream.com" => new(HttpStatusCode.NotFound),
            _ when uri.AbsoluteUri == Search.Replace("Night", "Night%20%28demo%29") => Json("""{"result":{"tracks":{"results":[]}}}"""),
            Search => Shots(),
            Resolver => Clip(),
            _ => throw new InvalidOperationException(uri.AbsoluteUri)
        }));
        Assert.Equal(Bytes, await new CanvasClient(http).FindAsync(new(1, "Night (demo)", "Sky", 180), default));
    }

    [Fact]
    public async Task AppleRetriesCleanTitleAndAcceptsLandscapeArtwork()
    {
        using var http = new HttpClient(new Handler(uri => uri.AbsoluteUri switch
        {
            _ when uri.Host is "tools.wallstream.com" or "api.music.yandex.net" => new(HttpStatusCode.NotFound),
            _ when uri.AbsoluteUri == AppleSearch + "%20%28demo%29" => Json("""{"results":[]}"""),
            AppleSearch => Json(AppleCatalog),
            AppleAlbum => Json(AppleCover),
            AppleRoot + "index.m3u8" => Json(AppleManifest.Replace("360x360", "480x270")),
            AppleRoot + "small.m3u8" => Json(AppleVideo),
            AppleRoot + "video.mp4" => Clip(),
            _ => throw new InvalidOperationException(uri.AbsoluteUri)
        }));
        Assert.Equal(Bytes, await new CanvasClient(http).FindAsync(new(1, "Night (demo)", "Sky", 180), default));
    }

    [Fact]
    public async Task TextSearchChecksArtistVersionAndDuration()
    {
        var requests = new List<string>();
        using var http = new HttpClient(new Handler(uri =>
        {
            requests.Add(uri.AbsoluteUri);
            return uri.Host switch
            {
                "tools.wallstream.com" => Json("""
                    {"items":{"tracks":{"items":[
                        {"name":"Night","artists":[{"name":"Cloud"}],"id":"1111111111111111111111","duration_ms":180000},
                        {"name":"Night (Remix)","artists":[{"name":"Sky"}],"id":"1111111111111111111111","duration_ms":180000},
                        {"name":"Night","artists":[{"name":"Sky"}],"id":"1111111111111111111111","duration_ms":213000},
                        {"name":"Night","artists":[{"name":"Sky"}],"id":"2222222222222222222222","duration_ms":180250}
                    ]}}}
                    """),
                _ => new(HttpStatusCode.NotFound)
            };
        }));
        Assert.Null(await new CanvasClient(http).FindAsync(Recording with { Isrc = null }, default));
        Assert.Equal(new[] { "https://tools.wallstream.com/api/spotify/isrc?q=Sky%20Night",
            "https://canvas.auramusic.site/api/canvas?trackId=" + Second, Search, AppleSearch }, requests);
    }

    private const string Search = "https://api.music.yandex.net/search?text=Sky%20Night&type=track&page=0&nocorrect=true";
    private const string Resolver = "https://runtime.strm.yandex.ru/videos/sample/outputs/loop.mp4";
    private const string Stream = "https://strm-fra-04.strm.yandex.net/vh-music-video-converted/vod-content/id/mp4/ysign1=test/H264.mp4";
    private static HttpResponseMessage Clip() => new(HttpStatusCode.OK)
        { Content = new ByteArrayContent(Bytes) { Headers = { ContentType = new("video/mp4") } } };
    private static HttpResponseMessage Redirect(string target) => new(HttpStatusCode.Found) { Headers = { Location = new(target) } };
    private static HttpResponseMessage Shots(string url = Resolver) => Json($$$$"""
        {"result":{"tracks":{"results":[
            {"title":"Night","artists":[{"name":"Sky"}],"durationMs":180012,"backgroundVideoUri":"{{{{url}}}}"}
        ]}}}
        """);

    [Fact]
    public async Task RegionalSearchOnlyHandlesMetadataAndKeepsTheWorkingExitAcrossTracks()
    {
        int direct = 0, catalogs = 0, connections = 0, searches = 0, clips = 0;
        var target = new Uri("socks5://proxy.test:1080");
        var search = new YandexVideoSearch(_ =>
        {
            catalogs++;
            return Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>([
                new(new("http://relay.test:80"), "", 0, MaintainedRelay: true),
                new(new("http://unavailable.test:80"), "DK", 1),
                new(target, "KG", 500)]);
        }, handler: proxy =>
        {
            connections++;
            Assert.Equal(target, proxy);
            return new Handler(uri =>
            {
                Assert.Equal(Search, uri.AbsoluteUri);
                searches++;
                return Shots();
            });
        });
        using var http = new HttpClient(new Handler(uri =>
        {
            if (uri.Host == "tools.wallstream.com") return new(HttpStatusCode.NotFound);
            if (uri.AbsoluteUri == Search && ++direct == 1) return new(HttpStatusCode.UnavailableForLegalReasons);
            if (uri.AbsoluteUri == Resolver) return Redirect(Stream);
            Assert.Equal(Stream, uri.AbsoluteUri);
            clips++;
            return Clip();
        }));
        var client = new CanvasClient(http, search);
        Assert.Equal(Bytes, await client.FindAsync(Recording with { Isrc = null }, default));
        Assert.Equal(Bytes, await client.FindAsync(Recording with { Isrc = null, TrackId = 102 }, default));
        Assert.Equal((1, 1, 1, 2, 2), (direct, catalogs, connections, searches, clips));
        search.CloseConnection();
    }

    [Fact]
    public async Task UnreachableRegionalBatchTriesFreshExitsOnlyAfterAppleMisses()
    {
        int catalogs = 0, apple = 0, direct = 0;
        var first = new RegionalProxyEndpoint(new("http://first.test"), "RU", 1);
        var second = new RegionalProxyEndpoint(new("http://second.test"), "MD", 2);
        var search = new YandexVideoSearch(_ =>
            Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>(++catalogs == 1 ? [first] : [first, second]),
            handler: proxy => new Handler(uri =>
            {
                Assert.Equal(Search, uri.AbsoluteUri);
                if (proxy == first.Address)
                {
                    Assert.Equal(0, apple);
                    throw new HttpRequestException();
                }
                Assert.Equal(1, apple);
                return Shots();
            }));
        using var http = new HttpClient(new Handler(uri =>
        {
            if (uri.Host == "tools.wallstream.com") return new(HttpStatusCode.NotFound);
            if (uri.AbsoluteUri == Search) { direct++; return new(HttpStatusCode.UnavailableForLegalReasons); }
            if (uri.AbsoluteUri == AppleSearch) { apple++; return new(HttpStatusCode.NotFound); }
            Assert.Equal(Resolver, uri.AbsoluteUri);
            return Clip();
        }));
        Assert.Equal(Bytes, await new CanvasClient(http, search).FindAsync(Recording with { Isrc = null }, default));
        search.CloseConnection();
        Assert.Equal((2, 1, 1), (catalogs, apple, direct));
    }

    [Fact]
    public async Task YandexChecksRecordingBeforeFollowingSignedRedirect()
    {
        var requests = new List<string>();
        using var http = new HttpClient(new Handler(uri =>
        {
            requests.Add(uri.AbsoluteUri);
            return uri.AbsoluteUri switch
            {
                _ when uri.Host == "api.reccobeats.com" => Json(Metadata),
                _ when uri.Host == "canvas.auramusic.site" => new(HttpStatusCode.NotFound),
                _ when uri.Host == "tools.wallstream.com" => new(HttpStatusCode.ServiceUnavailable),
                Search => Json($$$$"""
                    {"result":{"tracks":{"results":[
                      {"title":"Night","artists":[{"name":"Sky"}],"durationMs":180000,"videoCover":{"uri":"https://runtime.strm.yandex.ru/videos/album.mp4"}},
                      {"title":"Night","artists":[{"name":"Sky"}],"durationMs":180000,"isrc":"FRX282158497","backgroundVideoUri":"https://runtime.strm.yandex.ru/videos/different.mp4"},
                      {"title":"Night","artists":[{"name":"Cloud"}],"durationMs":180000,"backgroundVideoUri":"https://runtime.strm.yandex.ru/videos/cover.mp4"},
                      {"title":"Night","artists":[{"name":"Sky"}],"durationMs":180000,"version":"Remix","backgroundVideoUri":"https://runtime.strm.yandex.ru/videos/remix.mp4"},
                      {"title":"Night","artists":[{"name":"Sky"}],"durationMs":183000,"backgroundVideoUri":"https://runtime.strm.yandex.ru/videos/edit.mp4"},
                      {"title":"Night","artists":[{"name":"Sky"}],"durationMs":180000,"backgroundVideoUri":"{{{{Resolver}}}}"}
                    ]}}}
                    """),
                Resolver => Redirect(Stream),
                Stream => Clip(),
                _ => throw new InvalidOperationException(uri.AbsoluteUri)
            };
        }));
        Assert.Equal(Bytes, await new CanvasClient(http).FindAsync(Recording, default));
        Assert.Equal(new[] { "api.reccobeats.com", "canvas.auramusic.site", "canvas.auramusic.site", "tools.wallstream.com",
            "api.music.yandex.net", "runtime.strm.yandex.ru", "strm-fra-04.strm.yandex.net" }, requests.Select(u => new Uri(u).Host));
    }

    [Fact]
    public async Task RussianCollaborationUsesBothCreditsAndOnlyPublicSearchTerms()
    {
        var track = new LyricsIdentity(111, "Кино", "ЛСП, GONE.Fludd", 210.86);
        var query = Uri.EscapeDataString("ЛСП, GONE.Fludd Кино");
        using var http = new HttpClient(new Handler(uri => uri.Host switch
        {
            "tools.wallstream.com" => new(HttpStatusCode.NotFound),
            "api.music.yandex.net" when uri.Query == $"?text={query}&type=track&page=0&nocorrect=true" => Json("""
                {"result":{"tracks":{"results":[
                    {"title":"Кино","artists":[{"name":"ЛСП"},{"name":"GONE.Fludd"}],"durationMs":210820,
                     "backgroundVideoUri":"https://video-preview.s3.yandex.net/vh/sample.mp4"}
                ]}}}
                """),
            "video-preview.s3.yandex.net" => Clip(),
            _ => throw new InvalidOperationException(uri.AbsoluteUri)
        }));
        Assert.Equal(Bytes, await new CanvasClient(http).FindAsync(track, default));
    }

    [Theory]
    [InlineData("http://runtime.strm.yandex.ru/videos/sample.mp4", false)]
    [InlineData("https://runtime.strm.yandex.ru.example.org/videos/sample.mp4", false)]
    [InlineData("https://runtime.strm.yandex.ru/videos/sample.jpg", false)]
    [InlineData("https://strm.yandex.net.example.org/stream.mp4", true)]
    [InlineData("https://example.org@a.strm.yandex.net/stream.mp4", true)]
    [InlineData("https://strm-fra-04.strm.yandex.net:444/stream.mp4", true)]
    [InlineData("https://example.org/stream.mp4", true)]
    [InlineData("https://a.strm.yandex.net/stream.m3u8", true)]
    public async Task VideoShotsRejectUntrustedLinksAtEveryHop(string target, bool redirect)
    {
        using var http = new HttpClient(new Handler(uri => uri.AbsoluteUri switch
        {
            _ when uri.Host == "tools.wallstream.com" => new(HttpStatusCode.NotFound),
            AppleSearch => new(HttpStatusCode.NotFound),
            Search => Shots(redirect ? Resolver : target),
            Resolver when redirect => Redirect(target),
            _ => throw new InvalidOperationException(uri.AbsoluteUri)
        }));
        Assert.Null(await new CanvasClient(http).FindAsync(Recording with { Isrc = null }, default));
    }

    [Theory]
    [InlineData(HttpStatusCode.UnavailableForLegalReasons)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task RefusedSearchBacksOffWithoutDisablingSpotify(HttpStatusCode status)
    {
        int searches = 0, spotify = 0;
        using var http = new HttpClient(new Handler(uri =>
        {
            if (uri.Host == "tools.wallstream.com") { spotify++; return new(HttpStatusCode.NotFound); }
            if (uri.Host == "itunes.apple.com") return new(HttpStatusCode.NotFound);
            Assert.Equal("api.music.yandex.net", uri.Host);
            searches++;
            return new(status);
        }));
        var client = new CanvasClient(http);
        Assert.Null(await client.FindAsync(Recording with { Isrc = null }, default));
        Assert.Null(await client.FindAsync(Recording with { Isrc = null, Title = "Day" }, default));
        Assert.Equal(1, searches);
        Assert.Equal(2, spotify);
        Assert.Equal(status == HttpStatusCode.UnavailableForLegalReasons, client.ResetRegion());
        Assert.Null(await client.FindAsync(Recording with { Isrc = null, Title = "Sunset" }, default));
        Assert.Equal(status == HttpStatusCode.UnavailableForLegalReasons ? 2 : 1, searches);
    }

    [Theory]
    [InlineData("video/mp4", 16777217, true)]
    [InlineData("video/mp4", 32, true)]
    [InlineData("text/html", 16, true)]
    [InlineData("video/mp4", 16, false)]
    public async Task RejectsOversizedTruncatedAndInvalidClips(string type, long size, bool validHeader)
    {
        using var http = new HttpClient(new Handler(uri => uri.AbsoluteUri switch
        {
            _ when uri.Host == "tools.wallstream.com" => new(HttpStatusCode.NotFound),
            AppleSearch => new(HttpStatusCode.NotFound),
            Search => Shots(),
            Resolver => new(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(validHeader ? Bytes : new byte[Bytes.Length])
                    { Headers = { ContentType = new(type), ContentLength = size } }
            },
            _ => throw new InvalidOperationException(uri.AbsoluteUri)
        }));
        Assert.Null(await new CanvasClient(http).FindAsync(Recording with { Isrc = null }, default));
    }

    [Fact]
    public async Task IncompleteTimingAndPrivateLinksNeverTriggerTextSearch()
    {
        using var http = new HttpClient(new Handler(uri => throw new InvalidOperationException(uri.AbsoluteUri)));
        var client = new CanvasClient(http);
        Assert.Null(await client.FindAsync(Recording with { Isrc = null, TimingAvailable = false }, default));
        Assert.Null(await client.FindAsync(Recording with { Isrc = null, Title = "https://soundcloud.com/test" }, default));
        Assert.Null(await client.FindAsync(Recording with { Isrc = null, Artist = "" }, default));
    }

    [Fact]
    public async Task SlowSpotifyDoesNotDelayAvailableYandexClipAndIsCancelled()
    {
        var handler = new SlowSpotify();
        using var http = new HttpClient(handler);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var clip = await new CanvasClient(http).FindAsync(Recording with { Isrc = null }, deadline.Token);
        Assert.Equal(Bytes, clip);
        Assert.True(handler.Cancelled);
    }

    private sealed class SlowSpotify : HttpMessageHandler
    {
        internal bool Cancelled;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "tools.wallstream.com")
            {
                try { await Task.Delay(Timeout.Infinite, token); }
                finally { Cancelled = token.IsCancellationRequested; }
            }
            if (uri.AbsoluteUri == Search) return Shots();
            Assert.Equal(Resolver, uri.AbsoluteUri);
            return Clip();
        }
    }

    [Fact]
    public async Task CancellationDoesNotStartFallback()
    {
        using var stop = new CancellationTokenSource();
        using var http = new HttpClient(new Handler(uri =>
        {
            Assert.Equal("tools.wallstream.com", uri.Host);
            stop.Cancel();
            return new(HttpStatusCode.NotFound);
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new CanvasClient(http).FindAsync(Recording with { Isrc = null }, stop.Token));
    }

    private const string AppleSearch = "https://itunes.apple.com/search?country=us&media=music&entity=song&limit=12&term=Sky%20Night";
    private const string AppleAlbum = "https://music.apple.com/us/album/42";
    private const string ApplePage = "https://music.apple.com/us/album/something/42";
    private const string AppleRoot = "https://mvod.itunes.apple.com/itunes-assets/HLSMusic122/v4/abc/";
    private const string AppleCatalog = """
        {"results":[
          {"kind":"song","artistName":"Other","trackName":"Night","collectionId":11,"trackTimeMillis":180000},
          {"kind":"song","artistName":"Sky","trackName":"Night (Remix)","collectionId":12,"trackTimeMillis":180000},
          {"kind":"song","artistName":"Sky","trackName":"Night","collectionId":13,"trackTimeMillis":193000},
          {"kind":"song","artistName":"Sky","trackName":"Night","collectionId":42,"trackTimeMillis":180123}
        ]}
        """;
    private const string AppleManifest = """
        #EXTM3U
        #EXT-X-STREAM-INF:BANDWIDTH=200000,CODECS="avc1.64001f",RESOLUTION=768x768
        large.m3u8
        #EXT-X-STREAM-INF:CODECS="hvc1.64001f",RESOLUTION=240x240
        hevc.m3u8
        #EXT-X-STREAM-INF:BANDWIDTH=120000,CODECS="avc1.64001f",RESOLUTION=486x486
        medium.m3u8
        #EXT-X-STREAM-INF:BANDWIDTH=100000,CODECS="avc1.64001f",RESOLUTION=360x360
        small.m3u8
        """;
    private const string AppleVideo = """
        #EXTM3U
        #EXT-X-MAP:URI="video.mp4",BYTERANGE="897@0"
        #EXTINF:3.00000,
        #EXT-X-BYTERANGE:91731@897
        video.mp4
        #EXT-X-ENDLIST
        """;
    private const string AppleCover = "<amp-ambient-video class=\"editorial-video editorial-video--cover\" src=\"" + AppleRoot + "index.m3u8\">";

    [Theory]
    [InlineData(HttpStatusCode.UnavailableForLegalReasons)]
    [InlineData(HttpStatusCode.OK)]
    public async Task MissingVideoOrBlockedCatalogSelectsSmallMatchingAppleAlbumLoop(HttpStatusCode yandex)
    {
        var requests = new List<string>();
        using var http = new HttpClient(new Handler(uri =>
        {
            requests.Add(uri.AbsoluteUri);
            return uri.AbsoluteUri switch
            {
                _ when uri.Host == "tools.wallstream.com" => new(HttpStatusCode.NotFound),
                Search => new(yandex) { Content = new StringContent("{}") },
                AppleSearch => Json(AppleCatalog),
                AppleAlbum => Redirect(ApplePage),
                ApplePage => Json(AppleCover),
                AppleRoot + "index.m3u8" => Json(AppleManifest),
                AppleRoot + "small.m3u8" => Json(AppleVideo),
                AppleRoot + "video.mp4" => Clip(),
                _ => throw new InvalidOperationException(uri.AbsoluteUri)
            };
        }));
        Assert.Equal(Bytes, await new CanvasClient(http).FindAsync(Recording with { Isrc = null }, default));
        Assert.Equal(new[] { Search, AppleSearch, AppleAlbum, ApplePage, AppleRoot + "index.m3u8",
            AppleRoot + "small.m3u8", AppleRoot + "video.mp4" }, requests.Skip(1));
    }

    [Theory]
    [InlineData("redirect")]
    [InlineData("wrongAlbum")]
    [InlineData("notCover")]
    [InlineData("foreignManifest")]
    [InlineData("foreignStream")]
    [InlineData("encrypted")]
    [InlineData("foreignClip")]
    [InlineData("multipleFiles")]
    public async Task MotionArtworkOnlyUsesAnUnencryptedSingleFileOnApple(string issue)
    {
        using var http = new HttpClient(new Handler(uri => uri.AbsoluteUri switch
        {
            _ when uri.Host is "tools.wallstream.com" or "api.music.yandex.net" => new(HttpStatusCode.NotFound),
            AppleSearch => Json(AppleCatalog),
            AppleAlbum when issue == "redirect" => Redirect("https://music.apple.com.example.org/us/album/song/42"),
            AppleAlbum when issue == "wrongAlbum" => Redirect("https://music.apple.com/us/album/song/43"),
            AppleAlbum => Redirect(ApplePage),
            ApplePage when issue == "notCover" => Json(AppleCover.Replace("editorial-video--cover", "related")),
            ApplePage when issue == "foreignManifest" => Json(AppleCover.Replace("mvod.itunes.apple.com", "example.org")),
            ApplePage => Json(AppleCover),
            AppleRoot + "index.m3u8" when issue == "foreignStream" => Json(AppleManifest.Replace("small.m3u8", "https://example.org/a.m3u8").Replace("medium.m3u8", "https://example.org/b.m3u8")),
            AppleRoot + "index.m3u8" => Json(AppleManifest),
            AppleRoot + "small.m3u8" when issue == "encrypted" => Json("#EXT-X-KEY:METHOD=AES-128\n" + AppleVideo),
            AppleRoot + "small.m3u8" when issue == "multipleFiles" => Json(AppleVideo.Replace("#EXT-X-ENDLIST", "other.mp4\n#EXT-X-ENDLIST")),
            AppleRoot + "small.m3u8" when issue == "foreignClip" => Json(AppleVideo.Replace("video.mp4", "https://example.org/v.mp4")),
            _ => throw new InvalidOperationException(uri.AbsoluteUri)
        }));
        Assert.Null(await new CanvasClient(http).FindAsync(Recording with { Isrc = null }, default));
    }

    private static HttpResponseMessage Result(string id, string url) => Json($$"""{"trackId":"{{id}}","canvasUrl":"{{url}}"}""");
    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };
    private sealed class Handler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(respond(request.RequestUri!));
    }
}
