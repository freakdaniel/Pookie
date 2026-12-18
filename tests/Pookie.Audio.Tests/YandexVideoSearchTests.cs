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

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(respond(request));
    }
}
