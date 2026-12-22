using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Loads each shelf in order and rejects stale completions after account and refresh changes.</summary>
internal sealed class LibraryOverview(LibraryController library, SoundCloudWebClient api, bool demo,
    Func<long?> account, Func<IEnumerable<LibraryItem>, Task> prepare, Action refresh,
    Action<string, string> setMessage, Func<Exception, string> friendlyError, CancellationToken token)
{
    private static readonly string[] Sources = ["mixes", "recent", "collections", "stations", "following"];
    internal readonly Dictionary<string, string> Errors = [];
    private long generation;
    internal readonly HashSet<string> Pending = [];
    internal readonly HashSet<string> Ready = [];
    internal bool Deferred;

    internal void Clear()
    {
        ++generation;
        Errors.Clear();
        Pending.Clear();
        Ready.Clear();
    }

    internal async Task<LibraryPage> LoadAsync(string source)
    {
        var session = api.Session;
        var result = await library.LoadAsync(source, account());
        if (!token.IsCancellationRequested && !demo && session == api.Session && account() != null)
        {
            Errors.Remove(source);
            if (source == "collections") { Errors.Remove("playlists"); Errors.Remove("albums"); }
        }
        return result;
    }

    internal async Task RefreshAsync()
    {
        var revision = ++generation;
        var session = api.Session;
        bool Current() => !token.IsCancellationRequested && revision == generation && api.Session == session;
        Pending.UnionWith(Sources);
        refresh();
        try
        {
            foreach (var source in Sources)
            {
                if (!Current()) return;
                try
                {
                    var result = await LoadAsync(source);
                    if (!Current()) return;
                    if (source == "collections")
                        await Task.WhenAll(prepare(result.Items.Where(item => !item.IsAlbum)),
                            prepare(result.Items.Where(item => item.IsAlbum)));
                    else await prepare(result.Items);
                }
                catch (OperationCanceledException) { return; }
                catch (SoundCloudException error)
                {
                    if (!Current()) return;
                    SetOverviewStatus(source, error.Message);
                    // A protection block must not trigger a chain of further requests.
                    if (error.StatusCode is 401 or 403 or 429 || error.RequiresBrowserVerification) return;
                    continue;
                }
                catch (Exception error) when (error is System.Text.Json.JsonException or InvalidOperationException or HttpRequestException)
                { if (!Current()) return; SetOverviewStatus(source, friendlyError(error)); continue; }
                if (!Current()) return;
                Ready.Add(source);
                Pending.Remove(source);
                refresh();
            }
        }
        finally { if (Current()) { Pending.Clear(); refresh(); } }
    }

    private void SetOverviewStatus(string source, string message)
    {
        Pending.Remove(source);
        foreach (var key in source == "collections" ? new[] { "playlists", "albums" } : new[] { source })
        {
            Errors[key] = message;
            setMessage(key, message);
        }
        refresh();
    }
}
