using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ProfilePresentation
{
    private long renderedUserSidebarId, renderedUserSidebarGeneration;

    private void RenderUserSidebar(UserProfileState state)
    {
        var likes = state.Sections.GetValueOrDefault(UserSection.Likes)?.Items;
        var followers = state.Sections.GetValueOrDefault(UserSection.Followers)?.Items;
        var following = state.Sections.GetValueOrDefault(UserSection.Following)?.Items;
        var likesPending = state.Loading.Contains(UserSection.Likes) && likes == null;
        var followersPending = state.Loading.Contains(UserSection.Followers) && followers == null;
        var followingPending = state.Loading.Contains(UserSection.Following) && following == null;
        UserLikesSection.IsVisible = likesPending || likes?.Any(UserItemVisible) == true;
        UserFollowersSection.IsVisible = followersPending || followers is { Length: > 0 };
        UserFollowingSection.IsVisible = followingPending || following is { Length: > 0 };
        SetUserLoading(UserLikesLoading, likesPending, LoadingRowStyle.Compact, 192);
        SetUserLoading(UserFollowersLoading, followersPending, LoadingRowStyle.Compact, AvatarGroup.GroupHeight);
        SetUserLoading(UserFollowingLoading, followingPending, LoadingRowStyle.Compact, 172);
        var sameUser = renderedUserSidebarId == state.User.Id && renderedUserSidebarGeneration == Ui.Navigation.NavigationGeneration;
        var updateLikes = !sameUser || !ReferenceEquals(likes, renderedUserLikes);
        var updateFollowers = !sameUser || !ReferenceEquals(followers, renderedUserFollowers);
        var updateFollowing = !sameUser || !ReferenceEquals(following, renderedUserFollowing);
        renderedUserSidebarId = state.User.Id; renderedUserSidebarGeneration = Ui.Navigation.NavigationGeneration;
        renderedUserLikes = likes; renderedUserFollowers = followers; renderedUserFollowing = following;
        if (updateLikes) UpdateSidebarLikes((likes ?? []).Where(UserItemVisible).Take(3), state.User.Id, sameUser);
        if (updateFollowers)
        {
            UserSidebarFollowers.Clear();
            foreach (var user in (followers ?? []).Select(item => item.User).OfType<SoundCloudUser>().Take(7))
            {
                var avatar = UserSidebarAvatar(user, AvatarGroup.AvatarSize - 6, state.User.Id);
                UserSidebarFollowers.AddAvatar(avatar, user.Username, () => Ui.Runtime.Run(() => OpenUserProfileAsync(user)));
            }
        }
        if (updateFollowing)
        {
            userSidebarFollowing.Clear();
            foreach (var user in (following ?? []).Select(item => item.User).OfType<SoundCloudUser>().Take(3))
            {
                var row = TrackButtons.Action(new Grid().Columns("40,*").Rows("Auto").Spacing(12).Children(
                    UserSidebarAvatar(user, 40, state.User.Id).Column(0),
                    new StackPanel().Vertical().Spacing(4).CenterVertical().Column(1).Children(
                        new TextBlock().Text(user.Username).FontSize(13).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis),
                        new TextBlock().Text(UiText.Join(" · ", new[] { user.FollowersCount is { } fans ? UiText.FollowerCount(fans) : null,
                            user.TrackCount is { } count ? UiText.TrackCount(count) : null }.Where(value => value != null))).FontSize(11).Foreground(ShellAppearance.Muted).TextTrimming(TextTrimming.CharacterEllipsis))),
                    () => Ui.Runtime.Run(() => OpenUserProfileAsync(user)), TrackButtons.Text, 52).Padding(0);
                ((FrameworkElement)row.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
                userSidebarFollowing.Add(row);
            }
        }
    }

    private void UpdateSidebarLikes(IEnumerable<LibraryItem> items, long profileId, bool sameView)
    {
        var oldTracks = UserSidebarRows.ToArray();
        var oldPlaylists = UserSidebarPlaylists.ToArray();
        var rows = new List<FrameworkElement>(3);
        UserSidebarRows.Clear();
        foreach (var item in items)
        {
            if (item.Track is { } track)
            {
                var row = oldTracks.FirstOrDefault(old => old.Track?.Id == track.Id) ??
                    Ui.Rows.CreateCompactTrackRow(value => Ui.Runtime.Run(() => PlayUserSidebarTrackAsync(value)));
                row.Root.Margin = new Thickness(-8, 0, -8, 0);
                if (OperatingSystem.IsLinux()) row.Root.CacheMode ??= new BitmapCache();
                Ui.Rows.BindCompactTrackRow(row, track); UserSidebarRows.Add(row); rows.Add(row.Root);
            }
            else if (item.Playlist != null)
            {
                var existing = sameView ? oldPlaylists.FirstOrDefault(row => row.Item == item) : null;
                rows.Add(existing?.Root ?? UserSidebarPlaylist(item, profileId));
            }
        }
        foreach (var row in oldTracks.Where(row => !UserSidebarRows.Contains(row)))
        {
            Ui.Rows.BindCompactTrackRow(row, null); Ui.RowState.CompactTrackRows.Remove(row); userSidebarLikes.Remove(row.Root);
        }
        foreach (var row in oldPlaylists.Where(row => !rows.Contains(row.Root)))
        {
            row.Overlay.Reset(); Ui.Artwork.Covers.ClearCardArtwork(row.Cover); UserSidebarPlaylists.Remove(row); userSidebarLikes.Remove(row.Root);
        }
        for (var i = 0; i < rows.Count; i++)
        {
            var root = rows[i];
            if (i < userSidebarLikes.Count && userSidebarLikes.Children[i] == root) continue;
            var wasVisible = root.Parent == userSidebarLikes;
            if (wasVisible) userSidebarLikes.Remove(root);
            var fadeIn = sameView && !wasVisible;
            if (fadeIn) { root.Opacity = 0; root.Transitions = [Transition.Create(UIElement.OpacityProperty, 160)]; }
            userSidebarLikes.Insert(i, root);
            if (fadeIn) root.Opacity = 1;
        }
    }

    internal void ClearUserSidebar()
    {
        foreach (var row in UserSidebarRows) { Ui.Rows.BindCompactTrackRow(row, null); Ui.RowState.CompactTrackRows.Remove(row); }
        ClearUserSidebarPlaylists();
        UserSidebarRows.Clear(); userSidebarLikes.Clear(); UserSidebarFollowers.Clear(); userSidebarFollowing.Clear();
        renderedUserSidebarId = renderedUserSidebarGeneration = 0;
        renderedUserLikes = renderedUserFollowers = renderedUserFollowing = null;
    }

    private FrameworkElement UserSidebarAvatar(SoundCloudUser user, int size, long profileId)
    {
        var image = Icons.Avatar(size);
        image.Source = Icons.Source("user-circle", ShellAppearance.MutedIcon);
        var generation = Ui.Navigation.NavigationGeneration;
        Ui.Runtime.Run(async () =>
        {
            var source = await Ui.Artwork.Loader.FetchImageAsync(user.AvatarUrl, Ui.Runtime.Lifetime.Token);
            if (IsUserProfileCurrent(profileId, generation) && source != null) image.Source = source;
        });
        return new Border().Width(size).Height(size).CornerRadius(size / 2d).ClipToBounds().Child(image);
    }

    private async Task PlayUserSidebarTrackAsync(SoundCloudTrack track)
    {
        if (ProfileState is not { } state) return;
        var key = $"user:{state.User.Id}:likes";
        if (Ui.Likes.IsCurrentTrack(track)) { await Ui.Playback.ToggleAsync(); return; }
        var data = state.Sections.GetValueOrDefault(UserSection.Likes);
        Ui.Queue.StartQueueContext(new(key, state.User.Username, UiText.Get("profile.likes.title"), data?.NextHref, LibraryCursor: true,
            Kind: Playback.PlaybackContextKind.Artist), data?.Items.Select(item => item.Track).OfType<SoundCloudTrack>().ToArray() ?? [track], track);
        await Ui.Playback.PlayAsync(track);
    }
}
