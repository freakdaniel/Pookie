using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Coalesces lookups from the inbox, message rows and profile on the UI thread.</summary>
internal sealed class ChatMusicRequests
{
    private readonly Dictionary<string, Task<LibraryItem>> pending = [];
    private readonly HashSet<string> attempted = [];
    private readonly SemaphoreSlim slots = new(2, 2);

    internal void Clear()
    {
        pending.Clear();
        attempted.Clear();
    }

    internal bool TryScheduleSummary(string url)
    {
        if (!attempted.Add(url)) return false;
        while (attempted.Count > 128) attempted.Remove(attempted.First());
        return true;
    }

    internal async Task<LibraryItem> ResolveAsync(string url, Func<CancellationToken, Task<LibraryItem>> fetch,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (pending.TryGetValue(url, out var running)) return await running.WaitAsync(token);
        var task = FetchAsync(fetch, token);
        pending[url] = task;
        try { return await task; }
        finally
        {
            // A new account may already be loading the same URL.
            if (pending.GetValueOrDefault(url) == task) pending.Remove(url);
        }
    }

    private async Task<LibraryItem> FetchAsync(Func<CancellationToken, Task<LibraryItem>> fetch, CancellationToken token)
    {
        await slots.WaitAsync(token);
        try { return await fetch(token); }
        finally { slots.Release(); }
    }
}
