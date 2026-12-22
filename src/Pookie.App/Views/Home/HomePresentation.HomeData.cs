using Pookie.App.Home;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class HomePresentation
{
    internal Task NavigateHomeAsync(bool force = false) => Ui.Navigation.PageCoordinator.LoadAsync(new(Page.Home), _ => LoadHomeAsync(force));

    internal async Task LoadHomeAsync(bool force = false)
    {
        Ui.Navigation.Heading.Value = UiText.Get("header.home"); Ui.Navigation.Eyebrow.Value = ""; Ui.Navigation.Status.Value = "";
        if (Ui.Runtime.Demo)
        {
            HomeController.ShowDemo(Ui.LikesState.Tracks);
            RenderHome();
            return;
        }
        if (Ui.Runtime.Api.Session is not { } session || Ui.Identity.User is not { } user) { ClearHome(); return; }
        if (HomeSession != session) ClearHome();
        if (!force && HomeController.Fresh) { RefreshCachedHome(); return; }
        var token = Ui.Navigation.History.Token;
        var revision = Ui.GetFeedFollowingRevision();
        async Task<HashSet<long>> KnownLikes()
        {
            if (force) Ui.Social.LikedIdsReady = false;
            await Ui.Social.LoadLikedIdsAsync().WaitAsync(token);
            return [.. Ui.Social.LikedIds];
        }
        void FollowingLoaded(HashSet<long> ids)
        {
            if (revision == Ui.GetFeedFollowingRevision() && Ui.Social.FollowingTask is not { IsCompleted: false })
                Ui.Social.ApplyFollowingIds(session, ids);
        }
        await HomeController.LoadAsync(user.Id, force ? null : Ui.LibraryView.State.Likes, KnownLikes, FollowingLoaded,
            Ui.Library.CachePersonalMixes, RenderHome, token);
    }
}
