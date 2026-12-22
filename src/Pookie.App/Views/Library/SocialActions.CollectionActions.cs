using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class SocialActions
{
    internal Button CollectionLike { get; private set; } = null!;
    internal Button CollectionRepost { get; private set; } = null!;
    private Image collectionHeart = null!, collectionRepostIcon = null!;
    private TextBlock collectionLikeLabel = null!, collectionRepostLabel = null!;
    internal readonly HashSet<long> LikedPlaylistIds = [], RepostedPlaylistIds = [];
    internal readonly Dictionary<(WebSession Session, long Playlist, bool Repost), bool> PendingCollectionActions = [];

    internal WebSession? CollectionActionsSession { get; private set; }

    private Task? collectionActionsTask;
    private bool collectionActionsReady;

    internal string? CollectionActionStatusKey;

    internal void CreateCollectionActionButtons()
    {
        collectionHeart = Icons.View("heart", 20, TrackButtons.OnSurface);
        collectionRepostIcon = Icons.View("repeat", 20, TrackButtons.OnSurface);
        collectionLikeLabel = new TextBlock().Text(UiText.Get("likes.add.label")).FontSize(14).SemiBold().Foreground(TrackButtons.OnSurface).CenterVertical();
        collectionRepostLabel = new TextBlock().Text(UiText.Get("feed.repost.label")).FontSize(14).SemiBold().Foreground(TrackButtons.OnSurface).CenterVertical();
        CollectionLike = TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(collectionHeart.CenterVertical(), collectionLikeLabel),
            () => Ui.Runtime.Run(() => ToggleCollectionActionAsync(false)), TrackButtons.Glass, 44);
        CollectionRepost = TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(collectionRepostIcon.CenterVertical(), collectionRepostLabel),
            () => Ui.Runtime.Run(() => ToggleCollectionActionAsync(true)), TrackButtons.Glass, 44);
    }

    internal void ResetCollectionActions()
    {
        CollectionActionsSession = null; collectionActionsTask = null; collectionActionsReady = false;
        LikedPlaylistIds.Clear(); RepostedPlaylistIds.Clear(); CollectionActionStatusKey = null;
        RefreshCollectionActions();
    }

    internal void RefreshCollectionActions()
    {
        Ui.RefreshUserPlaylistActions();
        if (CollectionLike == null) return;
        var playlist = Ui.LibraryView.State.Displayed?.Playlist;
        Ui.CollectionView.CollectionSocialActions.IsVisible = playlist is { IsPrivate: false } && !LibraryItemRules.IsSystemCollection(Ui.LibraryView.State.Displayed);
        var available = playlist?.IsPrivate == false && !Ui.Runtime.Demo && Ui.Identity.User != null && Ui.Runtime.Api.Session != null && playlist?.Id > 0 && CollectionActionsSession == Ui.Runtime.Api.Session;
        var liked = playlist != null && PlaylistActionSelected(playlist.Id, false);
        var reposted = playlist != null && PlaylistActionSelected(playlist.Id, true);
        var likePending = playlist != null && Ui.Runtime.Api.Session is { } session && PendingCollectionActions.ContainsKey((session, playlist.Id, false));
        var repostPending = playlist != null && Ui.Runtime.Api.Session is { } repostSession && PendingCollectionActions.ContainsKey((repostSession, playlist.Id, true));
        TrackButtons.SetLiked(CollectionLike, liked, TrackButtons.Glass);
        TrackButtons.SetReposted(CollectionRepost, reposted, TrackButtons.Glass);
        TrackButtons.SetGlyph(collectionHeart, liked ? "heart-filled" : "heart", liked ? TrackButtons.OnSelected : TrackButtons.OnSurface);
        TrackButtons.SetGlyph(collectionRepostIcon, "repeat", reposted ? TrackButtons.OnReposted : TrackButtons.OnSurface);
        TrackButtons.SetTextColor(collectionLikeLabel, liked ? TrackButtons.OnSelected : TrackButtons.OnSurface);
        TrackButtons.SetTextColor(collectionRepostLabel, reposted ? TrackButtons.OnReposted : TrackButtons.OnSurface);
        TrackButtons.SetAvailability(CollectionLike, available && !likePending, likePending);
        TrackButtons.SetAvailability(CollectionRepost, available && playlist?.User?.Id != Ui.Identity.User?.Id && !repostPending, repostPending);
    }

    internal Task LoadCollectionActionsAsync() => EnsureCollectionActionsAsync(Ui.LibraryView.State.Displayed?.Playlist?.Id is > 0);

    internal Task LoadUserPlaylistActionsAsync() => EnsureCollectionActionsAsync(Ui.GetProfileState()?.Sections.GetValueOrDefault(UserSection.Overview)?.Items.Any(item => item.Playlist?.Id is > 0) == true);

    internal Task EnsureCollectionActionsAsync(bool hasPlaylist)
    {
        if (Ui.Runtime.Demo || Ui.Identity.User == null || Ui.Runtime.Api.Session is not { } session || !hasPlaylist) return Task.CompletedTask;
        if (CollectionActionsSession != session)
        {
            LikedPlaylistIds.Clear(); RepostedPlaylistIds.Clear(); collectionActionsReady = false;
            CollectionActionsSession = session; collectionActionsTask = null;
            RefreshCollectionActions();
        }
        if (collectionActionsReady) return Task.CompletedTask;
        if (collectionActionsTask is { IsCompleted: true }) collectionActionsTask = null;
        return collectionActionsTask ??= LoadCollectionActionsCoreAsync(session);
    }

    private async Task LoadCollectionActionsCoreAsync(WebSession session)
    {
        try
        {
            var likes = await Ui.Runtime.Api.GetPlaylistActionIdsAsync(false, Ui.Runtime.Lifetime.Token);
            if (Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session || CollectionActionsSession != session) return;
            var reposts = await Ui.Runtime.Api.GetPlaylistActionIdsAsync(true, Ui.Runtime.Lifetime.Token);
            if (Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session || CollectionActionsSession != session) return;
            LikedPlaylistIds.UnionWith(likes); RepostedPlaylistIds.UnionWith(reposts); collectionActionsReady = true;
        }
        catch (OperationCanceledException) when (Ui.Runtime.Lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException)
        {
            // A later action can retry this read before sending its write.
            if (!Ui.Runtime.IsDisposed && Ui.Runtime.Api.Session == session && Ui.LibraryView.State.PlaylistVisible.Value && CollectionActionStatusKey != Ui.LibraryView.State.Displayed?.Key)
            { CollectionActionStatusKey = Ui.LibraryView.State.Displayed?.Key; Ui.Navigation.Status.Value = WindowFeedback.FriendlyError(error); }
        }
        finally { if (!Ui.Runtime.IsDisposed && CollectionActionsSession == session) RefreshCollectionActions(); }
    }

    internal bool PlaylistActionSelected(long id, bool repost) =>
        Ui.Runtime.Api.Session is { } session && CollectionActionsSession == session &&
        (PendingCollectionActions.TryGetValue((session, id, repost), out var selected)
            ? selected : (repost ? RepostedPlaylistIds : LikedPlaylistIds).Contains(id));

    internal Task ToggleCollectionActionAsync(bool repost) => Ui.LibraryView.State.Displayed?.Playlist is { } playlist
        ? TogglePlaylistActionAsync(playlist, repost) : Task.CompletedTask;

    internal async Task TogglePlaylistActionAsync(SoundCloudPlaylist playlist, bool repost)
    {
        if (playlist.IsPrivate || playlist.Id <= 0 || Ui.Runtime.Api.Session is not { } session || Ui.Identity.User is not { } user ||
            Ui.Runtime.Demo || CollectionActionsSession != session || repost && playlist.User?.Id == user.Id) return;
        var ids = repost ? RepostedPlaylistIds : LikedPlaylistIds;
        var selected = !ids.Contains(playlist.Id);
        if (!PendingCollectionActions.TryAdd((session, playlist.Id, repost), selected)) return;
        RefreshCollectionActions();
        try
        {
            if (!collectionActionsReady) await EnsureCollectionActionsAsync(true);
            if (Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session || CollectionActionsSession != session || !collectionActionsReady) return;
            if (repost) await Ui.Runtime.Api.SetPlaylistRepostedAsync(playlist.Id, selected, Ui.Runtime.Lifetime.Token);
            else await Ui.Runtime.Api.SetPlaylistLikedAsync(user.Id, playlist.Id, selected, Ui.Runtime.Lifetime.Token);
            if (Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session || CollectionActionsSession != session) return;
            if (selected) ids.Add(playlist.Id); else ids.Remove(playlist.Id);
            var profileItem = LibraryData.FromPlaylist(playlist);
            if (repost) Ui.UpdateProfileRepost(user.Id, profileItem, selected);
            else Ui.UpdateProfileMembership(user.Id, UserSection.Likes, profileItem, selected);
            if (!repost) Ui.InvalidatePlaylistLibrary(playlist.Id, details: false);
            Ui.Navigation.Status.Value = repost ? selected ? UiText.Get("playlist.status.onProfile") : UiText.Get("reposts.status.removed") : selected ? UiText.Get("playlist.status.saved") : UiText.Get("likes.status.removed");
        }
        finally { PendingCollectionActions.Remove((session, playlist.Id, repost)); if (!Ui.Runtime.IsDisposed) RefreshCollectionActions(); }
    }
}
