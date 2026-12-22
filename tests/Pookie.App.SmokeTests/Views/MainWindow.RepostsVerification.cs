using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyRepostsUiAsync(LikesEditTransport transport, SoundCloudTrack[] fixtures)
    {
        var first = fixtures[3]; var other = fixtures[4];
        var viewer = (ScrollViewer)_likes.LikedList.FindVisualChild<ScrollViewer>()!;
        viewer.SetScrollOffsets(0, 0);
        await WaitForLikedLayoutAsync(() => _rowState.LikedRows.Values.Any(row => row.Track?.Id == first.Id));
        Button Action(long id)
        {
            var row = _rowState.LikedRows.Values.First(row => row.Track?.Id == id);
            var buttons = new List<Button>();
            VisualTree.Visit(row.Root, element => {
                if (element is MaterialTrackButton { IsConnected: true } button)
                    buttons.Add(button);
            });
            return buttons[1];
        }
        if (!_social.RepostedIds.Contains(first.Id) || Action(first.Id).StyleName != TrackButtons.Reposted)
            throw new InvalidOperationException("Existing repost did not appear selected.");
        _playbackState.CurrentTrack = first;
        _playerControls.PlayerVisible.Value = true;
        _social.RefreshPlayerRepostState();
        await WaitForLikedLayoutAsync(() => _player.PlayerRepostButton.IsEnabled && _shellControls.PlayerChrome.Height > PlayerAppearance.BarHeight - 1);
        if (!_social.IsReposted.Value) throw new InvalidOperationException("The player missed the current track's existing repost.");
        RouteWaveformClick(SettingsCenter(_player.PlayerRepostButton));
        await WaitForLikedLayoutAsync(() => transport.RepostRequests == 1);
        if (_player.PlayerRepostButton.IsEnabled || Action(first.Id).IsEnabled || !Action(other.Id).IsEnabled || transport.LastReposted)
            throw new InvalidOperationException("Pending repost disabled other rows or sent the wrong state.");
        if (Action(first.Id).Opacity != 1) throw new InvalidOperationException("Pending repost flashed a faded disabled state.");
        await _social.ToggleTrackRepostAsync(first);
        if (transport.RepostRequests != 1) throw new InvalidOperationException("Duplicate repost sent.");
        transport.Complete(first.Id);
        await WaitForLikedLayoutAsync(() => !_social.IsReposted.Value && _player.PlayerRepostButton.IsEnabled);
        if (_social.RepostedIds.Contains(first.Id) || Action(first.Id).StyleName != TrackButtons.Glass || !Action(first.Id).IsEnabled)
            throw new InvalidOperationException("Repost removal failed to update the row.");
        var add = _social.ToggleTrackRepostAsync(first);
        if (!transport.LastReposted) throw new InvalidOperationException("Add repost sent DELETE.");
        transport.Complete(first.Id); await add;
        if (!_social.RepostedIds.Contains(first.Id) || !_social.IsReposted.Value || Action(first.Id).StyleName != TrackButtons.Reposted)
            throw new InvalidOperationException("Repost addition did not update the player and row.");
        _playbackState.CurrentTrack = null;
        _playerControls.PlayerVisible.Value = false;
        _social.RefreshPlayerRepostState();
        var failed = _social.ToggleTrackRepostAsync(other); transport.Fail(other.Id);
        try { await failed; throw new InvalidOperationException("Fixture error swallowed."); } catch (HttpRequestException) { }
        if (_social.RepostedIds.Contains(other.Id) || !Action(other.Id).IsEnabled)
            throw new InvalidOperationException("Failed repost changed selection or stayed disabled.");
        if (_social.CanRepostTrack(first with { User = _identity.User })) throw new InvalidOperationException("Own track can be reposted.");
        var late = _social.ToggleTrackRepostAsync(other);
        _runtime.Api.Session = new("other", "fixture", "Other"); _social.ResetReposts();
        transport.Complete(other.Id);
        try { await late; } catch (OperationCanceledException) { }
        if (_social.RepostedIds.Count != 0) throw new InvalidOperationException("Late repost changed another session.");
        Console.WriteLine("UI_REPOSTS_OK: existing state, add/remove, per-track pending, duplicate suppression, failure recovery, own tracks and stale session protection");
    }
}
