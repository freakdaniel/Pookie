using Pookie.App;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ChatMediaLifetimeTests
{
    [Fact]
    public async Task AccountChangeReleasesOldWaitersAndStillDrainsCleanup()
    {
        using var lifetime = new ChatMediaLifetime(() => false);
        var old = lifetime.StartToken;
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observed = lifetime.Track(start.Task);
        lifetime.Retain(release.Task);
        lifetime.CancelStarts(renew: true);
        Assert.True(old.IsCancellationRequested);
        Assert.False(lifetime.StartToken.IsCancellationRequested);
        var drain = lifetime.DrainAsync();
        Assert.False(drain.IsCompleted);
        release.SetResult();
        await drain.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(observed.IsCompleted);
        start.SetResult();
        await observed;
    }

    [Fact]
    public void ClosingCannotRearmNativeStarts()
    {
        using var lifetime = new ChatMediaLifetime(() => true);
        lifetime.CancelStarts(renew: true);
        Assert.True(lifetime.StartToken.IsCancellationRequested);
    }

    [Fact]
    public async Task StartupErrorGoesToCallerAndDisposalErrorSurvivesUntilDrain()
    {
        using var lifetime = new ChatMediaLifetime(() => false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => lifetime.Track(Task.FromException(new InvalidOperationException())));
        await lifetime.DrainAsync();
        await Assert.ThrowsAsync<IOException>(() => lifetime.ReleaseAsync(new BrokenResource()));
        await Assert.ThrowsAsync<IOException>(lifetime.DrainAsync);
        await lifetime.DrainAsync();
    }

    private sealed class BrokenResource : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => throw new IOException("fixture");
    }
}
