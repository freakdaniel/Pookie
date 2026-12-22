using Pookie.App.Storage;
using Pookie.App.Messages;

namespace Pookie.App;

/// <summary>Tracks native startups and cleanup across viewer, recorder and account changes.</summary>
internal sealed class ChatMediaLifetime(Func<bool> closing) : IDisposable
{
    private readonly AsyncCleanup cleanup = new();
    private CancellationTokenSource? starts = new();
    internal CancellationToken StartToken => starts?.Token ?? new CancellationToken(true);
    internal Task DrainAsync() => cleanup.DrainAsync();

    internal Func<byte[], bool, Task<ChatVideoSession>> SessionFactory = (bytes, silent) => ChatVideoSession.StartAsync(bytes, silent);

    internal Task Track(Task operation)
    {
        // The operation's UI caller handles startup/cancellation failures; its
        // lifetime is retained so shutdown can wait for any stale-session cleanup.
        var token = closing() ? new CancellationToken(true) : StartToken;
        cleanup.Add(operation.WaitAsync(token), propagateFailure: false);
        return operation;
    }

    internal void Retain(Task operation) => cleanup.Add(operation);

    internal Task ReleaseAsync(IAsyncDisposable resource)
    {
        Task release;
        try { release = resource.DisposeAsync().AsTask(); }
        catch (Exception error) { release = Task.FromException(error); }
        Retain(release);
        return release;
    }

    internal void CancelStarts(bool renew)
    {
        if (starts == null) return;
        starts.Cancel();
        if (renew && !closing())
        {
            starts.Dispose(); starts = new();
        }
    }

    internal AsyncResourceStartup<ChatVideoSession> Start(byte[] bytes, bool silent = false)
    {
        var startup = new AsyncResourceStartup<ChatVideoSession>(() => SessionFactory(bytes, silent), StartToken);
        Retain(startup.Completion);
        return startup;
    }

    /// <summary>Releases the final account cancellation source after shutdown.</summary>
    public void Dispose()
    {
        starts?.Dispose();
        starts = null;
    }
}
