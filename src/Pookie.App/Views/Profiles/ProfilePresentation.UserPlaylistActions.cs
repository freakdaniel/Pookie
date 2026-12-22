using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ProfilePresentation
{
    internal readonly List<UserPlaylistActionView> UserPlaylistActionViews = [];

    internal FrameworkElement UserPlaylistActions(LibraryItem item, List<UserPlaylistActionView>? views = null, double size = TrackRowLayout.ActionSize,
        Func<LibraryItem?>? currentItem = null)
    {
        LibraryItem? Current() => currentItem == null ? item : currentItem();
        var heart = Icons.View("heart", 18, TrackButtons.OnSurface);
        var repeat = Icons.View("repeat", 18, TrackButtons.OnSurface);
        var like = TrackButtons.Icon(heart, () => { if (Current() is { Playlist: { } playlist }) Ui.Runtime.Run(() => Ui.Social.TogglePlaylistActionAsync(playlist, false)); }, TrackButtons.Glass, size);
        var repost = TrackButtons.Icon(repeat, () => { if (Current() is { Playlist: { } playlist }) Ui.Runtime.Run(() => Ui.Social.TogglePlaylistActionAsync(playlist, true)); }, TrackButtons.Glass, size);
        var queue = TrackButtons.Icon(Icons.View("queue", 18, TrackButtons.OnSurface),
            () => { if (Current() is { } value) Ui.Runtime.Run(() => EnqueueUserPlaylistAsync(value)); }, TrackButtons.Glass, size).Hint(UiText.Get("queue.actions.add"));
        var social = TrackButtons.Connected(like, repost).IsVisible(item.Playlist?.IsPrivate != true);
        var root = new StackPanel().Horizontal().Spacing(TrackButtons.ActionSpacing).Height(size).Left()
            .Children(social, TrackButtons.Icon(Icons.View("arrow-square-out", 18), () => { if (Current() is { } value) Ui.DialogsView.ShareDialog.Open(value); }, TrackButtons.Glass, size).Hint(UiText.Get("common.share")), queue);
        (views ?? UserPlaylistActionViews).Add(new(root, like, repost, heart, repeat, queue, social) { Item = item });
        RefreshUserPlaylistActions();
        return root;
    }

    internal void RefreshUserPlaylistActions()
    {
        foreach (var view in UserPlaylistActionViews.Concat(Ui.GetFeedPlaylistActions()))
        {
            var playlist = view.Item.Playlist!;
            view.Social.IsVisible = !playlist.IsPrivate;
            var available = !playlist.IsPrivate && !Ui.Runtime.Demo && Ui.Identity.User != null && Ui.Runtime.Api.Session is { } session && playlist.Id > 0 && Ui.Social.CollectionActionsSession == session;
            var liked = Ui.Social.PlaylistActionSelected(playlist.Id, false); var reposted = Ui.Social.PlaylistActionSelected(playlist.Id, true);
            var likePending = Ui.Runtime.Api.Session is { } likeSession && Ui.Social.PendingCollectionActions.ContainsKey((likeSession, playlist.Id, false));
            var repostPending = Ui.Runtime.Api.Session is { } repostSession && Ui.Social.PendingCollectionActions.ContainsKey((repostSession, playlist.Id, true));
            TrackButtons.SetLiked(view.Like, liked, TrackButtons.Glass);
            TrackButtons.SetReposted(view.Repost, reposted, TrackButtons.Glass);
            TrackButtons.SetGlyph(view.Heart, liked ? "heart-filled" : "heart", liked ? TrackButtons.OnSelected : TrackButtons.OnSurface);
            TrackButtons.SetGlyph(view.Repeat, "repeat", reposted ? TrackButtons.OnReposted : TrackButtons.OnSurface);
            TrackButtons.SetAvailability(view.Like, available && !likePending, likePending);
            TrackButtons.SetAvailability(view.Repost, available && playlist.User?.Id != Ui.Identity.User?.Id && !repostPending, repostPending);
            view.Like.Hint(liked ? UiText.Get("likes.actions.remove") : UiText.Get("likes.actions.add"));
            view.Repost.Hint(reposted ? UiText.Get("reposts.actions.undo") : UiText.Get("reposts.action.repost"));
        }
    }

    internal Task EnqueueUserPlaylistAsync(LibraryItem item) => Ui.Library.EnqueueLibraryCollectionAsync(item);
}
