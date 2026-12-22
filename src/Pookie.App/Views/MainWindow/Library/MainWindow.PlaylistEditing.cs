namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly PlaylistEditor playlistEditor;
    private readonly PlaylistEdits playlistEdits;

    private async Task OnPlaylistDeletedAsync(long playlistId)
    {
        likedPlaylistIds.Remove(playlistId); repostedPlaylistIds.Remove(playlistId);
        if (page.Value == Page.LibraryCollection && libraryState.Displayed?.Playlist?.Id == playlistId)
            await ShowLibrarySectionAsync(Page.LibraryPlaylists);
        navigation.RemoveInactive(route => route.Item?.Playlist?.Id == playlistId);
        RefreshHistoryButtons();
    }
}
