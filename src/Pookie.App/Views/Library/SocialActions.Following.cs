using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class SocialActions
{
    internal readonly HashSet<long> FollowingIds = [];
    internal readonly HashSet<(WebSession Session, long Artist)> PendingFollows = [];
    internal readonly List<(Button Button, Image Icon, Func<SoundCloudUser?> User, string Inactive)> ArtistFollowButtons = [];
    private WebSession? followingSession;

    internal Task? FollowingTask { get; private set; }

    internal bool FollowingReady;

    internal void ResetFollowing()
    {
        FollowingIds.Clear(); followingSession = null; FollowingTask = null; FollowingReady = false;
        RefreshFollowingButtons();
    }

    internal Button ArtistFollowButton(Func<SoundCloudUser?> user, string inactive = TrackButtons.Tonal, double size = 40, bool withLabel = false)
    {
        var icon = Icons.View("user-plus", 20, TrackButtons.OnSurface);
        void ToggleFollow()
        {
            if (user() is { } artist) Ui.Runtime.Run(() => ToggleArtistFollowAsync(artist));
        }
        var button = withLabel ? TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(icon.CenterVertical(),
            new TextBlock().Text(UiText.Get("profile.follow")).FontSize(14).SemiBold().CenterVertical()), ToggleFollow, inactive, size) : TrackButtons.Icon(icon, ToggleFollow, inactive, size);
        ArtistFollowButtons.Add((button, icon, user, inactive));
        return button;
    }

    internal async Task LoadFollowingAsync()
    {
        if (Ui.Runtime.Demo || Ui.Identity.User is not { } user || Ui.Runtime.Api.Session is not { } session) return;
        if (followingSession != session)
        { followingSession = session; FollowingIds.Clear(); FollowingReady = false; FollowingTask = null; }
        if (FollowingReady) return;
        if (FollowingTask is not { IsCompleted: false }) FollowingTask = ReadFollowingAsync(session, user.Id);
        await FollowingTask;
    }

    private async Task ReadFollowingAsync(WebSession session, long userId)
    {
        var ids = await Ui.Runtime.Api.GetFollowingIdsAsync(userId, Ui.Runtime.Lifetime.Token);
        if (Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session || followingSession != session) return;
        ApplyFollowingIds(session, ids);
    }

    internal void ApplyFollowingIds(WebSession session, HashSet<long> ids)
    {
        followingSession = session;
        FollowingIds.Clear(); FollowingIds.UnionWith(ids); FollowingReady = true;
        RefreshFollowingButtons();
    }

    internal void RefreshFollowingButtons()
    {
        foreach (var (button, icon, getUser, inactive) in ArtistFollowButtons)
        {
            var user = getUser(); var following = user != null && followingSession == Ui.Runtime.Api.Session && FollowingIds.Contains(user.Id);
            var pending = user != null && Ui.Runtime.Api.Session is { } session && PendingFollows.Contains((session, user.Id));
            button.IsVisible = user is { Id: > 0 } && user.Id != Ui.Identity.User?.Id;
            TrackButtons.SetConfirmed(button, following, inactive);
            TrackButtons.SetGlyph(icon, following ? "user-check" : "user-plus", following ? TrackButtons.OnConfirmed : TrackButtons.OnSurface);
            TrackButtons.SetAvailability(button, !Ui.Runtime.Demo && user is { Id: > 0 } && Ui.Identity.User != null && Ui.Runtime.Api.Session != null && !pending, pending);
            button.Hint(following ? UiText.Get("profile.unfollow") : UiText.Get("profile.follow"));
            if (button.Content is StackPanel content && content.Children.OfType<TextBlock>().FirstOrDefault() is { } label)
            { label.Text = following ? UiText.Get("profile.following.active") : UiText.Get("profile.follow"); label.Foreground = following ? TrackButtons.OnConfirmed : TrackButtons.OnSurface; }
        }
    }

    internal async Task ToggleArtistFollowAsync(SoundCloudUser artist)
    {
        if (Ui.Runtime.Demo || Ui.Identity.User is not { } user || artist.Id <= 0 || artist.Id == user.Id || Ui.Runtime.Api.Session is not { } session ||
            !PendingFollows.Add((session, artist.Id))) return;
        RefreshFollowingButtons();
        try
        {
            await LoadFollowingAsync();
            if (Ui.Runtime.Api.Session != session || Ui.Runtime.IsDisposed) return;
            var following = !FollowingIds.Contains(artist.Id);
            await Ui.Runtime.Api.SetFollowingAsync(user.Id, artist.Id, following, Ui.Runtime.Lifetime.Token);
            if (Ui.Runtime.Api.Session != session || Ui.Runtime.IsDisposed) return;
            if (following) FollowingIds.Add(artist.Id); else FollowingIds.Remove(artist.Id);
            Ui.UpdateProfileFollow(user, artist, following);
            if (Ui.Library.LibraryPages.TryGetValue("following", out var list))
            {
                Ui.Library.Catalog.Store("following", LibraryItemRules.ChangeMembership(list, LibraryItemRules.ForUser(artist), following));
                if (Ui.Navigation.CurrentPage.Value == Page.LibraryFollowing) { Ui.LibraryView.State.Collection = Ui.Library.LibraryPages["following"]; Ui.Library.RenderLibrarySection(); }
                Ui.Library.RefreshOverviewSections();
            }
            Ui.Library.InvalidateLibrarySource("following");
            Ui.InvalidateFollowing();
            if (Ui.Navigation.CurrentPage.Value == Page.Feed) Ui.Runtime.Run(Ui.RefreshVisibleDataAsync);
            Ui.Navigation.Status.Value = following ? UiText.Format("profile.follow.added", artist.Username): UiText.Format("profile.follow.removed", artist.Username);
        }
        finally { PendingFollows.Remove((session, artist.Id)); if (!Ui.Runtime.IsDisposed) RefreshFollowingButtons(); }
    }
}
