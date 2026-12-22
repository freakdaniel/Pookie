using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class LikesPage
{
    internal readonly Dictionary<LibraryItemMotion, ItemsControl> LikedItemMotions = [];
    internal readonly Dictionary<ItemsControl, Dictionary<long, Point>> LikedEditPositions = [];
    private long likedEdit;

    private long? likedEditAdded;
    private readonly SemaphoreSlim likedEdits = new(1, 1);

    internal LibraryItemMotion CreateLikedItemMotion(FrameworkElement content, ItemsControl owner, TemplateContext context)
    {
        var motion = new LibraryItemMotion().Content(content);
        LikedItemMotions.Add(motion, owner);
        context.Register("liked-motion", motion);
        return motion;
    }

    internal void BindLikedItemMotion(TemplateContext context, long id)
    {
        var motion = context.Get<LibraryItemMotion>("liked-motion");
        var owner = LikedItemMotions[motion];
        if (LikedEditPositions.TryGetValue(owner, out var positions) &&
            (motion.Edit != likedEdit || motion.TrackId != id))
        {
            motion.Retarget(positions.TryGetValue(id, out var point) ? point : null, appear: likedEditAdded == id);
            motion.Edit = likedEdit;
        }
        else if (motion.TrackId != id) motion.ResetMotion();
        motion.TrackId = id;
    }

    private bool IsActiveLikedView(ItemsControl owner) => Ui.Navigation.CurrentPage.Value switch
    {
        Page.Library => owner == Ui.Library.LibraryGrid,
        Page.LibraryTracks => owner == LikedTrackView,
        _ => false
    };

    internal async Task ApplyLibraryLikeAsync(SoundCloudTrack track, bool liked, WebSession session)
    {
        await likedEdits.WaitAsync(Ui.Runtime.Lifetime.Token);
        try { await ApplyLibraryLikeCoreAsync(track, liked, session); }
        finally { likedEdits.Release(); }
    }

    private async Task ApplyLibraryLikeCoreAsync(SoundCloudTrack track, bool liked, WebSession session)
    {
        if (Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session) return;
        if (!liked)
        {
            var leaving = LikedItemMotions.Where(pair => IsActiveLikedView(pair.Value) && pair.Key.TrackId == track.Id)
                .Select(pair => pair.Key).ToArray();
            await Task.WhenAll(leaving.Select(motion => motion.DisappearAsync())).WaitAsync(Ui.Runtime.Lifetime.Token);
        }
        if (Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session) return;

        // Keep the complete loaded page and its pagination cursor. A single like
        // must not restart navigation, fetch the first page or clear its viewport.
        if (Ui.LibraryView.State.Likes != null)
            Ui.LibraryView.State.Likes = new(liked ? new[] { track }.Concat(Ui.LibraryView.State.Likes.Tracks.Where(item => item.Id != track.Id)).ToArray() :
                Ui.LibraryView.State.Likes.Tracks.Where(item => item.Id != track.Id).ToArray(), Ui.LibraryView.State.Likes.NextHref);
        if (Ui.Navigation.CurrentPage.Value is not (Page.Library or Page.LibraryTracks)) return;

        LikedEditPositions.Clear(); likedEdit++;
        likedEditAdded = liked ? track.Id : null;
        foreach (var (motion, owner) in LikedItemMotions)
        {
            if (!IsActiveLikedView(owner) || motion.TrackId is not { } id || id == track.Id && !liked) continue;
            if (!LikedEditPositions.TryGetValue(owner, out var positions)) LikedEditPositions[owner] = positions = [];
            var point = motion.PaintedPosition;
            positions[id] = point;
            motion.Retarget(point); motion.Edit = likedEdit;
        }
        // Empty lists still need an entry animation for the newly added item.
        var active = Ui.Navigation.CurrentPage.Value == Page.Library ? Ui.Library.LibraryGrid : LikedTrackView;
        LikedEditPositions.TryAdd(active, []);
        Ui.LikesState.Tracks.RemoveAll(item => item.Id == track.Id);
        if (liked) Ui.LikesState.Tracks.Insert(0, track);
        RefreshList(); Ui.Library.RefreshLibraryCards();
    }
}
