using System.Net;
using Pookie.App.Playback;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class RegionalPlaybackSourceTests
{
    [Fact]
    public async Task NetworkSwitchDropsOldLookupAndRetriesOnceOnFreshConnection()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<string>();
        var attempts = 0;
        using var pool = new RegionalPlaybackPool(
            _ => Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>([new(new("https://a.test"), "FI", 1)]),
            _ => Task.FromResult("publicId"), (_, id) => new RegionalPlaybackSource(
                Interlocked.Increment(ref attempts) == 1 ? new DelayedHandler(started, release)
                    : new Handler(_ => Text("""[{"id":42,"monetization_model":"SUB_HIGH_TIER"}]""")), id));
        var pending = pool.CheckGoPlusAsync([42], default);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        pool.ResetNetwork();
        Assert.Equal(42, Assert.Single(await pending.WaitAsync(TimeSpan.FromSeconds(3))));
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task HealthyConnectionIsSharedAcrossHealthTierAndProfileRequests()
    {
        var opened = 0;
        var calls = 0;
        using var pool = new RegionalPlaybackPool(
            _ => Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>([new(new("https://a.test"), "FI", 1)]),
            _ => Task.FromResult("publicId"), (_, id) =>
            {
                opened++;
                return new RegionalPlaybackSource(new Handler(request =>
                {
                    calls++;
                    return request.RequestUri!.AbsolutePath == "/tracks"
                        ? Text("""[{"id":42,"monetization_model":"SUB_HIGH_TIER"},{"id":44,"monetization_model":"AD_SUPPORTED"}]""")
                        : Text("""{"collection":[{"id":42}]}""");
                }), id);
            });
        await pool.WarmAsync(default);
        var result = await pool.CheckTiersAsync([42, 43, 44], default);
        Assert.Equal([42L], result.Paid);
        Assert.Equal([44L], result.Free);
        Assert.NotNull(await pool.GetProfilePageAsync(new("https://api-v2.soundcloud.com/users/7/tracks?limit=30"), 0, default));
        Assert.Equal(1, opened);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task RateLimitPausesRegionalRequestsAcrossOperations()
    {
        var calls = 0;
        using var pool = new RegionalPlaybackPool(
            _ => Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>([new(new("https://a.test"), "FI", 1)]),
            _ => Task.FromResult("publicId"), (_, id) => new RegionalPlaybackSource(new Handler(_ =>
            {
                calls++;
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                    { Headers = { RetryAfter = new(TimeSpan.FromMinutes(2)) } };
            }), id));
        await Assert.ThrowsAsync<HttpRequestException>(() => pool.CheckGoPlusAsync([42], default));
        var error = await Assert.ThrowsAsync<SoundCloudException>(() => pool.ResolveAsync(42));
        Assert.Equal(429, error.StatusCode);
        Assert.True(error.RetryAfterUtc > DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task SeparateAnonymousClientDiscoversMetadataAndPreservesDrmAuthorization()
    {
        var paths = new List<string>();
        using var source = new RegionalPlaybackSource(new Handler(request =>
        {
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            Assert.False(request.Headers.Contains("x-datadome-clientid"));
            Assert.Empty(request.RequestUri!.UserInfo);
            var host = request.RequestUri.Host; var path = request.RequestUri.AbsolutePath;
            paths.Add(host + path);
            if (host == "soundcloud.com" && path == "/") return Text("""
                {"hydratable":"apiClient","data":{"id":"anonymousClient"}}
                """);
            Assert.Equal("api-v2.soundcloud.com", host);
            Assert.Contains("client_id=anonymousClient", request.RequestUri.Query);
            if (path == "/tracks/42") return Text("""
                {"id":42,"policy":"MONETIZE","duration":114641,"track_authorization":"regionalAuth",
                 "media":{"transcodings":[{"url":"https://api-v2.soundcloud.com/regional-stream?track_authorization=stale",
                 "snipped":false,"format":{"protocol":"ctr-encrypted-hls"}}]}}
                """);
            Assert.Equal("/regional-stream", path);
            Assert.Contains("track_authorization=regionalAuth", request.RequestUri.Query);
            Assert.DoesNotContain("stale", request.RequestUri.Query);
            return Text("""{"url":"https://playback.media-streaming.soundcloud.cloud/full.m3u8","licenseAuthToken":"regionalLicense"}""");
        }));
        var track = await source.GetTrackAsync(42);
        var stream = await source.ResolveTranscodingAsync(track, Assert.Single(track.Media!.Transcodings));
        Assert.NotNull(stream);
        Assert.True(stream.Protected);
        Assert.Equal("regionalLicense", stream.LicenseAuthToken);
        Assert.Equal(114.641, stream.Duration, 3);
        Assert.Equal(new[] { "soundcloud.com/", "api-v2.soundcloud.com/tracks/42", "api-v2.soundcloud.com/regional-stream" }, paths);
    }

    [Theory]
    [InlineData("{\"collection\":[{\"id\":123}]}", true)]
    [InlineData("{\"collection\":[]}", false)]
    [InlineData("{}", false)]
    public async Task BackgroundConnectionCheckNeedsPublicApiMetadata(string json, bool expected)
    {
        using var source = new RegionalPlaybackSource(new Handler(request =>
        {
            Assert.Equal("https://api-v2.soundcloud.com/search/users?q=soundcloud&limit=1&client_id=publicId", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            return Text(json);
        }), "publicId");
        Assert.Equal(expected, await source.CheckConnectionAsync(default));
    }

    [Theory]
    [InlineData("file:///proxy")]
    [InlineData("ftp://proxy.test")]
    [InlineData("http://proxy.test/#fragment")]
    [InlineData("http://proxy.test/?query")]
    public void InvalidProxyConfigurationIsRejected(string value) =>
        Assert.Throws<ArgumentException>(() => new RegionalPlaybackSource(new Uri(value)));

    [Fact]
    public async Task SeededPublicClientIdNeverBringsAccountHeadersOrLoadsHomepage()
    {
        using var source = new RegionalPlaybackSource(new Handler(request =>
        {
            Assert.Equal("api-v2.soundcloud.com", request.RequestUri!.Host);
            Assert.Contains("client_id=publicId", request.RequestUri.Query);
            Assert.Null(request.Headers.Authorization); Assert.False(request.Headers.Contains("Cookie"));
            Assert.False(request.Headers.Contains("x-datadome-clientid"));
            return Text("""{"id":42,"policy":"ALLOW"}""");
        }), "publicId");
        Assert.Equal(42, (await source.GetTrackAsync(42)).Id);
    }

    [Fact]
    public async Task ProfileReadsSkipSuppressedPagesAndUseOnlyAnonymousCredentials()
    {
        RegionalProxyEndpoint[] proxies = [new(new("https://a.test"), "FI", 1), new(new("https://b.test"), "NL", 2)];
        using var pool = new RegionalPlaybackPool(_ => Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>(proxies),
            _ => Task.FromResult("publicId"), (proxy, clientId) => new RegionalPlaybackSource(new Handler(request =>
            {
                Assert.Null(request.Headers.Authorization);
                Assert.False(request.Headers.Contains("Cookie"));
                Assert.False(request.Headers.Contains("x-datadome-clientid"));
                Assert.Equal("https://api-v2.soundcloud.com/stream/users/7?limit=30&client_id=publicId", request.RequestUri!.AbsoluteUri);
                return Text(proxy.Host == "a.test" ? """{"collection":[{}]}""" :
                    """{"collection":[{"type":"track-repost"},{"type":"track"}]}""");
            }), clientId));
        var uri = new Uri("https://api-v2.soundcloud.com/stream/users/7?limit=30");
        var page = await pool.GetProfilePageAsync(uri, 1, default);
        Assert.Equal(2, page?.GetProperty("collection").GetArrayLength());
        Assert.Null(await pool.GetProfilePageAsync(uri, 2, default));
    }

    [Fact]
    public async Task ProfilePaginationReusesSuccessfulConnectionsAndDropsAFailedOne()
    {
        var opened = 0;
        var calls = 0;
        using var pool = new RegionalPlaybackPool(
            _ => Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>([new(new("https://a.test"), "FI", 1)]),
            _ => Task.FromResult("publicId"), (_, id) =>
            {
                opened++;
                return new RegionalPlaybackSource(new Handler(_ => ++calls == 3
                    ? new HttpResponseMessage(HttpStatusCode.BadGateway)
                    : Text("""{"collection":[{"id":42,"title":"Track"}]}""")), id);
            });
        var first = new Uri("https://api-v2.soundcloud.com/users/7/tracks?limit=30");
        var next = new Uri(first.AbsoluteUri + "&offset=30");
        Assert.NotNull(await pool.GetProfilePageAsync(first, 0, default));
        Assert.NotNull(await pool.GetProfilePageAsync(next, 0, default));
        await Assert.ThrowsAsync<HttpRequestException>(() => pool.GetProfilePageAsync(next, 0, default));
        Assert.Equal(1, opened);
        Assert.Equal(3, calls);
        Assert.NotNull(await pool.GetProfilePageAsync(next, 0, default));
        Assert.Equal(2, opened);
    }

    [Fact]
    public async Task TierChecksCombineOnlyConfirmedIdsAcrossAnonymousExits()
    {
        RegionalProxyEndpoint[] proxies = [new(new("https://a.test"), "FI", 1),
            new(new("https://b.test"), "SE", 2), new(new("https://c.test"), "NL", 3)];
        var queries = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var pool = new RegionalPlaybackPool(_ => Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>(proxies),
            _ => Task.FromResult("publicId"), (proxy, clientId) => new RegionalPlaybackSource(new Handler(request =>
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Null(request.Headers.Authorization);
                Assert.False(request.Headers.Contains("Cookie"));
                Assert.False(request.Headers.Contains("x-datadome-clientid"));
                Assert.Equal("https://api-v2.soundcloud.com/tracks", request.RequestUri!.GetLeftPart(UriPartial.Path));
                queries.Add(request.RequestUri.Query);
                return proxy.Host switch
                {
                    "a.test" => new HttpResponseMessage(HttpStatusCode.BadGateway),
                    "b.test" => Text("""[{"id":1,"monetization_model":"SUB_HIGH_TIER"},{"id":2,"policy":"BLOCK"},{"id":99,"monetization_model":"SUB_HIGH_TIER"}]"""),
                    _ => Text("""[{"id":2,"monetization_model":"SUB_HIGH_TIER"},{"id":3,"policy":"SNIP"}]""")
                };
            }), clientId));
        var confirmed = await pool.CheckGoPlusAsync([1, 2, 3], default);
        Assert.Equal([1L, 2L], confirmed);
        Assert.Equal(3, queries.Count);
        Assert.All(queries, query => Assert.Matches(@"^\?ids=(1,)?(2,)?3&client_id=publicId$", query));
    }

    [Fact]
    public async Task PlaylistWaitsForAnonymousTierAndRetainsOnlyPrimaryTrackData()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var pool = new RegionalPlaybackPool(
            _ => Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>([new(new("https://a.test"), "FI", 1)]),
            _ => Task.FromResult("publicId"), (_, id) => new RegionalPlaybackSource(new DelayedHandler(started, release), id));
        using var primary = new HttpClient(new Handler(_ => Text("""
            {"id":1,"tracks":[{"id":42,"title":"Primary","policy":"BLOCK","monetization_model":"NOT_APPLICABLE",
             "track_authorization":"local"}]}
            """)));
        var api = new SoundCloudWebClient(primary, "public") { RegionalGoPlusLookup = pool.CheckGoPlusAsync };
        var loading = api.GetCollectionTracksAsync(LibraryData.FromPlaylist(new() { Id = 1 }));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(loading.IsCompleted);
        release.SetResult("""[{"id":42,"title":"Regional","monetization_model":"SUB_HIGH_TIER","track_authorization":"other"}]""");
        var track = Assert.Single((await loading).Tracks);
        Assert.True(track.IsGoPlus);
        Assert.Equal("Primary", track.Title);
        Assert.Equal("local", track.TrackAuthorization);
        Assert.Equal("BLOCK", track.Policy);
    }

    [Fact]
    public async Task TierLookupReusesOneConnectionForWholePageAndSkipsUnsupportedRegions()
    {
        RegionalProxyEndpoint[] proxies = [new(new("http://fast.test"), "BY", 1),
            new(new("socks5://stable.test"), "NL", 3000, VerifiedUptime: 94)];
        var opened = 0;
        var calls = 0;
        using var pool = new RegionalPlaybackPool(_ => Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>(proxies),
            _ => Task.FromResult("publicId"), (proxy, clientId) =>
            {
                Assert.Equal("stable.test", proxy.Host);
                opened++;
                return new RegionalPlaybackSource(new Handler(request =>
                {
                    var ids = request.RequestUri!.Query.Split('&')[0].Split('=')[1].Split(',');
                    Assert.Equal(++calls == 1 ? 50 : 6, ids.Length);
                    return Text($$"""[{"id":{{ids[0]}},"monetization_model":"SUB_HIGH_TIER"}]""");
                }), clientId);
            });
        var result = await pool.CheckGoPlusAsync(Enumerable.Range(1, 56).Select(i => (long)i).ToArray(), default);
        Assert.Equal([1L, 51L], result);
        Assert.Equal(1, opened);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task VerifiedRoutesRemainUsableWhenTheOrdinaryCatalogueFails()
    {
        using var feeds = new HttpClient(new Handler(request =>
        {
            if (request.RequestUri!.Host == "bad.test") throw new HttpRequestException();
            Assert.Equal(RegionalProxyCatalog.VerifiedFeed, request.RequestUri);
            return Text("""[{"proxy":"8.8.8.8:8080","ptype":"http","country":"NL","https":true,"uptime_7d":75}]""");
        }));
        var verified = new RegionalProxyCatalog(feeds, [new("https://bad.test/feed"), RegionalProxyCatalog.VerifiedFeed]);
        using var pool = new RegionalPlaybackPool(verified.GetAsync,
            _ => Task.FromResult("publicId"), (_, id) => new RegionalPlaybackSource(new Handler(_ =>
                Text("""[{"id":42,"monetization_model":"SUB_HIGH_TIER"}]""")), id));
        var confirmed = await pool.CheckGoPlusAsync([42], default);
        Assert.Equal(42, Assert.Single(confirmed));
    }

    [Fact]
    public void VerifiedFeedUsesPublicTlsCapableExitsAndPrioritizesReliability()
    {
        var entries = RegionalProxyCatalog.ParseVerified("""
            [{"proxy":"8.8.8.8:8080","ptype":"http","country":"US","https":true,"latency":10,"uptime_7d":5},
             {"proxy":"1.1.1.1:1080","ptype":"socks5","country":"nl","https":true,"latency":3000,"uptime_7d":80},
             {"proxy":"127.0.0.1:8080","ptype":"http","country":"GB","https":true},
             {"proxy":"[::ffff:10.0.0.1]:8080","ptype":"http","country":"US","https":true},
             {"proxy":"user:pass@8.8.8.8:8080","ptype":"http","country":"US","https":true},
             {"proxy":"example.com:3128","ptype":"http","country":"US","https":true},
             {"proxy":"1.0.0.1:1080","ptype":"socks4","country":"US","https":true},
             {"proxy":"8.8.4.4:80","ptype":"http","country":"GB","https":false}]
            """u8.ToArray());
        var ordered = new RegionalPlaybackRoutes(TimeProvider.System, null, new(TimeProvider.System, null)).Order(entries, 0).List;
        Assert.Equal(["NL", "US"], ordered.Select(p => p.Country));
        Assert.Equal(["socks5", "http"], ordered.Select(p => p.Address.Scheme));
    }

    private sealed class DelayedHandler(TaskCompletionSource started, TaskCompletionSource<string> release) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            started.SetResult();
            return Text(await release.Task.WaitAsync(token));
        }
    }

    private static HttpResponseMessage Text(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text) };
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }
}
