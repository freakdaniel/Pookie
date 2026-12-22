using Pookie.App.Hosting;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ApplicationLifetimeTests
{
    [Fact]
    public void ShutdownCancelsWorkersBetweenWindowAndServiceReleaseExactlyOnce()
    {
        var lifetime = new ApplicationLifetime(isolated: true);
        try
        {
            var steps = new List<string>();
            using var registration = lifetime.Cancellation.Token.Register(() => steps.Add("cancel"));
            lifetime.Stop(() => steps.Add("window"), () => steps.Add("services"));
            lifetime.Stop(() => steps.Add("again"), () => steps.Add("again"));

            Assert.True(lifetime.Stopped);
            Assert.Equal(new[] { "window", "cancel", "services" }, steps);
        }
        finally { lifetime.CleanupIsolatedData(); }
        Assert.False(Directory.Exists(lifetime.Paths.Root));
    }

    [Fact]
    public async Task DrainWaitsForEveryWriterAndReleasesNativeResourcesOnceEvenOnFailure()
    {
        var lifetime = new ApplicationLifetime(isolated: true);
        var writer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var releases = 0;
            var file = Path.Combine(lifetime.Paths.Cache, "demo.wav");
            File.WriteAllBytes(file, [1]);
            lifetime.TrackDemoFile(file);

            var shutdown = lifetime.FinishAsync(() => ++releases, () => throw new IOException(), () => writer.Task);
            Assert.Same(shutdown, lifetime.FinishAsync(() => ++releases));
            Assert.False(shutdown.IsCompleted);
            Assert.True(File.Exists(file));
            Assert.Equal(0, releases);

            writer.SetResult();
            await Assert.ThrowsAsync<IOException>(() => shutdown);
            Assert.Equal(1, releases);
            Assert.False(File.Exists(file));
        }
        finally
        {
            writer.TrySetResult();
            lifetime.CleanupIsolatedData();
        }
    }

    [Fact]
    public async Task FailedSaveStillCompletesTheCloseDeferral()
    {
        var completions = 0;
        await Assert.ThrowsAsync<IOException>(() =>
            ApplicationLifetime.DeferCloseAsync(() => Task.FromException(new IOException()), () => ++completions));
        Assert.Equal(1, completions);
    }
}
