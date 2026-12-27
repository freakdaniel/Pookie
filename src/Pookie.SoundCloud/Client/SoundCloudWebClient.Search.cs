using Pookie.Localization;
namespace Pookie.SoundCloud;

public sealed partial class SoundCloudWebClient
{
    /// <summary>Searches the specified section and returns matching library items</summary>
    /// <param name="query">Search terms entered by the listener</param>
    /// <param name="section">Requested result category</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>First page of results in the requested category</returns>
    /// <exception cref="ArgumentOutOfRangeException">The requested section is unsupported</exception>
    public async Task<LibraryPage> SearchResultsAsync(string query, SearchSection section = SearchSection.All,
        CancellationToken cancellationToken = default)
    {
        var path = section switch
        {
            SearchSection.All => "search", SearchSection.Tracks => "search/tracks",
            SearchSection.People => "search/users", SearchSection.Albums => "search/albums",
            SearchSection.Playlists => "search/playlists_without_albums", _ => throw new ArgumentOutOfRangeException(nameof(section))
        };
        using var document = await GetJsonAsync(Api(path + "?q=" + Uri.EscapeDataString(query.Trim()) +
            "&limit=30&linked_partitioning=1"), cancellationToken).ConfigureAwait(false);
        return await WithTiersAsync(LibraryData.Parse(document.RootElement), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Follows the next page link of a sectioned search</summary>
    /// <param name="url">Address of the resource to load</param>
    /// <param name="cancellationToken">Signals cancellation of the operation</param>
    /// <returns>Next page of matching entries</returns>
    /// <exception cref="SoundCloudException">The continuation link is invalid</exception>
    public async Task<LibraryPage> GetSearchNextAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!BrowserRequestCommand.IsReadUrl(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.AbsolutePath is not ("/search" or "/search/tracks" or "/search/users" or "/search/albums" or "/search/playlists" or "/search/playlists_without_albums"))
            throw new SoundCloudException(UiText.Get("search.nextPage.invalidUrl"));
        using var document = await GetJsonAsync(uri, cancellationToken).ConfigureAwait(false);
        return await WithTiersAsync(LibraryData.Parse(document.RootElement), cancellationToken).ConfigureAwait(false);
    }
}
