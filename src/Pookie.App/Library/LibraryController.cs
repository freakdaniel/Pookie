using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Account-scoped library pages, pagination and coalesced requests.</summary>
internal sealed class LibraryController(SoundCloudWebClient api, bool demo, TimeProvider clock, CancellationToken token)
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, LibraryPage> pages = [];
    private readonly Dictionary<string, int> depths = [];
    private readonly Dictionary<string, Lazy<Task<LibraryPage>>> loads = [];
    private readonly Dictionary<string, DateTimeOffset> loadedAt = [];
    private readonly HashSet<string> stale = [];
    private readonly List<LibraryItem> recent = [];
    private long accountGeneration, historyRevision;

    // Callers enumerate these collections after the lock is released.
    internal IReadOnlyDictionary<string, LibraryPage> Pages { get { lock (gate) return new Dictionary<string, LibraryPage>(pages); } }
    internal IReadOnlyList<LibraryItem> Recent { get { lock (gate) return recent.ToArray(); } }
    internal string[] StaleSources { get { lock (gate) return stale.ToArray(); } }
    internal long HistoryRevision { get { lock (gate) return historyRevision; } }

    internal void Clear()
    {
        lock (gate)
        {
            ++accountGeneration;
            ++historyRevision;
            pages.Clear();
            depths.Clear();
            loads.Clear();
            loadedAt.Clear();
            stale.Clear();
            recent.Clear();
        }
    }

    internal void ClearRecent() { lock (gate) recent.Clear(); }

    internal void Played(SoundCloudTrack track)
    {
        var item = LibraryItem.FromTrack(track);
        lock (gate)
        {
            recent.RemoveAll(previous => previous.Key == item.Key);
            recent.Insert(0, item);
            if (recent.Count > 30) recent.RemoveAt(30);
        }
    }

    internal void HistoryRecorded()
    {
        lock (gate)
        {
            ++historyRevision;
            foreach (var source in new[] { "history", "recent" })
            {
                loadedAt.Remove(source);
                loads.Remove(source);
            }
        }
    }

    internal void Invalidate(string source)
    {
        lock (gate)
        {
            stale.Add(source);
            loads.Remove(source);
            loadedAt.Remove(source);
        }
    }

    internal void Store(string source, LibraryPage page)
    {
        lock (gate) StorePage(source, page);
    }

    private void StorePage(string source, LibraryPage page)
    {
        pages[source] = page;
        loadedAt[source] = clock.GetUtcNow();
    }

    internal void AcceptHomePage(string source, LibraryPage page, long revision)
    {
        lock (gate)
        {
            if (revision == historyRevision && !stale.Contains(source) && !loads.ContainsKey(source) &&
                depths.GetValueOrDefault(source, 1) == 1) StorePage(source, page);
        }
    }

    internal void Expanded(string source, LibraryPage page)
    {
        lock (gate)
        {
            pages[source] = page;
            depths[source] = depths.GetValueOrDefault(source, 1) + 1;
        }
    }

    private bool Fresh(string source)
    {
        if (stale.Contains(source)) return false;
        if (demo || source is not ("recent" or "history" or "mixes")) return true;
        var seconds = source switch { "mixes" => 600, "recent" => 2, _ => 15 };
        return loadedAt.TryGetValue(source, out var at) && clock.GetUtcNow() - at < TimeSpan.FromSeconds(seconds);
    }

    internal Task<LibraryPage> LoadAsync(string source, long? userId)
    {
        Lazy<Task<LibraryPage>> load;
        lock (gate)
        {
            if (pages.TryGetValue(source, out var cached) && Fresh(source)) return Task.FromResult(cached);
            if (demo || userId == null) return Task.FromResult(new LibraryPage([], null));
            load = GetOrCreateLoad(source, userId.Value);
        }
        return load.Value;
    }

    // Register the whole operation under the lock, but start the HTTP read outside it.
    private Lazy<Task<LibraryPage>> GetOrCreateLoad(string source, long userId)
    {
        if (loads.TryGetValue(source, out var request)) return request;
        var session = api.Session;
        var owner = accountGeneration;
        var depth = stale.Contains(source) ? depths.GetValueOrDefault(source, 1) : 1;
        request = new(ReadAndStoreAsync);
        loads[source] = request;
        return request;

        async Task<LibraryPage> ReadAndStoreAsync()
        {
            LibraryPage result;
            try { result = await ReadLibraryWindowAsync(source, userId, depth); }
            catch
            {
                lock (gate)
                {
                    if (loads.GetValueOrDefault(source) == request) loads.Remove(source);
                }
                throw;
            }

            Lazy<Task<LibraryPage>> replacement;
            lock (gate)
            {
                var current = loads.GetValueOrDefault(source) == request;
                if (current) loads.Remove(source);
                if (token.IsCancellationRequested || api.Session != session || owner != accountGeneration) return result;
                if (current)
                {
                    stale.Remove(source);
                    StorePage(source, result);
                    return result;
                }

                // A write invalidated this request. Join the new load or use its completed result.
                if (pages.TryGetValue(source, out var cached) && Fresh(source)) return cached;
                replacement = GetOrCreateLoad(source, userId);
            }
            return await replacement.Value;
        }
    }

    private async Task<LibraryPage> ReadLibraryWindowAsync(string source, long userId, int depth)
    {
        if (source == "mixes") return new(await api.GetPersonalMixesAsync(userId, token), null);
        var session = api.Session;
        var page = await api.GetLibraryAsync(source, userId, token);
        if (depth <= 1 || page.NextHref == null) return page;
        var items = page.Items.ToList();
        var cursors = new HashSet<string>();
        for (int i = 1; i < depth && page.NextHref is { } next && api.Session == session; i++)
        {
            if (!cursors.Add(next)) { page = page with { NextHref = null }; break; }
            page = await api.GetLibraryNextAsync(next, token);
            items.AddRange(page.Items);
        }
        return page with { Items = items.DistinctBy(item => item.Key).ToArray() };
    }

    internal LibraryItem[] Items(string key)
    {
        var source = key is "playlists" or "albums" ? "collections" : key;
        LibraryItem[] items;
        LibraryItem[] local;
        lock (gate)
        {
            items = pages.GetValueOrDefault(source)?.Items ?? [];
            local = key == "history" || (key == "recent" && demo) ? recent.ToArray() : [];
        }
        return key switch {
            "playlists" => items.Where(item => !item.IsAlbum).ToArray(),
            "albums" => items.Where(item => item.IsAlbum).ToArray(),
            "recent" => demo ? local.Concat(items).DistinctBy(item => item.Key).ToArray() : items,
            "history" => local.Where(item => item.Track != null).Concat(items).DistinctBy(item => item.Key).ToArray(),
            _ => items };
    }
}
