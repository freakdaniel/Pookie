using Pookie.SoundCloud;

namespace Pookie.App.Messages;

/// <summary>Shares a single polling schedule across timer ticks, activation and manual inbox loads.</summary>
internal sealed class ChatPollingService(TimeProvider clock) : IDisposable
{
    private CancellationTokenSource? reads;
    private DateTimeOffset next;

    internal static bool Allowed(bool background, bool activeInbox) => background || activeInbox;
    internal bool Due => clock.GetUtcNow() >= next;
    internal void ResetDeadline() => next = default;
    internal void Started(bool activeInbox) => next = clock.GetUtcNow().AddSeconds(activeInbox ? 2 : 15);
    internal void Failed(Exception error) =>
        next = clock.GetUtcNow().AddSeconds(error is SoundCloudException { StatusCode: 429 } ? 60 : 15);

    internal CancellationToken Token(CancellationToken account) =>
        (reads ??= CancellationTokenSource.CreateLinkedTokenSource(account)).Token;

    internal void Cancel()
    {
        var previous = reads;
        reads = null;
        if (previous == null) return;
        try { previous.Cancel(); }
        finally { previous.Dispose(); }
    }

    /// <summary>Cancels pending inbox and thread reads.</summary>
    public void Dispose() => Cancel();
}
