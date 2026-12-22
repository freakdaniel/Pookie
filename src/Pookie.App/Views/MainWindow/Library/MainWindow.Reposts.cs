using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Browser;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly ObservableValue<bool> isReposted = new(false);
    private readonly ObservableValue<bool> repostAvailable = new(false);
    private readonly HashSet<long> repostedIds = [];
    private readonly HashSet<(WebSession Session, long Track)> pendingReposts = [];
    private CancellationTokenSource? repostLoading;
    private WebSession? repostSession;
    private Task? repostTask;
    private bool repostedIdsReady;

    private bool CanRepostTrack(SoundCloudTrack track) => !demo && me != null && api.Session != null && track.Id > 0 &&
        track.User?.Id != me.Id && !pendingReposts.Contains((api.Session, track.Id));
    private bool IsRepostPending(SoundCloudTrack track) => api.Session is { } session && pendingReposts.Contains((session, track.Id));

    private void ResetReposts()
    {
        repostLoading?.Cancel(); repostLoading?.Dispose(); repostLoading = null;
        repostTask = null; repostSession = null; repostedIdsReady = false; repostedIds.Clear();
        RefreshPlayerRepostState();
    }

    private Task LoadRepostedIdsAsync()
    {
        if (demo || api.Session is not { } session) return Task.CompletedTask;
        if (repostSession == session && (repostedIdsReady || repostTask is { IsCompleted: false })) return repostTask ?? Task.CompletedTask;
        ResetReposts(); repostSession = session;
        repostLoading = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        return repostTask = ReadRepostedIdsAsync(session, repostLoading.Token);
    }

    private async Task ReadRepostedIdsAsync(WebSession session, CancellationToken token)
    {
        if (api.BrowserTransport == null) AttachBrowser(CreateBrowserSession(session));
        var ids = await api.GetRepostedIdsAsync(token);
        token.ThrowIfCancellationRequested();
        if (disposed || api.Session != session || repostSession != session) return;
        repostedIds.UnionWith(ids); repostedIdsReady = true; RefreshRepostState();
    }

    private void RefreshPlayerRepostState()
    {
        isReposted.Value = current != null && repostedIds.Contains(current.Id);
        repostAvailable.Value = current != null && CanRepostTrack(current);
    }

    private FrameworkElement PlayerRepostGlyph(double size, Color idle) => new Grid().Columns("*").Rows("*").Children(
        Icons.View("repeat", size, idle).Center().BindIsVisible(isReposted, value => !value),
        Icons.View("repeat", size, TrackButtons.OnReposted).Center().BindIsVisible(isReposted));

    private Task ToggleCurrentTrackRepostAsync() => current is { } track ? ToggleTrackRepostAsync(track) : Task.CompletedTask;

    private void RefreshRepostState()
    {
        RefreshPlayerRepostState();
        foreach (var row in likedRows.Values)
            if (row.Track is { } track) row.RefreshRepost(repostedIds.Contains(track.Id), CanRepostTrack(track), IsRepostPending(track));
        foreach (var row in compactTrackRows) RefreshCompactTrackRow(row);
        if (trackDetails.State is not { } state) return;
        var reposted = repostedIds.Contains(state.Track.Id);
        TrackButtons.SetReposted(trackDetails.RepostButton, reposted, TrackButtons.Glass);
        TrackButtons.SetGlyph(trackDetails.RepostIcon, "repeat", reposted ? TrackButtons.OnReposted : TrackButtons.OnSurface);
        TrackButtons.SetCounter(trackDetails.RepostButton, trackDetails.RepostCount,
            state.Track.RepostsCount is > 0 ? TrackText.DetailCount(state.Track.RepostsCount) : "");
        TrackButtons.SetTextColor(trackDetails.RepostCount, reposted ? TrackButtons.OnReposted : TrackButtons.OnSurface);
        TrackButtons.SetAvailability(trackDetails.RepostButton, CanRepostTrack(state.Track), IsRepostPending(state.Track));
        trackDetails.RepostButton.Hint(me != null && state.Track.User?.Id == me.Id ? UiText.Get("track.ownTrack") : reposted ? UiText.Get("reposts.actions.undo") : UiText.Get("reposts.action.repost"));
    }

    private async Task ToggleTrackRepostAsync(SoundCloudTrack track)
    {
        if (!CanRepostTrack(track) || api.Session is not { } session || !pendingReposts.Add((session, track.Id))) return;
        RefreshRepostState();
        try
        {
            await LoadRepostedIdsAsync();
            if (disposed || api.Session != session) return;
            var reposted = !repostedIds.Contains(track.Id);
            await api.SetRepostedAsync(track.Id, reposted, repostLoading?.Token ?? lifetime.Token);
            if (disposed || api.Session != session) return;
            if (reposted) repostedIds.Add(track.Id); else repostedIds.Remove(track.Id);
            UpdateProfileRepost(me!.Id, LibraryItem.FromTrack(track), reposted);
            trackDetails.UpdateTrackSocialDetails(track.Id, reposted, repost: true);
            status.Value = reposted ? UiText.Get("reposts.status.trackOnProfile") : UiText.Get("reposts.status.removed");
        }
        finally { pendingReposts.Remove((session, track.Id)); if (!disposed) RefreshRepostState(); }
    }
}
