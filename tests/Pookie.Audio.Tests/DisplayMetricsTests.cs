using Aprillz.MewUI;
using Pookie.App.Platform;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class DisplayMetricsTests
{
    [Fact]
    public void XwaylandOutputDoesNotChangeTheRenderTarget()
    {
        var metrics = new DisplayMetrics(new Size(1536, 795), 2, new(new(3072, 1728), new(1920, 1080)));
        Assert.Equal(3072, metrics.RenderWidth);
        Assert.Equal(1590, metrics.RenderHeight);
        Assert.Equal(new Size(1536, 864), metrics.DesktopDip);
        Assert.Equal(1.25, metrics.OutputScale);
    }

    [Theory]
    [InlineData(96)]
    [InlineData(110)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(168)]
    [InlineData(192)]
    public void ClientPixelRoundTripPreservesOddSizes(int dpi)
    {
        var scale = dpi / 96d;
        var metrics = new DisplayMetrics(new Size(1733 / scale, 947 / scale), scale, new(new(2560, 1440), new(2560, 1440)));
        Assert.Equal(1733, metrics.RenderWidth);
        Assert.Equal(947, metrics.RenderHeight);
        Assert.Equal(scale, metrics.OutputScale!.Value, 10);
    }

    [Fact]
    public void UnknownPhysicalModeIsNotInferredFromTheDesktop()
    {
        var metrics = new DisplayMetrics(new Size(980, 710), 1.5, new(new(2304, 1296), Size.Empty));
        Assert.Null(metrics.OutputScale);
        Assert.Contains("output_px=unknown", metrics.ToString());
    }
}
