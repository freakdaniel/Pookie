using Pookie.Localization;
using Pookie.App.Home;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private Task NavigateHomeAsync(bool force = false) => pageCoordinator.LoadAsync(new(Page.Home), _ => LoadHomeAsync(force));

    private async Task LoadHomeAsync(bool force = false)
    {
        heading.Value = UiText.Get("header.home"); eyebrow.Value = ""; status.Value = "";
        if (demo)
        {
            homeController.ShowDemo(tracks);
            RenderHome();
            return;
        }
        if (api.Session is not { } session || me is not { } user) { ClearHome(); return; }
        if (homeSession != session) ClearHome();
        if (!force && homeController.Fresh) { RefreshCachedHome(); return; }
        var token = navigation.Token;
        var revision = feedFollowingRevision;
        async Task<HashSet<long>> KnownLikes()
        {
            if (force) likedIdsReady = false;
            await LoadLikedIdsAsync().WaitAsync(token);
            return new(likedIds);
        }
        void FollowingLoaded(HashSet<long> ids)
        {
            if (revision == feedFollowingRevision && followingTask is not { IsCompleted: false })
                ApplyFollowingIds(session, ids);
        }
        await homeController.LoadAsync(user.Id, force ? null : libraryState.Likes, KnownLikes, FollowingLoaded,
            CachePersonalMixes, RenderHome, token);
    }
}
