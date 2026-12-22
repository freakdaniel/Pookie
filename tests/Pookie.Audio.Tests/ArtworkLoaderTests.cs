using System.Net;
using Pookie.App;
using Pookie.App.Storage;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ArtworkLoaderTests : IDisposable
{
    private const string Url = "https://i1.sndcdn.com/artworks-fixture-large.jpg";
    private sealed class Handler : HttpMessageHandler
    {
        internal readonly List<Uri> Requests = [];
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests.Add(request.RequestUri!);
            await Release.Task.WaitAsync(token);
            return new(HttpStatusCode.NotFound);
        }
    }

    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("pookie-artwork-");
    private readonly Handler handler = new();
    private readonly HttpClient http;
    private readonly ArtworkLoader images;
    private double scale = 1;

    public ArtworkLoaderTests()
    {
        http = new(handler);
        images = new(http, new(new AppDataPaths(root.FullName)), default, () => scale, () => false);
    }

    [Fact]
    public async Task ConcurrentCardsShareVariantAndFallbackAndCacheMissingImage()
    {
        var first = images.SharedArtworkAsync(Url);
        var second = images.SharedArtworkAsync(Url);
        handler.Release.SetResult();
        Assert.Null(await first);
        Assert.Null(await second);
        Assert.Null(await images.SharedArtworkAsync(Url));
        Assert.Equal(new[] { Url.Replace("-large", "-t500x500"), Url },
            handler.Requests.Select(request => request.AbsoluteUri));
        Assert.False(images.CanShowSkeleton(Url, failed: false));
    }

    [Fact]
    public async Task InvalidAndCancelledRequestsNeverReachTransport()
    {
        handler.Release.SetResult();
        Assert.Null(await images.FetchImageAsync("file:///example.jpg", default));
        Assert.Null(await images.FetchImageAsync("https://example.org/a.jpg", default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => images.FetchImageAsync(Url, new(true)));
        Assert.Empty(handler.Requests);
        Assert.True(images.CanShowSkeleton(Url, failed: false));
    }

    [Fact]
    public void SizeUsesCurrentScaleAndVariantsKeepQuery()
    {
        Assert.Equal(44, images.CompactArtworkSide(44));
        scale = 1.25;
        Assert.Equal(56, images.CompactArtworkSide(44.5));
        Assert.Equal(256, images.CompactArtworkSide(500));
        Assert.Equal("?a=b", ArtworkLoader.ToLargeArtworkUrl(Url + "?a=b")?.Query);
        Assert.Null(ArtworkLoader.ToLargeArtworkUrl("https://example.org/a-large.jpg"));
    }

    public void Dispose()
    {
        http.Dispose();
        root.Delete(true);
    }
}
