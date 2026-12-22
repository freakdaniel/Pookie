using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class SearchPresentation
{
    private CancellationTokenSource? searchLinkLoading;

    internal Task<LibraryItem>? SearchLinkTask { get; private set; }

    private string? searchLinkUrl;
    private WebSession? searchLinkSession;

    internal void ClearSearchLink()
    {
        searchLinkLoading?.Cancel(); searchLinkLoading?.Dispose(); searchLinkLoading = null;
        SearchLinkTask = null; searchLinkUrl = null; searchLinkSession = null;
        Ui.ShellControls.TopSearchBar.ShowLink(null);
    }

    private Task<LibraryItem> GetSearchLinkAsync(string url)
    {
        if (searchLinkUrl == url && searchLinkSession == Ui.Runtime.Api.Session && SearchLinkTask is { IsCanceled: false, IsFaulted: false })
            return SearchLinkTask;
        ClearSearchLink();
        searchLinkUrl = url; searchLinkSession = Ui.Runtime.Api.Session;
        searchLinkLoading = CancellationTokenSource.CreateLinkedTokenSource(Ui.Runtime.Lifetime.Token);
        return SearchLinkTask = ResolveSearchLinkAsync(url, searchLinkLoading.Token);
    }

    private async Task<LibraryItem> ResolveSearchLinkAsync(string url, CancellationToken token)
    {
        // Debounce typed URLs; a paste is represented as a chip before the next frame.
        await Task.Delay(200, token);
        return await ResolveLinkPreviewItemAsync(url, token);
    }

    internal void RefreshSearchLinkPreview()
    {
        var url = Ui.SearchState.Query.Value.Trim();
        if (!Ui.ShellControls.Searching.Value || !Ui.Identity.CanUseWorkspace || Ui.Runtime.Demo || !SoundCloudWebClient.IsSoundCloudUrl(url))
        { ClearSearchLink(); return; }
        var task = GetSearchLinkAsync(url); var session = Ui.Runtime.Api.Session;
        var token = searchLinkLoading!.Token;
        Ui.ShellControls.TopSearchBar.ShowLink(LinkPreviewData.Pending(url));
        Ui.Runtime.Run(async () =>
        {
            bool Current() => !Ui.Runtime.IsDisposed && Ui.ShellControls.Searching.Value && SearchLinkTask == task && Ui.Runtime.Api.Session == session && Ui.SearchState.Query.Value.Trim() == url;
            try
            {
                await task;
                if (!Current()) return;
                var (item, cover) = await LoadLinkPreviewAsync(url, token);
                if (!Current()) return;
                Ui.ShellControls.TopSearchBar.ShowLink(new(url, item.Title, cover));
            }
            catch (OperationCanceledException) { return; }
            catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException)
            {
                if (Current()) Ui.ShellControls.TopSearchBar.ShowMissingLink(url);
                Pookie.Logging.AppLog.For("Pookie.Search").Debug(error, "Не удалось распознать ссылку поиска");
            }
        });
    }

    private async Task OpenSearchLinkAsync(string url)
    {
        var generation = Ui.Navigation.NavigationGeneration; var session = Ui.Runtime.Api.Session;
        var token = Ui.Navigation.History.Token;
        LibraryItem item;
        try { item = await GetSearchLinkAsync(url).WaitAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        if (Ui.Runtime.IsDisposed || generation != Ui.Navigation.NavigationGeneration || Ui.Runtime.Api.Session != session || Ui.SearchState.Query.Value.Trim() != url) return;
        await Ui.Library.OpenLibraryCardAsync(item);
    }
}
