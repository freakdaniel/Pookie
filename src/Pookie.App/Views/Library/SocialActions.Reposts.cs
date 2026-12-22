using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class SocialActions
{
    internal readonly ObservableValue<bool> IsReposted = new(false);
    internal readonly ObservableValue<bool> RepostAvailable = new(false);
    internal readonly HashSet<long> RepostedIds = [];
    private readonly HashSet<(WebSession Session, long Track)> pendingReposts = [];
    private CancellationTokenSource? repostLoading;

    private WebSession? repostSession;
    private Task? repostTask;

    private bool repostedIdsReady;

    internal bool CanRepostTrack(SoundCloudTrack track) => !Ui.Runtime.Demo && Ui.Identity.User != null && Ui.Runtime.Api.Session != null && track.Id > 0 &&
        track.User?.Id != Ui.Identity.User.Id && !pendingReposts.Contains((Ui.Runtime.Api.Session, track.Id));

    internal bool IsRepostPending(SoundCloudTrack track) => Ui.Runtime.Api.Session is { } session && pendingReposts.Contains((session, track.Id));

    internal void ResetReposts()
    {
        repostLoading?.Cancel(); repostLoading?.Dispose(); repostLoading = null;
        repostTask = null; repostSession = null; repostedIdsReady = false; RepostedIds.Clear();
        RefreshPlayerRepostState();
    }

    internal Task LoadRepostedIdsAsync()
    {
        if (Ui.Runtime.Demo || Ui.Runtime.Api.Session is not { } session) return Task.CompletedTask;
        if (repostSession == session && (repostedIdsReady || repostTask is { IsCompleted: false })) return repostTask ?? Task.CompletedTask;
        ResetReposts(); repostSession = session;
        repostLoading = CancellationTokenSource.CreateLinkedTokenSource(Ui.Runtime.Lifetime.Token);
        return repostTask = ReadRepostedIdsAsync(session, repostLoading.Token);
    }

    private async Task ReadRepostedIdsAsync(WebSession session, CancellationToken token)
    {
        if (Ui.Runtime.Api.BrowserTransport == null) Ui.AttachBrowser(Ui.CreateBrowserSession(session));
        var ids = await Ui.Runtime.Api.GetRepostedIdsAsync(token);
        token.ThrowIfCancellationRequested();
        if (Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session || repostSession != session) return;
        RepostedIds.UnionWith(ids); repostedIdsReady = true; RefreshRepostState();
    }

    internal void RefreshPlayerRepostState()
    {
        IsReposted.Value = Ui.PlaybackState.CurrentTrack != null && RepostedIds.Contains(Ui.PlaybackState.CurrentTrack.Id);
        RepostAvailable.Value = Ui.PlaybackState.CurrentTrack != null && CanRepostTrack(Ui.PlaybackState.CurrentTrack);
    }

    internal FrameworkElement PlayerRepostGlyph(double size, Color idle) => new Grid().Columns("*").Rows("*").Children(
        Icons.View("repeat", size, idle).Center().BindIsVisible(IsReposted, value => !value),
        Icons.View("repeat", size, TrackButtons.OnReposted).Center().BindIsVisible(IsReposted));

    internal Task ToggleCurrentTrackRepostAsync() => Ui.PlaybackState.CurrentTrack is { } track ? ToggleTrackRepostAsync(track) : Task.CompletedTask;

    internal void RefreshRepostState()
    {
        RefreshPlayerRepostState();
        foreach (var row in Ui.RowState.LikedRows.Values)
            if (row.Track is { } track) row.RefreshRepost(RepostedIds.Contains(track.Id), CanRepostTrack(track), IsRepostPending(track));
        foreach (var row in Ui.RowState.CompactTrackRows) Ui.RefreshCompactTrackRow(row);
        if (Ui.GetTrackDetails().State is not { } state) return;
        var reposted = RepostedIds.Contains(state.Track.Id);
        TrackButtons.SetReposted(Ui.GetTrackDetails().RepostButton, reposted, TrackButtons.Glass);
        TrackButtons.SetGlyph(Ui.GetTrackDetails().RepostIcon, "repeat", reposted ? TrackButtons.OnReposted : TrackButtons.OnSurface);
        TrackButtons.SetCounter(Ui.GetTrackDetails().RepostButton, Ui.GetTrackDetails().RepostCount,
            state.Track.RepostsCount is > 0 ? TrackText.DetailCount(state.Track.RepostsCount) : "");
        TrackButtons.SetTextColor(Ui.GetTrackDetails().RepostCount, reposted ? TrackButtons.OnReposted : TrackButtons.OnSurface);
        TrackButtons.SetAvailability(Ui.GetTrackDetails().RepostButton, CanRepostTrack(state.Track), IsRepostPending(state.Track));
        Ui.GetTrackDetails().RepostButton.Hint(Ui.Identity.User != null && state.Track.User?.Id == Ui.Identity.User.Id ? UiText.Get("track.ownTrack") : reposted ? UiText.Get("reposts.actions.undo") : UiText.Get("reposts.action.repost"));
    }

    internal async Task ToggleTrackRepostAsync(SoundCloudTrack track)
    {
        if (!CanRepostTrack(track) || Ui.Runtime.Api.Session is not { } session || !pendingReposts.Add((session, track.Id))) return;
        RefreshRepostState();
        try
        {
            await LoadRepostedIdsAsync();
            if (Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session) return;
            var reposted = !RepostedIds.Contains(track.Id);
            await Ui.Runtime.Api.SetRepostedAsync(track.Id, reposted, repostLoading?.Token ?? Ui.Runtime.Lifetime.Token);
            if (Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session) return;
            if (reposted) RepostedIds.Add(track.Id); else RepostedIds.Remove(track.Id);
            Ui.UpdateProfileRepost(Ui.Identity.User!.Id, LibraryItem.FromTrack(track), reposted);
            Ui.GetTrackDetails().UpdateTrackSocialDetails(track.Id, reposted, repost: true);
            Ui.Navigation.Status.Value = reposted ? UiText.Get("reposts.status.trackOnProfile") : UiText.Get("reposts.status.removed");
        }
        finally { pendingReposts.Remove((session, track.Id)); if (!Ui.Runtime.IsDisposed) RefreshRepostState(); }
    }
}
