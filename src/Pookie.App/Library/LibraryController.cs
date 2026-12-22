using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Account-scoped library pages, pagination and coalesced requests on the UI dispatcher.</summary>
internal sealed class LibraryController(SoundCloudWebClient api, bool demo, CancellationToken token, TimeProvider clock)
{
    private readonly Dictionary<string, LibraryPage> pages = [];
    private readonly Dictionary<string, int> depths = [];
    private readonly Dictionary<string, Task<LibraryPage>> loads = [];
    private readonly Dictionary<string, DateTimeOffset> loadedAt = [];
    private readonly HashSet<string> stale = [];
    private readonly List<LibraryItem> recent = [];
    private long accountGeneration;

    internal IReadOnlyDictionary<string, LibraryPage> Pages => pages;
    internal IReadOnlyList<LibraryItem> Recent => recent;
    internal string[] StaleSources => stale.ToArray();
    internal long HistoryRevision { get; private set; }

    internal void Clear()
    {
        ++accountGeneration;
        ++HistoryRevision;
        pages.Clear();
        depths.Clear();
        loads.Clear();
        loadedAt.Clear();
        stale.Clear();
        recent.Clear();
    }

    internal void ClearRecent() => recent.Clear();

    internal void Played(SoundCloudTrack track)
    {
        var item = LibraryItem.FromTrack(track);
        recent.RemoveAll(previous => previous.Key == item.Key);
        recent.Insert(0, item);
        if (recent.Count > 30) recent.RemoveAt(30);
    }

    internal void HistoryRecorded()
    {
        ++HistoryRevision;
        foreach (var source in new[] { "history", "recent" })
        {
            loadedAt.Remove(source);
            loads.Remove(source);
        }
    }

    internal void Invalidate(string source)
    {
        stale.Add(source);
        loads.Remove(source);
        loadedAt.Remove(source);
    }

    internal void Store(string source, LibraryPage page)
    {
        pages[source] = page;
        loadedAt[source] = clock.GetUtcNow();
    }

    internal void AcceptHomePage(string source, LibraryPage page, long revision)
    {
        if (revision == HistoryRevision && !stale.Contains(source) && !loads.ContainsKey(source) &&
            depths.GetValueOrDefault(source, 1) == 1) Store(source, page);
    }

    internal void Expanded(string source, LibraryPage page)
    {
        pages[source] = page;
        depths[source] = depths.GetValueOrDefault(source, 1) + 1;
    }

    private bool Fresh(string source)
    {
        if (stale.Contains(source)) return false;
        if (demo || source is not ("recent" or "history" or "mixes")) return true;
        var seconds = source switch { "mixes" => 600, "recent" => 2, _ => 15 };
        return loadedAt.TryGetValue(source, out var at) && clock.GetUtcNow() - at < TimeSpan.FromSeconds(seconds);
    }

    internal async Task<LibraryPage> LoadAsync(string source, long? userId)
    {
        var session = api.Session;
        var owner = accountGeneration;
        while (true)
        {
            if (pages.TryGetValue(source, out var cached) && Fresh(source)) return cached;
            if (demo || userId == null) return new([], null);
            if (!loads.TryGetValue(source, out var request))
                loads[source] = request = ReadLibraryWindowAsync(source, userId.Value);
            try
            {
                var result = await request;
                if (token.IsCancellationRequested || api.Session != session || owner != accountGeneration) return result;
                // A write may have invalidated this page while its HTTP request was in flight.
                if (loads.GetValueOrDefault(source) != request) continue;
                stale.Remove(source);
                Store(source, result);
                return result;
            }
            finally
            {
                if (loads.GetValueOrDefault(source) == request) loads.Remove(source);
            }
        }
    }

    private async Task<LibraryPage> ReadLibraryWindowAsync(string source, long userId)
    {
        if (source == "mixes") return new(await api.GetPersonalMixesAsync(userId, token), null);
        var depth = stale.Contains(source) ? depths.GetValueOrDefault(source, 1) : 1;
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
        var items = pages.GetValueOrDefault(source)?.Items ?? [];
        return key switch {
            "playlists" => items.Where(item => !item.IsAlbum).ToArray(),
            "albums" => items.Where(item => item.IsAlbum).ToArray(),
            "recent" => demo ? recent.Concat(items).DistinctBy(item => item.Key).ToArray() : items,
            "history" => recent.Where(item => item.Track != null).Concat(items).DistinctBy(item => item.Key).ToArray(),
            _ => items };
    }
}
