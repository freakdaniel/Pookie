using System.Net;
using Pookie.App.Playback;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class YandexVideoSearchTests
{
    private static readonly RegionalProxyEndpoint Fixed = new(new("socks5://fixed.test:1080"), "", 0);
    private static HttpResponseMessage Unavailable() => new(HttpStatusCode.UnavailableForLegalReasons);
    private static HttpResponseMessage Empty() => new(HttpStatusCode.OK) { Content = new StringContent("""{"result":{"tracks":{"results":[]}}}""") };
    private static Task<IReadOnlyList<RegionalProxyEndpoint>> List(params RegionalProxyEndpoint[] routes) =>
        Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>(routes);

    [Theory]
    [InlineData(200, false)]
    [InlineData(301, false)]
    [InlineData(401, false)]
    [InlineData(403, false)]
    [InlineData(429, false)]
    [InlineData(451, true)]
    [InlineData(503, true)]
    public async Task OnlyBareRegionalDenialCanStartDiscovery(int status, bool retry)
    {
        int direct = 0;
        var search = new YandexVideoSearch(_ => throw new InvalidOperationException("Unexpected discovery"));
        using var primary = new HttpClient(new Handler(_ =>
        {
            direct++;
            var response = status == 200 ? Empty() : new HttpResponseMessage((HttpStatusCode)status);
            if (retry) response.Headers.RetryAfter = new(TimeSpan.FromMinutes(1));
            return response;
        }));
        using var first = await search.FindAsync(primary, "Sky Night", default);
        Assert.Equal(status == 200, first != null);
        Assert.False(search.ResetRegion());
        using var next = await search.FindAsync(primary, "Sky Day", default);
        Assert.Equal(status is 200 or 301 ? 2 : 1, direct);
    }

    [Fact]
    public async Task FixedProxyUsesAnIndependentAnonymousTransportAndRespectsServerBackoff()
    {
        using var transport = RegionalProxyEndpoint.CreateHandler(Fixed.Address);
        Assert.False(transport.UseCookies);
        Assert.False(transport.AllowAutoRedirect);
        Assert.Null(transport.ServerCertificateCustomValidationCallback);
        int routes = 0, direct = 0;
        var search = new YandexVideoSearch(_ => List(Fixed), handler: proxy => new Handler(request =>
        {
            Assert.Equal(Fixed.Address, proxy);
            Assert.Equal("https://api.music.yandex.net/search?text=Sky%20Day&type=track&page=0&nocorrect=true", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            Assert.Null(request.Headers.ProxyAuthorization);
            Assert.False(request.Headers.Contains("Cookie"));
            Assert.False(request.Headers.Contains("x-datadome-clientid"));
            routes++;
            return new(HttpStatusCode.TooManyRequests);
        }));
        using var primary = new HttpClient(new Handler(_ => { direct++; return Unavailable(); }));
        primary.DefaultRequestHeaders.Authorization = new("OAuth", "private");
        primary.DefaultRequestHeaders.Add("Cookie", "test=private");
        primary.DefaultRequestHeaders.Add("x-datadome-clientid", "private");
        Assert.Null(await search.FindAsync(primary, "Sky Day", default));
        Assert.True(search.ResetRegion());
        Assert.Null(await search.FindAsync(primary, "Sky Day", default));
        Assert.Equal((1, 1), (direct, routes));
    }

    [Fact]
    public async Task DeadPreferredExitIsSkippedUntilNetworkChanges()
    {
        var attempts = new List<string>();
        var search = new YandexVideoSearch(_ => List(new(new("http://a.test"), "RU", 1), new(new("http://b.test"), "BY", 2)),
            handler: proxy => new Handler(_ =>
            {
                attempts.Add(proxy.Host);
                if (attempts.Count == 2) throw new HttpRequestException();
                return Empty();
            }));
        int direct = 0;
        using var primary = new HttpClient(new Handler(_ => ++direct == 1 ? Unavailable() : Empty()));
        foreach (var title in new[] { "one", "two", "three" })
        {
            using var data = await search.FindAsync(primary, title, default);
            Assert.NotNull(data);
        }
        Assert.True(search.ResetRegion());
        using var result = await search.FindAsync(primary, "four", default);
        Assert.NotNull(result);
        Assert.Equal(2, direct);
        Assert.Equal(new[] { "a.test", "a.test", "b.test", "b.test" }, attempts);
    }

    [Fact]
    public async Task RejectedExitCannotBlockAnotherWorkingConnection()
    {
        var attempts = new List<string>();
        var search = new YandexVideoSearch(_ => List(new(new("http://a.test"), "KG", 1), new(new("http://b.test"), "KZ", 2)),
            handler: proxy => new Handler(_ =>
            {
                attempts.Add(proxy.Host);
                return proxy.Host == "a.test" ? new(HttpStatusCode.Forbidden) : Empty();
            }));
        using var primary = new HttpClient(new Handler(_ => Unavailable()));
        using var first = await search.FindAsync(primary, "Sky Night", default);
        using var second = await search.FindAsync(primary, "Sky Day", default);
        search.CloseConnection();
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(new[] { "a.test", "b.test", "b.test" }, attempts);
    }

    [Fact]
    public async Task DiscoveryIsBoundedAndDoesNotRetryFailedHostsOnEveryTrack()
    {
        var exits = Enumerable.Range(1, 16).Select(i =>
            new RegionalProxyEndpoint(new Uri($"http://p{i}.test"), "RU", i)).ToArray();
        var attempts = new HashSet<Uri>();
        var search = new YandexVideoSearch(_ => List(exits), handler: proxy => new Handler(_ =>
        {
            Assert.True(attempts.Add(proxy));
            return new(HttpStatusCode.OK) { Content = new StringContent("<html>not a result</html>") };
        }));
        using var primary = new HttpClient(new Handler(_ => Unavailable()));
        Assert.Null(await search.FindAsync(primary, "Sky Night", default));
        Assert.Equal(12, attempts.Count);
        Assert.Null(await search.FindAsync(primary, "Sky Day", default));
        Assert.Equal(exits.Length, attempts.Count);
    }

    [Fact]
    public async Task CancellationOfRegionalSearchStopsRemainingCandidates()
    {
        using var stop = new CancellationTokenSource();
        int calls = 0;
        var search = new YandexVideoSearch(_ => List(Fixed, new(new("http://other.test"), "RU", 1)),
            handler: _ => new Handler(_ =>
            {
                calls++;
                stop.Cancel();
                throw new OperationCanceledException();
            }));
        using var primary = new HttpClient(new Handler(_ => Unavailable()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search.FindAsync(primary, "Sky Day", stop.Token));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(429)]
    [InlineData(403)]
    public async Task WarmupOnlyChecksRegionalRoutesAfterRegionalDenial(int status)
    {
        using var primary = new HttpClient(new Handler(request =>
        {
            Assert.Contains("text=music&", request.RequestUri!.Query);
            return status == 200 ? Empty() : new((HttpStatusCode)status);
        }));
        var search = new YandexVideoSearch(_ => throw new InvalidOperationException("Unexpected discovery"));
        await search.WarmAsync(primary, Path.GetTempPath());
        Assert.False(search.RegionUnavailable);
    }

    [Fact]
    public async Task WarmupKeepsFastConnectionAndRestoresOnlyCurrentCatalogEntries()
    {
        using var directory = new TempCache();
        var slow = new RegionalProxyEndpoint(new("http://slow.test"), "RU", 1);
        var fast = new RegionalProxyEndpoint(new("http://fast.test"), "KZ", 500);
        var dead = new RegionalProxyEndpoint(new("http://dead.test"), "BY", 2);
        var attempts = new List<string>();
        var connections = 0;
        using var primary = new HttpClient(new Handler(_ => Unavailable()));
        var search = new YandexVideoSearch(_ => List(slow, fast, dead,
            new(new("http://ineligible.test"), "DK", 1), new(new("http://relay.test"), "", 1, true)),
            handler: proxy =>
            {
                connections++;
                return new ProbeHandler(async (request, token) =>
                {
                    Assert.Null(request.Headers.Authorization);
                    Assert.False(request.Headers.Contains("Cookie"));
                    Assert.Equal("api.music.yandex.net", request.RequestUri!.Host);
                    attempts.Add(proxy.Host);
                    if (proxy == slow.Address) await Task.Delay(80, token);
                    if (proxy == dead.Address) return new(HttpStatusCode.Forbidden);
                    return Empty();
                });
            });
        await search.WarmAsync(primary, directory.Path);
        Assert.Equal(3, connections);
        using var data = await search.FindAsync(primary, "Sky Night", default);
        Assert.NotNull(data);
        Assert.Equal("fast.test", attempts.Last());
        Assert.Equal(3, connections);
        search.CloseConnection();

        var hashes = await File.ReadAllLinesAsync(Path.Combine(directory.Path, "canvas-routes"));
        Assert.Equal(2, hashes.Length);
        Assert.All(hashes, hash => Assert.Matches("^[A-F0-9]{64}$", hash));
        var fresh = new RegionalProxyEndpoint(new("http://new.test"), "RU", 1);
        attempts.Clear();
        var restarted = new YandexVideoSearch(_ => List(fresh, fast),
            handler: proxy => new Handler(_ => { attempts.Add(proxy.Host); return Empty(); }));
        await restarted.WarmAsync(primary, directory.Path);
        Assert.Equal(new[] { "fast.test", "new.test" }, attempts);
        restarted.CloseConnection();
    }

    [Fact]
    public async Task WarmupLimitsConcurrencyAndSkipsFailedExitsDuringPlayback()
    {
        using var directory = new TempCache();
        var routes = Enumerable.Range(1, 16).Select(n =>
            new RegionalProxyEndpoint(new Uri($"http://p{n}.test"), "RU", n)).ToArray();
        using var primary = new HttpClient(new Handler(_ => Unavailable()));
        int active = 0, calls = 0;
        var search = new YandexVideoSearch(_ => List(routes), handler: proxy => new ProbeHandler(async (request, token) =>
        {
            if (!request.RequestUri!.Query.Contains("text=music&"))
            {
                Assert.DoesNotContain(routes.Take(12), item => item.Address == proxy);
                return Empty();
            }
            Assert.InRange(Interlocked.Increment(ref active), 1, 3);
            Interlocked.Increment(ref calls);
            await Task.Delay(10, token);
            Interlocked.Decrement(ref active);
            throw new HttpRequestException();
        }));
        await search.WarmAsync(primary, directory.Path);
        Assert.Equal(12, calls);
        Assert.Empty(Directory.GetFiles(directory.Path));
        using var data = await search.FindAsync(primary, "Sky Night", default);
        Assert.NotNull(data);
        search.CloseConnection();
    }

    [Fact]
    public async Task WarmupStopsOnShutdownAndNeverCachesFixedCredentials()
    {
        using var directory = new TempCache();
        using var primary = new HttpClient(new Handler(_ => Unavailable()));
        var proxy = Fixed with { Address = new("http://user:pass@fixed.test") };
        var search = new YandexVideoSearch(_ => List(proxy), handler: _ => new Handler(_ => Empty()));
        await search.WarmAsync(primary, directory.Path);
        search.CloseConnection();
        Assert.Empty(Directory.GetFiles(directory.Path));

        using var lifetime = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new YandexVideoSearch(_ => List(proxy), lifetime.Token, _ => new ProbeHandler(async (_, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return Empty();
        }));
        var warmup = pending.WarmAsync(primary, directory.Path);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        lifetime.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => warmup);
        Assert.Empty(Directory.GetFiles(directory.Path));
    }

    private sealed class TempCache : IDisposable
    {
        internal string Path { get; } = Directory.CreateTempSubdirectory("pookie-canvas-").FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }

    private sealed class ProbeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            send(request, token);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(respond(request));
    }
}
