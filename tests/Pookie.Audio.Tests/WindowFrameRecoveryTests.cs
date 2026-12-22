using System.Runtime.CompilerServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Pookie.App;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class WindowFrameRecoveryTests
{
    [Theory]
    [InlineData(0x0018, 1, true)]
    [InlineData(0x0018, 0, false)]
    [InlineData(0x007E, 0, true)]
    [InlineData(0x0218, 7, true)]
    [InlineData(0x0218, 18, true)]
    [InlineData(0x0218, 4, false)]
    [InlineData(0x0003, 0, false)]
    [InlineData(0x000F, 0, false)]
    public void RepaintOnShowDisplayChangeOrResumeOnly(int message, int parameter, bool expected) =>
        Assert.Equal(expected, WindowFrameRecovery.NeedsRepaint((uint)message, parameter));

    [Fact]
    public void RepaintWaitsForTheOuterFrameAndIsConsumedOnce()
    {
        using var window = new Window();
        using var recovery = new WindowFrameRecovery(window, null, TimeProvider.System);
        var target = new object();
        PreservingTarget(window) = target;
        WindowPresentation.PresentedFrameLost(window) = false;
        WindowPresentation.IsRendering(window) = true;
        recovery.RequestRepaint();
        recovery.RequestRepaint();
        recovery.BeforeRender();
        Assert.Same(target, PreservingTarget(window));
        Assert.False(WindowPresentation.PresentedFrameLost(window));

        WindowPresentation.IsRendering(window) = false;
        recovery.BeforeRender();
        Assert.Null(PreservingTarget(window));
        Assert.True(WindowPresentation.PresentedFrameLost(window));

        PreservingTarget(window) = target;
        WindowPresentation.PresentedFrameLost(window) = false;
        recovery.BeforeRender();
        Assert.Same(target, PreservingTarget(window));
        Assert.False(WindowPresentation.PresentedFrameLost(window));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CoveredWindowRebuildsOnceAfterHalfAnHour(bool activated)
    {
        using var window = new Window();
        var clock = new Clock();
        using var recovery = new WindowFrameRecovery(window, null, clock);
        SceneReady(window) = true;
        recovery.Deactivated();
        clock.Advance(TimeSpan.FromSeconds(30));
        recovery.ObserveExposure();
        recovery.BeforeRender();
        Assert.True(SceneReady(window));

        clock.Advance(TimeSpan.FromMinutes(30));
        if (activated) recovery.RequestRepaint();
        else recovery.ObserveExposure();
        recovery.BeforeRender();
        Assert.False(SceneReady(window));

        SceneReady(window) = true;
        WindowPresentation.PresentedFrameLost(window) = false;
        recovery.ObserveExposure();
        recovery.BeforeRender();
        Assert.True(SceneReady(window));
        Assert.False(WindowPresentation.PresentedFrameLost(window));
    }

    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        internal void Advance(TimeSpan duration) => ticks += duration.Ticks;
    }

    [Fact]
    public void DeviceLossSurvivesActivationAndUnsubscribesAtClose()
    {
        using var window = new Window();
        var gpu = new Device();
        using var recovery = new WindowFrameRecovery(window, gpu, TimeProvider.System);
        WindowPresentation.PresentedFrameLost(window) = false;
        gpu.Notify(GpuInteropInvalidationReason.ExternalResourceMismatch);
        recovery.BeforeRender();
        Assert.False(WindowPresentation.PresentedFrameLost(window));

        gpu.Notify(GpuInteropInvalidationReason.DeviceLost);
        recovery.RequestRepaint();
        SceneReady(window) = true;
        recovery.BeforeRender();
        Assert.False(SceneReady(window));
        Assert.True(WindowPresentation.PresentedFrameLost(window));

        recovery.Dispose();
        WindowPresentation.PresentedFrameLost(window) = false;
        gpu.Notify(GpuInteropInvalidationReason.DeviceLost);
        recovery.BeforeRender();
        Assert.False(WindowPresentation.PresentedFrameLost(window));
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_preservingTarget")]
    private static extern ref object? PreservingTarget(Window owner);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_retainedSceneReady")]
    private static extern ref bool SceneReady(Window owner);

    private sealed class Device : IGpuInteropInvalidationSource
    {
        public event EventHandler<GpuInteropInvalidatedEventArgs>? GpuInteropInvalidated;
        internal void Notify(GpuInteropInvalidationReason reason) => GpuInteropInvalidated?.Invoke(this, new(reason));
    }
}
