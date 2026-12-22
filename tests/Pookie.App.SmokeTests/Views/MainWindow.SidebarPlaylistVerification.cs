using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifySidebarPlaylistInteractionsAsync(SoundCloudUser user)
    {
        async Task<ProfilePresentation.SidebarPlaylistRow> ShowRow()
        {
            await _profiles.OpenUserProfileAsync(user);
            _shellControls.ShellScroll.SetScrollOffsets(0, 400);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _profiles.UserSidebarPlaylists.Count == 1 &&
                _profiles.UserSidebarPlaylists[0].Root.ActualWidth > 150 && _profiles.UserSidebarPlaylists[0].Cover.Source != null);
            return _profiles.UserSidebarPlaylists[0];
        }
        var row = await ShowRow();
        MoveActionPointer(new(2, 2));
        await WaitForLikedLayoutAsync(() => row.Overlay.Opacity < .001);
        MoveActionPointer(SettingsCenter(row.Cover));
        await WaitForLikedLayoutAsync(() => row.Overlay.Opacity > .999 && row.HoverFill.Strength > .999);
        if (row.HoverFill.CornerRadius != _profiles.UserSidebarRows[0].HoverFill.CornerRadius ||
            row.Cover.ActualWidth != _profiles.UserSidebarRows[0].Cover.ActualWidth || row.Overlay.Bounds != row.Cover.Bounds)
            throw new InvalidOperationException("Compact playlist diverged from track highlight/artwork geometry.");
        CaptureUiPreview("sidebar-playlist-hover");
        var titleColor = row.Title.Foreground; var authorColor = row.Author.Foreground;
        MoveActionPointer(SettingsCenter(row.Title));
        await WaitForLikedLayoutAsync(() => row.Title.Foreground != titleColor);
        MoveActionPointer(SettingsCenter(row.Author));
        await WaitForLikedLayoutAsync(() => row.Title.Foreground == titleColor && row.Author.Foreground != authorColor);
        var originalPlayer = _playbackState.AudioPlayer;
        try
        {
            _playbackState.AudioPlayer = null;
            var generation = _navigation.NavigationGeneration;
            RouteWaveformClick(SettingsCenter(row.Overlay.PlaybackButton!));
            await WaitForLikedLayoutAsync(() => _queue.State.Context?.Key == row.Item.Key);
            if (_navigation.NavigationGeneration != generation || _navigation.CurrentPage.Value != Page.UserProfile || _queue.State.Snapshot.Source.Count != 19)
                throw new InvalidOperationException("Compact playlist Play navigated or queued only a preview.");
            _playbackState.CurrentTrack = _queue.State.Current!.Track; _playbackState.IsPlaying.Value = true; _likes.RefreshLikedPlayback();
            MoveActionPointer(new(2, 2));
            await WaitForLikedLayoutAsync(() => row.Overlay.Opacity > .999 && row.Overlay.ShowsPause);
            _playbackState.IsPlaying.Value = false; _likes.RefreshLikedPlayback();
            if (row.Overlay.ShowsPause) throw new InvalidOperationException("Compact playlist retained pause after playback paused.");
            _queue.State.Clear(); _playbackState.CurrentTrack = null; _likes.RefreshLikedPlayback();
            await WaitForLikedLayoutAsync(() => row.Overlay.Opacity < .001);
        }
        finally { _playbackState.AudioPlayer = originalPlayer; }
        RouteWaveformClick(SettingsCenter(row.Title));
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.LibraryCollection && _libraryView.State.Displayed?.Playlist?.Id == row.Item.Playlist!.Id);
        row = await ShowRow();
        RouteWaveformClick(SettingsCenter(row.Author));
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.UserProfile && _profiles.ProfileState?.User.Id == row.Item.Playlist!.User!.Id);
        if (_profiles.ProfileState!.User.Id == user.Id) throw new InvalidOperationException("Author click was swallowed by the playlist row.");
        await _profiles.OpenUserProfileAsync(user);
        Console.WriteLine("SIDEBAR_PLAYLIST_UI_OK: matching rounded highlight, independent animated title/author links, full queue playback without navigation and synchronized play/pause overlay");
    }
}
