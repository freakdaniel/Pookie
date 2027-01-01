using System.Net;
using System.Text;
using Pookie.App.Playback;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class RegionalPlaybackPoolTests
{
    [Fact]
    public void MetadataPrefersVerifiedCandidatesUntilLocalSuccessSupersedesFeedRank()
    {
        var clock = new Clock();
        var health = new RegionalProxyHealth(clock, null);
        var routes = new RegionalPlaybackRoutes(clock, null, health);
        var unknown = Endpoint(1);
        var verified = Enumerable.Range(2, 4)
            .Select(i => Endpoint(i) with { VerifiedUptime = 100 - i, Country = "NL" }).ToArray();
        RegionalProxyEndpoint[] list = [unknown, .. verified];
        Assert.Equal(verified, routes.Order(list, 0, RegionalUse.Tier).List.Take(4));
        health.Observe(unknown.Address, RegionalUse.Profile, TimeSpan.FromMilliseconds(250), "ok");
        Assert.Equal(unknown, routes.Order(list, 0, RegionalUse.Tier).List.First());
        health.Observe(unknown.Address, RegionalUse.Health, TimeSpan.Zero, "timeout");
        Assert.DoesNotContain(unknown, routes.Order(list, 0, RegionalUse.Tier).List);
    }

    [Fact]
    public async Task ConcurrentTierLookupsRespectSharedLimitAndKeepPlaybackAvailable()
    {
        var active = 0;
        var observed = new System.Collections.Concurrent.ConcurrentBag<int>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var pool = new RegionalPlaybackPool(
            _ => Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>([Endpoint(1)]),
            _ => Task.FromResult("publicId"), (_, id) => new RegionalPlaybackSource(new AsyncHandler(async (request, token) =>
            {
                if (request.RequestUri!.AbsolutePath == "/tracks/99")
                    return """{"id":99,"policy":"ALLOW","media":{"transcodings":[{"url":"https://api-v2.soundcloud.com/mock","format":{"protocol":"progressive"}}]}}""";
                if (request.RequestUri.AbsolutePath == "/mock")
                    return """{"url":"https://cf-media.sndcdn.com/mock"}""";
                var count = Interlocked.Increment(ref active);
                observed.Add(count);
                if (count == 4) started.TrySetResult();
                try
                {
                    await release.Task.WaitAsync(token);
                    return """[{"id":42,"monetization_model":"SUB_HIGH_TIER"}]""";
                }
                finally { Interlocked.Decrement(ref active); }
            }), id));
        var tasks = Enumerable.Range(0, 40).Select(_ => pool.CheckGoPlusAsync([42], default)).ToArray();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        try { Assert.True((await pool.ResolveAsync(99).WaitAsync(TimeSpan.FromSeconds(2))).UsedRegionalSource); }
        finally { release.SetResult(); }
        await Task.WhenAll(tasks);
        Assert.Equal(4, observed.Max());
        Assert.Equal(0, active);
    }

    private sealed class AsyncHandler(Func<HttpRequestMessage, CancellationToken, Task<string>> respond) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            new(HttpStatusCode.OK) { Content = new StringContent(await respond(request, token)) };
    }

    [Fact]
    public async Task SharedDeadlineIncludesPrimaryRequestAndStopsRegionalWork()
    {
        var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var pool = Pool([Endpoint(1)], _ => new WaitingSource(() => { }, () => disposed.TrySetResult()));
        var resolver = new SoundCloudStreamResolver(new Source(() => null, preview: true)) { RegionalResolver = pool };
        var error = await Assert.ThrowsAsync<SoundCloudException>(() =>
            PlaybackController.ResolveStreamAsync(resolver, 1280681, default, TimeSpan.FromMilliseconds(250)));
        Assert.False(error.TrackUnavailable);
        await disposed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PlaybackController.ResolveStreamAsync(resolver, 1280681, cancelled.Token));
    }

    [Fact]
    public async Task ConcurrentReadersShareDiscoveryButCancellingOneDoesNotCancelAnother()
    {
        var calls = 0;
        var discovered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var pool = new RegionalPlaybackPool(
            _ => Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>([Endpoint(1)]),
            _ => { calls++; return discovered.Task; },
            (_, id) => new RegionalPlaybackSource(new Handler(_ => new(HttpStatusCode.OK)
                { Content = new StringContent("""[{"id":42,"monetization_model":"SUB_HIGH_TIER"}]""") }), id));
        using var cancel = new CancellationTokenSource();
        var first = pool.CheckGoPlusAsync([41], cancel.Token);
        var second = pool.CheckGoPlusAsync([42], default);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        discovered.SetResult("publicId");
        Assert.Equal(42, Assert.Single(await second));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void BothFeedSchemasExcludeLocalAddressesCredentialsAndUnsupportedProtocols()
    {
        var endpoints = RegionalProxyCatalog.Parse(Encoding.UTF8.GetBytes("""
            [{"protocol":"http","ip":"8.8.8.8","port":8080,"ssl":true,"country_code":"SE","latency_ms":80},
             {"protocol":"socks5","ip":"1.1.1.1","port":1080,"geolocation":{"country":"us"}},
             {"protocol":"http","ip":"127.0.0.1","port":80,"country_code":"SE"},
             {"protocol":"http","ip":"192.168.1.2","port":80,"country_code":"SE"},
             {"protocol":"http","ip":"169.254.169.254","port":80,"country_code":"SE"},
             {"protocol":"http","ip":"::ffff:10.0.0.1","port":80,"country_code":"SE"},
             {"protocol":"http","ip":"fc00::1","port":80,"country_code":"SE"},
             {"protocol":"socks4","ip":"8.8.4.4","port":80,"country_code":"SE"},
             {"protocol":"http","ip":"attacker.test","port":80,"country_code":"SE"},
             {"protocol":"http","ip":"8.8.4.4","port":"invalid","country_code":"SE"},
             {"protocol":"http","ip":"8.8.4.4","port":80,"ssl":false,"country_code":"SE"},
             {"protocol":"http","ip":"8.8.8.8","port":8080,"ssl":true,"country_code":"SE"}]
            """));
        Assert.Equal(2, endpoints.Count);
        Assert.Equal(new[] { "SE", "US" }, endpoints.Select(endpoint => endpoint.Country));
        Assert.All(endpoints, endpoint => Assert.Empty(endpoint.Address.UserInfo));
    }

    [Fact]
    public async Task IndependentFeedFailureDoesNotPreventRefreshAndOldDataSurvivesOutage()
    {
        var clock = new Clock(); var reads = 0; var available = true;
        using var http = new HttpClient(new Handler(request =>
        {
            reads++;
            if (request.RequestUri!.Host == "bad.test" || !available) return new(HttpStatusCode.ServiceUnavailable);
            return new(HttpStatusCode.OK) { Content = new StringContent("""[{"protocol":"socks5","ip":"8.8.8.8","port":1080,"country_code":"SE"}]""") };
        }));
        var catalog = new RegionalProxyCatalog(http, [new("https://bad.test/list"), new("https://good.test/list")], clock);
        Assert.Single(await catalog.GetAsync(default));
        Assert.Single(await catalog.GetAsync(default));
        Assert.Equal(2, reads);
        clock.Now += TimeSpan.FromMinutes(11); available = false;
        Assert.Single(await catalog.GetAsync(default));
        Assert.Equal(4, reads);
    }

    [Fact]
    public async Task WorkingMetadataWithoutUsableStreamDoesNotWinAndFailedExitCoolsDown()
    {
        var clock = new Clock(); var brokenCalls = 0; var winningCalls = 0;
        var endpoints = new[] { Endpoint(1), Endpoint(2) };
        using var pool = Pool(endpoints, uri => uri == endpoints[0].Address
            ? new Source(() => { brokenCalls++; return new SoundCloudException("Missing stream", 404); })
            : new Source(() => { winningCalls++; return null; }), clock);
        var result = await pool.ResolveAsync(42, protocols: ["ctr-encrypted-hls"]);
        Assert.True(result.UsedRegionalSource); Assert.Equal("regionalLicense", result.Stream.LicenseAuthToken);
        Assert.Equal(1, brokenCalls); Assert.Equal(1, winningCalls);
        await pool.ResolveAsync(42);
        Assert.Equal(1, brokenCalls); Assert.Equal(2, winningCalls);
    }

    [Fact]
    public void MaintainedRelayIsParsedAsDataWithoutAcceptingLocalOrExecutableValues()
    {
        var relay = Assert.Single(RegionalProxyCatalog.ParseMaintainedRelay("return { type: 'http', host: '8.8.8.8', port: 8080, };"));
        Assert.True(relay.MaintainedRelay);
        Assert.Equal("http://8.8.8.8:8080/", relay.Address.AbsoluteUri);
        Assert.Empty(RegionalProxyCatalog.ParseMaintainedRelay("return { type: 'http', host: '127.0.0.1', port: 8080, };"));
        Assert.Empty(RegionalProxyCatalog.ParseMaintainedRelay("return { type: 'http', host: getHost(), port: 8080, };"));
    }

    [Fact]
    public async Task HealthyExitAndPublicClientIdSurviveTemporaryCatalogOutage()
    {
        var catalogs = 0; var ids = 0; var endpoints = new[] { Endpoint(1) };
        using var pool = new RegionalPlaybackPool(_ => Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>(++catalogs == 1 ? endpoints : []),
            _ => { ids++; return Task.FromResult("publicId"); }, (_, _) => new Source(() => null));
        Assert.True((await pool.ResolveAsync(42)).UsedRegionalSource);
        Assert.True((await pool.ResolveAsync(42)).UsedRegionalSource);
        Assert.Equal(2, catalogs); Assert.Equal(1, ids);
    }

    [Fact]
    public async Task PoolCancellationStopsEveryWorkerAndDoesNotStartMoreThanFour()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = 0; var disposed = 0;
        using var cancel = new CancellationTokenSource();
        using var pool = Pool(Enumerable.Range(1, 20).Select(Endpoint).ToArray(), _ => new WaitingSource(
            () => { if (Interlocked.Increment(ref active) == 4) started.SetResult(); }, () => Interlocked.Increment(ref disposed)));
        var pending = pool.ResolveAsync(42, cancel.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(4, active); Assert.Equal(4, disposed);
    }

    [Fact]
    public async Task EmptyOrRestrictedPoolDoesNotPermanentlyMarkTrackUnavailable()
    {
        using var pool = Pool([Endpoint(1)], _ => new Source(() => null, preview: true));
        var error = await Assert.ThrowsAsync<SoundCloudException>(() => pool.ResolveAsync(42));
        Assert.False(error.TrackUnavailable);
    }

    [Fact]
    public async Task HealthHistoryRestoresOnlyRediscoveredRoutesAndForgetsStaleResults()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var clock = new Clock();
            var health = new RegionalProxyHealth(clock, directory.FullName);
            var first = Endpoint(1);
            health.Observe(first.Address, RegionalUse.Tier, TimeSpan.FromMilliseconds(200), "ok");
            health.Observe(new("http://name:password@proxy.test:8080"), RegionalUse.Profile, TimeSpan.Zero, "ok");
            await health.SaveAsync(default);
            var file = await File.ReadAllTextAsync(Assert.Single(directory.GetFiles()).FullName);
            Assert.DoesNotContain("8.8.", file);
            Assert.DoesNotContain("password", file);
            Assert.DoesNotContain("proxy.test", file);
            var restored = new RegionalProxyHealth(clock, directory.FullName);
            await restored.LoadAsync(default);
            restored.Match([Endpoint(2)]);
            Assert.False(restored.Ready(first.Address));
            restored.Match([first]);
            Assert.True(restored.Ready(first.Address));
            clock.Now += TimeSpan.FromMinutes(11);
            Assert.False(restored.Ready(first.Address));
            clock.Now += TimeSpan.FromDays(7);
            Assert.Empty(restored.Snapshot(RegionalUse.Tier).Rank);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void HealthDistinguishesLimitsRestrictionsAndRepeatedTransportFailures()
    {
        var clock = new Clock();
        var health = new RegionalProxyHealth(clock, null);
        var uri = Endpoint(1).Address;
        health.Observe(uri, RegionalUse.Tier, TimeSpan.FromSeconds(.3), "ok");
        foreach (var reason in new[] { "limited", "server", "restricted", "api" })
            health.Observe(uri, RegionalUse.Playback, TimeSpan.Zero, reason);
        Assert.True(health.Ready(uri));
        health.Observe(uri, RegionalUse.Profile, TimeSpan.Zero, "timeout");
        Assert.Contains(uri, health.Snapshot(RegionalUse.Playback).Cooling);
        clock.Now += TimeSpan.FromSeconds(31);
        Assert.Empty(health.Snapshot(RegionalUse.Playback).Cooling);
        health.Observe(uri, RegionalUse.Playback, TimeSpan.Zero, "timeout");
        clock.Now += TimeSpan.FromSeconds(31);
        Assert.Contains(uri, health.Snapshot(RegionalUse.Tier).Cooling);
        health.NetworkChanged();
        Assert.Empty(health.Snapshot(RegionalUse.Playback).Cooling);
    }

    [Fact]
    public async Task WarmRouteKeepsItsCountryAndResolvesFreshStreamWithoutRacingThreeOtherExits()
    {
        var exits = new[] { Endpoint(1), Endpoint(2), Endpoint(3), Endpoint(4) };
        var calls = new List<Uri>();
        var countries = new List<string>();
        using var pool = Pool(exits, uri =>
        {
            calls.Add(uri);
            return new Source(() => null, preview: uri == exits[0].Address);
        });
        pool.ProbeCompleted += (country, _, _, result) => { if (result == "full-stream") countries.Add(country); };
        await pool.ResolveAsync(10);
        calls.Clear();
        await pool.ResolveAsync(10);
        Assert.Equal(exits[1].Address, Assert.Single(calls));
        Assert.Equal(new[] { "SE", "SE" }, countries);
    }

    [Fact]
    public async Task RestrictedExitRotatesForThisRecordingOnlyAndRemainsEligibleForAnotherTrack()
    {
        var clock = new Clock();
        var exits = new[] { Endpoint(1), Endpoint(2) };
        var calls = new List<Uri>();
        var preview = true;
        using var pool = Pool(exits, uri => { calls.Add(uri); return new Source(() => null, preview); }, clock);
        await Assert.ThrowsAsync<SoundCloudException>(() => pool.ResolveAsync(10));
        Assert.Equal(2, calls.Count);
        calls.Clear();
        preview = false;
        await Assert.ThrowsAsync<SoundCloudException>(() => pool.ResolveAsync(10));
        Assert.Empty(calls);
        await pool.ResolveAsync(11);
        Assert.Equal(exits[0].Address, Assert.Single(calls));
        clock.Now += TimeSpan.FromMinutes(3);
        await pool.ResolveAsync(10);
        Assert.Equal(2, calls.Count);
    }

    [Fact]
    public async Task NextAttemptReachesExitsOutsideTheFirstBatchIncludingAnotherHostOnOneSubnet()
    {
        var extra = new RegionalProxyEndpoint(new("socks5://8.8.1.2:1080"), "SE", 32);
        var exits = Enumerable.Range(1, 24).Select(Endpoint).Append(extra).ToArray();
        var attempts = 0;
        using var pool = Pool(exits, uri =>
        {
            attempts++;
            return new Source(() => null, preview: uri != extra.Address);
        });
        await Assert.ThrowsAsync<SoundCloudException>(() => pool.ResolveAsync(10));
        Assert.Equal(24, attempts);
        Assert.True((await pool.ResolveAsync(10)).UsedRegionalSource);
        Assert.Equal(25, attempts);
    }

    [Fact]
    public async Task StalledPreferredExitIsCancelledOnceAnotherRouteSucceeds()
    {
        var exits = new[] { Endpoint(1), Endpoint(2) };
        var stalled = false;
        var disposed = false;
        var calls = new List<Uri>();
        using var pool = Pool(exits, uri =>
        {
            calls.Add(uri);
            return stalled && uri == exits[0].Address
                ? new WaitingSource(() => { }, () => disposed = true) : new Source(() => null);
        });
        await pool.ResolveAsync(10);
        stalled = true;
        await pool.ResolveAsync(10).WaitAsync(TimeSpan.FromSeconds(4));
        Assert.True(disposed);
        calls.Clear();
        await pool.ResolveAsync(10);
        Assert.Equal(exits[1].Address, Assert.Single(calls));
    }

    [Fact]
    public async Task SuccessfulRouteSurvivesRestartOnlyWhileFreshAndInTheCatalog()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var clock = new Clock();
            var exits = new[] { Endpoint(1), Endpoint(2) };
            var calls = new List<Uri>();
            RegionalPlaybackPool NewPool(RegionalProxyEndpoint[] list, bool broken = false) => new(
                _ => Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>(list), _ => Task.FromResult("publicId"),
                (uri, _) =>
                {
                    calls.Add(uri);
                    return new Source(() => broken ? new IOException("disconnected") : null);
                }, clock, cacheDirectory: directory.FullName);
            using (var first = NewPool([exits[1]])) await first.ResolveAsync(42);
            var cache = Assert.Single(directory.GetFiles());
            Assert.Equal(40, cache.Length);
            var persisted = await File.ReadAllBytesAsync(cache.FullName);
            calls.Clear();
            using (var restart = NewPool(exits)) await restart.ResolveAsync(27);
            Assert.Equal(exits[1].Address, Assert.Single(calls));
            using (var failed = NewPool(exits, broken: true))
                await Assert.ThrowsAsync<SoundCloudException>(() => failed.ResolveAsync(42));
            Assert.False(File.Exists(cache.FullName));
            await File.WriteAllBytesAsync(cache.FullName, persisted);
            calls.Clear();
            using (var changed = NewPool([exits[0]])) await changed.ResolveAsync(42);
            Assert.Equal(exits[0].Address, Assert.Single(calls));
            await File.WriteAllBytesAsync(cache.FullName, persisted);
            clock.Now += TimeSpan.FromMinutes(11);
            calls.Clear();
            using (var expired = NewPool(exits)) await expired.ResolveAsync(42);
            Assert.Equal(exits[0].Address, Assert.Single(calls));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task FailedWarmRouteIsDemotedAndSuccessfulReplacementWinsTheNextElection()
    {
        var clock = new Clock();
        var exits = new[] { Endpoint(1), Endpoint(2) };
        var fail = false;
        var calls = new List<Uri>();
        using var pool = Pool(exits, uri =>
        {
            calls.Add(uri);
            return new Source(() => fail && uri == exits[0].Address ? new HttpRequestException() : null);
        }, clock);
        await pool.ResolveAsync(41);
        calls.Clear();
        fail = true;
        await pool.ResolveAsync(42);
        Assert.Equal(exits.Select(p => p.Address), calls);
        clock.Now += TimeSpan.FromMinutes(3);
        calls.Clear();
        await pool.ResolveAsync(41);
        Assert.Equal(exits[1].Address, Assert.Single(calls));
    }

    private static RegionalProxyEndpoint Endpoint(int index) => new(new($"socks5://8.8.{index}.1:1080"), "SE", index);
    private static RegionalPlaybackPool Pool(IReadOnlyList<RegionalProxyEndpoint> endpoints, Func<Uri, ISoundCloudPlaybackSource> create, TimeProvider? clock = null) =>
        new(_ => Task.FromResult(endpoints), _ => Task.FromResult("publicId"), (uri, clientId) =>
        { Assert.Equal("publicId", clientId); return create(uri); }, clock);

    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }
    private sealed class Source(Func<Exception?> streamFailure, bool preview = false) : ISoundCloudPlaybackSource
    {
        public Task<SoundCloudTrack> GetTrackAsync(long id, CancellationToken cancellationToken = default) => Task.FromResult(new SoundCloudTrack
        {
            Id = id, Policy = preview ? "SNIP" : "MONETIZE", Duration = 114641, TrackAuthorization = "regionalAuth",
            Media = new() { Transcodings = [new() { Url = "https://api-v2.soundcloud.com/stream", Format = new() { Protocol = "ctr-encrypted-hls" } }] }
        });
        public Task<SoundCloudStream?> ResolveTranscodingAsync(SoundCloudTrack track, Transcoding transcoding, CancellationToken cancellationToken = default)
        {
            var failure = streamFailure();
            return failure == null ? Task.FromResult<SoundCloudStream?>(new(new("https://cf-media.sndcdn.com/full.m3u8"), "ctr-encrypted-hls", 114.641) { LicenseAuthToken = "regionalLicense" })
                : Task.FromException<SoundCloudStream?>(failure);
        }
    }
    private sealed class WaitingSource(Action started, Action disposed) : ISoundCloudPlaybackSource, IDisposable
    {
        public async Task<SoundCloudTrack> GetTrackAsync(long id, CancellationToken cancellationToken = default)
        {
            started();
            return await new TaskCompletionSource<SoundCloudTrack>().Task.WaitAsync(cancellationToken);
        }
        public Task<SoundCloudStream?> ResolveTranscodingAsync(SoundCloudTrack track, Transcoding transcoding, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Cancelled metadata must never reach a stream request.");
        public void Dispose() => disposed();
    }
}
