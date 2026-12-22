using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private Button collectionLike = null!, collectionRepost = null!;
    private Image collectionHeart = null!, collectionRepostIcon = null!;
    private TextBlock collectionLikeLabel = null!, collectionRepostLabel = null!;
    private readonly HashSet<long> likedPlaylistIds = [], repostedPlaylistIds = [];
    private readonly Dictionary<(WebSession Session, long Playlist, bool Repost), bool> pendingCollectionActions = [];
    private WebSession? collectionActionsSession;
    private Task? collectionActionsTask;
    private bool collectionActionsReady;
    private string? collectionActionStatusKey;

    private void CreateCollectionActionButtons()
    {
        collectionHeart = Icons.View("heart", 20, TrackButtons.OnSurface);
        collectionRepostIcon = Icons.View("repeat", 20, TrackButtons.OnSurface);
        collectionLikeLabel = new TextBlock().Text(UiText.Get("likes.add.label")).FontSize(14).SemiBold().Foreground(TrackButtons.OnSurface).CenterVertical();
        collectionRepostLabel = new TextBlock().Text(UiText.Get("feed.repost.label")).FontSize(14).SemiBold().Foreground(TrackButtons.OnSurface).CenterVertical();
        collectionLike = TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(collectionHeart.CenterVertical(), collectionLikeLabel),
            () => Run(() => ToggleCollectionActionAsync(false)), TrackButtons.Glass, 44);
        collectionRepost = TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(collectionRepostIcon.CenterVertical(), collectionRepostLabel),
            () => Run(() => ToggleCollectionActionAsync(true)), TrackButtons.Glass, 44);
    }

    private void ResetCollectionActions()
    {
        collectionActionsSession = null; collectionActionsTask = null; collectionActionsReady = false;
        likedPlaylistIds.Clear(); repostedPlaylistIds.Clear(); collectionActionStatusKey = null;
        RefreshCollectionActions();
    }

    private void RefreshCollectionActions()
    {
        RefreshUserPlaylistActions();
        if (collectionLike == null) return;
        var playlist = libraryState.Displayed?.Playlist;
        collectionSocialActions.IsVisible = playlist is { IsPrivate: false } && !IsSystemCollection(libraryState.Displayed);
        var available = playlist?.IsPrivate == false && !demo && me != null && api.Session != null && playlist?.Id > 0 && collectionActionsSession == api.Session;
        var liked = playlist != null && PlaylistActionSelected(playlist.Id, false);
        var reposted = playlist != null && PlaylistActionSelected(playlist.Id, true);
        var likePending = playlist != null && api.Session is { } session && pendingCollectionActions.ContainsKey((session, playlist.Id, false));
        var repostPending = playlist != null && api.Session is { } repostSession && pendingCollectionActions.ContainsKey((repostSession, playlist.Id, true));
        TrackButtons.SetLiked(collectionLike, liked, TrackButtons.Glass);
        TrackButtons.SetReposted(collectionRepost, reposted, TrackButtons.Glass);
        TrackButtons.SetGlyph(collectionHeart, liked ? "heart-filled" : "heart", liked ? TrackButtons.OnSelected : TrackButtons.OnSurface);
        TrackButtons.SetGlyph(collectionRepostIcon, "repeat", reposted ? TrackButtons.OnReposted : TrackButtons.OnSurface);
        TrackButtons.SetTextColor(collectionLikeLabel, liked ? TrackButtons.OnSelected : TrackButtons.OnSurface);
        TrackButtons.SetTextColor(collectionRepostLabel, reposted ? TrackButtons.OnReposted : TrackButtons.OnSurface);
        TrackButtons.SetAvailability(collectionLike, available && !likePending, likePending);
        TrackButtons.SetAvailability(collectionRepost, available && playlist?.User?.Id != me?.Id && !repostPending, repostPending);
    }

    private Task LoadCollectionActionsAsync() => EnsureCollectionActionsAsync(libraryState.Displayed?.Playlist?.Id is > 0);
    private Task LoadUserPlaylistActionsAsync() => EnsureCollectionActionsAsync(userProfileState?.Sections.GetValueOrDefault(UserSection.Overview)?.Items.Any(item => item.Playlist?.Id is > 0) == true);
    private Task EnsureCollectionActionsAsync(bool hasPlaylist)
    {
        if (demo || me == null || api.Session is not { } session || !hasPlaylist) return Task.CompletedTask;
        if (collectionActionsSession != session)
        {
            likedPlaylistIds.Clear(); repostedPlaylistIds.Clear(); collectionActionsReady = false;
            collectionActionsSession = session; collectionActionsTask = null;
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
            var likes = await api.GetPlaylistActionIdsAsync(false, lifetime.Token);
            if (disposed || api.Session != session || collectionActionsSession != session) return;
            var reposts = await api.GetPlaylistActionIdsAsync(true, lifetime.Token);
            if (disposed || api.Session != session || collectionActionsSession != session) return;
            likedPlaylistIds.UnionWith(likes); repostedPlaylistIds.UnionWith(reposts); collectionActionsReady = true;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException)
        {
            // A later action can retry this read before sending its write.
            if (!disposed && api.Session == session && libraryState.PlaylistVisible.Value && collectionActionStatusKey != libraryState.Displayed?.Key)
            { collectionActionStatusKey = libraryState.Displayed?.Key; status.Value = FriendlyError(error); }
        }
        finally { if (!disposed && collectionActionsSession == session) RefreshCollectionActions(); }
    }

    private bool PlaylistActionSelected(long id, bool repost) =>
        api.Session is { } session && collectionActionsSession == session &&
        (pendingCollectionActions.TryGetValue((session, id, repost), out var selected)
            ? selected : (repost ? repostedPlaylistIds : likedPlaylistIds).Contains(id));

    private Task ToggleCollectionActionAsync(bool repost) => libraryState.Displayed?.Playlist is { } playlist
        ? TogglePlaylistActionAsync(playlist, repost) : Task.CompletedTask;

    private async Task TogglePlaylistActionAsync(SoundCloudPlaylist playlist, bool repost)
    {
        if (playlist.IsPrivate || playlist.Id <= 0 || api.Session is not { } session || me is not { } user ||
            demo || collectionActionsSession != session || repost && playlist.User?.Id == user.Id) return;
        var ids = repost ? repostedPlaylistIds : likedPlaylistIds;
        var selected = !ids.Contains(playlist.Id);
        if (!pendingCollectionActions.TryAdd((session, playlist.Id, repost), selected)) return;
        RefreshCollectionActions();
        try
        {
            if (!collectionActionsReady) await EnsureCollectionActionsAsync(true);
            if (disposed || api.Session != session || collectionActionsSession != session || !collectionActionsReady) return;
            if (repost) await api.SetPlaylistRepostedAsync(playlist.Id, selected, lifetime.Token);
            else await api.SetPlaylistLikedAsync(user.Id, playlist.Id, selected, lifetime.Token);
            if (disposed || api.Session != session || collectionActionsSession != session) return;
            if (selected) ids.Add(playlist.Id); else ids.Remove(playlist.Id);
            var profileItem = LibraryData.FromPlaylist(playlist);
            if (repost) UpdateProfileRepost(user.Id, profileItem, selected);
            else UpdateProfileMembership(user.Id, UserSection.Likes, profileItem, selected);
            if (!repost) InvalidatePlaylistLibrary(playlist.Id, details: false);
            status.Value = repost ? selected ? UiText.Get("playlist.status.onProfile") : UiText.Get("reposts.status.removed") : selected ? UiText.Get("playlist.status.saved") : UiText.Get("likes.status.removed");
        }
        finally { pendingCollectionActions.Remove((session, playlist.Id, repost)); if (!disposed) RefreshCollectionActions(); }
    }
}
