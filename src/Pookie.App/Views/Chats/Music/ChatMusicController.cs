using Pookie.Localization;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed record ChatMusicBindings(
    Func<bool> CanAttach, Action PreparePicker, Action<string> InsertLink,
    Func<bool> AtBottom, Action RenderInbox);

/// <summary>Shares music metadata and playback across chat messages, the inbox and the info panel.</summary>
internal sealed partial class ChatMusicController(
    ChatPageContext app, ChatDataController Data, ChatPagePlayback audio,
    ChatPageLibrary catalog, ChatPageViews views, ChatMusicBindings ui) : IDisposable
{
    private readonly Dictionary<string, LibraryItem> cache = [];
    internal IReadOnlyDictionary<string, LibraryItem> Cache => cache;
    private readonly ChatMusicRequests requests = new();

    internal void ClearCache()
    {
        cache.Clear();
        requests.Clear();
    }

    internal InboxContent Preview(string body)
    {
        if (ChatMusicLink.Find(body) is not { Length: > 0 } links) return new(ChatPresentation.MessagePreview(body));
        var title = ChatPresentation.Preview(ChatMusicLink.Caption(body, links));
        foreach (var (start, link) in ChatMusicLink.Occurrences(title, links).Reverse())
            if (Cache.TryGetValue(link, out var item)) title = title.Remove(start, link.Length).Insert(start, item.Title);
        var text = title.Length > 0 ? title : Cache.GetValueOrDefault(links[0])?.Title ?? UiText.Get("share.item.trackOrPlaylist");
        QueueSummary(links[0]);
        return new(text, title.Length == 0, Glyph: "music-notes");
    }

    internal async Task OpenUrlAsync(string url)
    {
        var account = Data.AccountId;
        var item = await catalog.Resolve(url, Data.ReadToken());
        if (app.Disposed() || account != Data.AccountId) return;
        if (item.Track is { } track) await catalog.OpenTrack(track); else await catalog.OpenItem(item);
    }

    internal void Remember(string url, LibraryItem item)
    {
        cache[url] = item;
        while (cache.Count > 64) cache.Remove(cache.First().Key);
    }

    private void QueueSummary(string url)
    {
        if (Cache.ContainsKey(url) || !requests.TryScheduleSummary(url)) return;
        var account = Data.AccountId;
        app.Run(async () =>
        {
            try
            {
                await ResolveAsync(url);
                if (!app.Disposed() && account == Data.AccountId) ui.RenderInbox();
            }
            catch { } // The inbox can still show the original link.
        });
    }

    internal Task<LibraryItem> ResolveAsync(string url)
    {
        if (Cache.TryGetValue(url, out var cached)) return Task.FromResult(cached);
        var account = Data.AccountId;
        return requests.ResolveAsync(url, async token =>
        {
            var item = await app.Api.ResolveChatMusicAsync(url, token);
            if (!app.Disposed() && account == Data.AccountId) Remember(url, item);
            return item;
        }, Data.AccountLifetime!.Token);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        ClosePicker();
        ClearCache();
    }
}
