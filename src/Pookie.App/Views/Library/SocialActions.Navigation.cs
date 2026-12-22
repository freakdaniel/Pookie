using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class SocialActions
{
    internal readonly ObservableValue<bool> IsLiked = new(false);
    internal readonly ObservableValue<bool> LikeAvailable = new(false);
    internal readonly HashSet<long> LikedIds = [];
    internal CancellationTokenSource? LikedLoading;

    internal Task? LikedTask;
    internal bool LikedIdsReady;

    internal long ConfirmedLikeRevision { get; private set; }
    internal readonly Dictionary<(WebSession Session, long Track), bool> PendingLikes = [];

    internal bool IsTrackLiked(SoundCloudTrack track) => Ui.Runtime.Api.Session is { } session && PendingLikes.TryGetValue((session, track.Id), out var liked)
        ? liked : LikedIds.Contains(track.Id) || !LikedIdsReady && Ui.Navigation.CurrentPage.Value is Page.Library or Page.LibraryTracks && Ui.LikesState.Tracks.Any(item => item.Id == track.Id);

    internal bool IsLikePending(SoundCloudTrack track) => Ui.Runtime.Api.Session is { } session && PendingLikes.ContainsKey((session, track.Id));
    internal bool LikeBusy => PendingLikes.Keys.Any(item => item.Session == Ui.Runtime.Api.Session);

    internal bool CanLikeTrack(SoundCloudTrack track) => Ui.Identity.User != null && !Ui.Runtime.Demo &&
        (Ui.Runtime.Api.Session == null || !PendingLikes.ContainsKey((Ui.Runtime.Api.Session, track.Id)));

    internal void UpdateLikeState()
    {
        IsLiked.Value = Ui.PlaybackState.CurrentTrack != null && IsTrackLiked(Ui.PlaybackState.CurrentTrack);
        LikeAvailable.Value = Ui.PlaybackState.CurrentTrack != null && CanLikeTrack(Ui.PlaybackState.CurrentTrack);
        Ui.RefreshLikedRows();
    }

    internal Task LoadLikedIdsAsync()
    {
        if (LikedTask is { IsCompleted: false }) return LikedTask;
        if (LikedIdsReady) return Task.CompletedTask;
        LikedLoading?.Cancel(); LikedLoading?.Dispose();
        LikedLoading = CancellationTokenSource.CreateLinkedTokenSource(Ui.Runtime.Lifetime.Token);
        var token = LikedLoading.Token;
        var session = Ui.Runtime.Api.Session;
        if (session == null) return Task.CompletedTask;
        LikedIdsReady = false;
        return LikedTask = ReadLikedIdsAsync(session, token);
    }

    private async Task ReadLikedIdsAsync(WebSession session, CancellationToken token)
    {
        if (Ui.Runtime.Api.BrowserTransport == null) Ui.AttachBrowser(Ui.CreateBrowserSession(session));
        var ids = await Ui.Runtime.Api.GetLikedIdsAsync(token);
        token.ThrowIfCancellationRequested();
        if (Ui.Runtime.Api.Session != session) return;
        LikedIds.Clear(); LikedIds.UnionWith(ids); LikedIdsReady = true;
        UpdateLikeState();
    }

    internal Task ToggleLikeAsync() => Ui.PlaybackState.CurrentTrack is { } track ? ToggleTrackLikeAsync(track) : Task.CompletedTask;

    internal async Task ToggleTrackLikeAsync(SoundCloudTrack track)
    {
        if (Ui.Runtime.Demo || Ui.Identity.User == null || Ui.Runtime.Api.Session == null) return;
        var user = Ui.Identity.User; var session = Ui.Runtime.Api.Session;
        // Capture the user's visible intent before any session/ID check can await.
        // Keep it separate from confirmed IDs so background reads cannot erase it.
        var liked = !IsTrackLiked(track);
        if (!PendingLikes.TryAdd((session, track.Id), liked)) return;
        Ui.LibraryView.State.LikesError.Value = "";
        UpdateLikeState();
        try
        {
            if (!LikedIdsReady) await LoadLikedIdsAsync();
            if (Ui.Runtime.Api.Session != session) return;
            var token = LikedLoading?.Token ?? Ui.Runtime.Lifetime.Token;
            if (Ui.Runtime.Api.BrowserTransport == null) Ui.AttachBrowser(Ui.CreateBrowserSession(session));
            Ui.Navigation.Status.Value = liked ? UiText.Get("likes.status.adding") : UiText.Get("likes.status.removing");
            await Ui.Runtime.Api.BrowserTransport!.SetLikedAsync(user.Id, track.Id, liked, token);
            if (Ui.Runtime.Api.Session != session || Ui.Runtime.IsDisposed) return;
            if (liked) LikedIds.Add(track.Id); else LikedIds.Remove(track.Id);
            ++ConfirmedLikeRevision;
            Ui.GetTrackDetails().UpdateTrackSocialDetails(track.Id, liked, repost: false);
            Ui.UpdateProfileMembership(user.Id, UserSection.Likes, LibraryItem.FromTrack(track), liked);
            UpdateLikeState();
            Ui.Navigation.Status.Value = liked ? UiText.Get("likes.status.trackAdded") : UiText.Get("likes.status.trackRemoved");
            await Ui.ApplyLibraryLikeAsync(track, liked, session);
            if (!Ui.Runtime.IsDisposed && Ui.Runtime.Api.Session == session) Ui.RefreshHomeShortcuts();
        }
        finally
        {
            PendingLikes.Remove((session, track.Id));
            // Existing heart/surface transitions animate rollback to confirmed state.
            if (!Ui.Runtime.IsDisposed) UpdateLikeState();
        }
    }
}
