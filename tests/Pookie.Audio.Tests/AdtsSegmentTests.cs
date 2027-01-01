using System.Text;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class AdtsSegmentTests
{
    // Two AAC-LC frames from seeded pink noise, 44.1 kHz stereo. Both the first frame
    // and the pair fail automatic probing in SoundFlow.Codecs.FFMpeg 1.4.0.
    private static readonly byte[] Noise = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Media", "short-noise.aac"));

    [Fact]
    public void OnlyCompleteShortAdtsSegmentsGetProbePadding()
    {
        Assert.Equal(new AdtsSegment(44100, 1), AdtsSegment.Inspect(Noise.AsSpan(0, 250)));
        Assert.Equal(new AdtsSegment(44100, 2), AdtsSegment.Inspect(Noise));
        Assert.Equal(new AdtsSegment(44100, 0), AdtsSegment.Inspect([.. Noise, .. Noise]));
        Assert.Equal(default, AdtsSegment.Inspect(Noise.AsSpan(0, Noise.Length - 1)));
        Assert.Equal(default, AdtsSegment.Inspect([0xff, 0xf1, 0x50, 0x80, 0, 0, 0]));
        Assert.Equal(default, AdtsSegment.Inspect([0xff, 0xfb, 0x90, 0x64, 0, 0, 0]));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(1, 512)]
    [InlineData(2, 1536)]
    public async Task HlsShortTailPlaysExactlyOnceIncludingWhenSeekingIntoIt(int frames, int seekSamples)
    {
        var tail = frames == 1 ? Noise[..250] : Noise;
        using var http = new HttpClient(new Media(tail));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var offset = seekSamples == 0 ? 0 : (4096 + seekSamples + .25) / 44100d;
        using var provider = new StreamingProvider(http, new("https://media.test/list", AudioTransport.Hls),
            offset, _ => true, timeout.Token);
        var format = await provider.Ready.WaitAsync(timeout.Token);
        await provider.Completion.WaitAsync(timeout.Token);
        Assert.Null(provider.Error);
        Assert.Equal(44100, format.SampleRate);
        Assert.Equal(2, format.Channels);
        var buffer = new float[8192];
        while (provider.ReadBytes(buffer) > 0) { }
        Assert.Equal((4096 + frames * 1024) * 2, provider.Position);
        Assert.True(provider.Ended);
    }

    private sealed class Media(byte[] tail) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            byte[] data = request.RequestUri!.AbsolutePath switch
            {
                "/list" => Encoding.UTF8.GetBytes("#EXTM3U\n#EXTINF:0.09287981859410431,\nfirst\n#EXTINF:0.04644,\nlast\n#EXT-X-ENDLIST"),
                "/first" => [.. Noise, .. Noise],
                "/last" => tail,
                _ => throw new InvalidOperationException()
            };
            return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(data) });
        }
    }
}
