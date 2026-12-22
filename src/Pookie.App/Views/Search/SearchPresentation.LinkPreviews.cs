using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class SearchPresentation
{
    private readonly Dictionary<string, Task<LibraryItem>> linkPreviewLoads = new(StringComparer.Ordinal);
    private WebSession? linkPreviewSession;

    private CancellationTokenSource? linkPreviewLifetime;

    internal void ClearLinkPreviews()
    {
        linkPreviewLifetime?.Cancel(); linkPreviewLifetime?.Dispose(); linkPreviewLifetime = null;
        linkPreviewLoads.Clear(); linkPreviewSession = null;
    }

    internal async Task<LibraryItem> ResolveLinkPreviewItemAsync(string url, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (linkPreviewLifetime == null || linkPreviewSession != Ui.Runtime.Api.Session)
        {
            ClearLinkPreviews(); linkPreviewSession = Ui.Runtime.Api.Session;
            linkPreviewLifetime = CancellationTokenSource.CreateLinkedTokenSource(Ui.Runtime.Lifetime.Token);
        }
        if (!linkPreviewLoads.TryGetValue(url, out var task))
        {
            while (linkPreviewLoads.Count >= 128) linkPreviewLoads.Remove(linkPreviewLoads.First().Key);
            task = Ui.ChatMusic().Cache.TryGetValue(url, out var cached) ? Task.FromResult(cached) : Ui.Runtime.Api.ResolveLinkAsync(url, linkPreviewLifetime.Token);
            linkPreviewLoads[url] = task;
        }
        try { return await task.WaitAsync(token); }
        catch
        {
            if ((task.IsFaulted || task.IsCanceled) && linkPreviewLoads.GetValueOrDefault(url) == task) linkPreviewLoads.Remove(url);
            throw;
        }
    }

    internal async Task<(LibraryItem Item, ImageSource? Cover)> LoadLinkPreviewAsync(string url, CancellationToken token)
    {
        var item = await ResolveLinkPreviewItemAsync(url, token);
        var cover = await Ui.Artwork.Loader.GetCollectionArtworkAsync(item).WaitAsync(token);
        return (item, cover);
    }
}
