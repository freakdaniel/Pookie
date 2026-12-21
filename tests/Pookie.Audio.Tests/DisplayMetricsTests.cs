using Aprillz.MewUI;
using Pookie.App.Platform;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class DisplayMetricsTests
{
    [Theory]
    [InlineData(7000, 2000, 1)] // center below the shorter screen
    [InlineData(7000, 2303, 1)] // one visible pixel row
    [InlineData(7000, 2304, -1)] // completely offscreen
    [InlineData(3000, 2800, 0)]
    [InlineData(6000, 2100, 0)] // more visible area on the taller screen
    [InlineData(6000, 100, 1)]
    [InlineData(-2500, 100, 0)]
    public void LinuxUsesVisibleWindowAreaAcrossUnequalMonitors(int x, int y, int expected)
    {
        Rect[] outputs = [new(0, 0, 6880, 2880), new(6880, 0, 4096, 2304)];
        Assert.Equal(expected, LinuxDisplay.VisibleMonitor(new Rect(x, y, 2560, 1680), outputs));
    }

    [Theory]
    [InlineData(154.9996185, 155)]
    [InlineData(165.0012817, 165)]
    [InlineData(59.94, 60)]
    [InlineData(double.NaN, 0)]
    [InlineData(double.PositiveInfinity, 0)]
    [InlineData(0, 0)]
    public void PhysicalRefreshUsesRoundedModeOrBackendFallback(double hz, int expected)
    {
        Assert.Equal(expected, MonitorPixels.ModeRefreshHz(hz));
    }

    [Fact]
    public void ChangingOnlyTheOutputRateUpdatesDisplayMetrics()
    {
        var first = new DisplayMetrics(new Size(1280, 840), 2, new(new(6880, 2880), new(3440, 1440), 155));
        var second = first with { Monitor = first.Monitor with { RefreshHz = 165 } };
        Assert.NotEqual(first, second);
        Assert.Contains("refresh_hz=165", second.ToString());
        Assert.Equal(first.RenderWidth, second.RenderWidth);
    }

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
