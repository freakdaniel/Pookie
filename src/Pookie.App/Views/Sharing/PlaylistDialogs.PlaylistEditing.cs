namespace Pookie.App;

internal sealed partial class PlaylistDialogs
{

    private async Task OnPlaylistDeletedAsync(long playlistId)
    {
        Ui.Social.LikedPlaylistIds.Remove(playlistId); Ui.Social.RepostedPlaylistIds.Remove(playlistId);
        if (Ui.Navigation.CurrentPage.Value == Page.LibraryCollection && Ui.LibraryView.State.Displayed?.Playlist?.Id == playlistId)
            await Ui.Library.ShowLibrarySectionAsync(Page.LibraryPlaylists);
        Ui.Navigation.History.RemoveInactive(route => route.Item?.Playlist?.Id == playlistId);
        Ui.Pages.RefreshHistoryButtons();
    }
}
