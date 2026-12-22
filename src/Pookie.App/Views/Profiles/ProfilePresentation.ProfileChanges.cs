using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ProfilePresentation
{
    private void ObserveOwnLikes(LibraryPage? previous, LibraryPage updated)
    {
        var tracks = updated.Items.Select(item => item.Track).OfType<SoundCloudTrack>().ToArray();
        var playlists = updated.Items.Select(item => item.Playlist).OfType<SoundCloudPlaylist>().Select(item => item.Id);
        if (updated.NextHref == null)
        {
            // Only a complete list proves a previously observed item has disappeared.
            if (previous != null)
            {
                Ui.Social.LikedIds.ExceptWith(previous.Items.Where(item => item.Track != null).Select(item => item.Track!.Id));
                Ui.Social.LikedPlaylistIds.ExceptWith(previous.Items.Where(item => item.Playlist != null).Select(item => item.Playlist!.Id));
            }
            if (Ui.LibraryView.State.Likes != null) Ui.LibraryView.State.Likes = new(tracks, null);
        }
        Ui.Social.LikedIds.UnionWith(tracks.Select(track => track.Id));
        Ui.Social.LikedPlaylistIds.UnionWith(playlists);
        Ui.Social.UpdateLikeState(); Ui.Social.RefreshCollectionActions(); Ui.Home.RefreshHomeShortcuts();
    }

    internal void UpdateProfileMembership(long userId, UserSection section, LibraryItem item, bool included)
    {
        if (FindCachedProfile(userId) is not { } profile) return;
        var state = profile.State;
        if (state.Sections.TryGetValue(section, out var page))
            profile.State = state with { Sections = new(state.Sections) { [section] = LibraryItemRules.ChangeMembership(page, item, included) } };
        MarkProfileChanged(profile, section, patched: page != null);
    }

    private void MarkProfileChanged(CachedProfile profile, UserSection section, bool patched)
    {
        var previous = profile.Reads.GetValueOrDefault(section);
        profile.Reads[section] = previous with { Revision = previous.Revision + 1,
            Checked = patched ? previous.Checked : DateTimeOffset.MinValue };
        if (Ui.Navigation.CurrentPage.Value != Page.UserProfile || CachedProfile != profile || !VisibleProfileSections.Contains(section)) return;
        if (patched) RenderUserProfile();
        else Ui.Runtime.Run(RefreshVisibleProfileAsync);
    }

    internal void UpdateProfileRepost(long userId, LibraryItem item, bool reposted)
    {
        item = item with { ActivityType = item.Track != null ? "track-repost" : "playlist-repost",
            ActivityAt = DateTimeOffset.UtcNow.ToString("O") };
        UpdateProfileMembership(userId, UserSection.Reposts, item, reposted);
        UpdateProfileMembership(userId, UserSection.Overview, item, reposted);
    }

    internal void UpdateProfileFollow(SoundCloudUser owner, SoundCloudUser artist, bool following)
    {
        var delta = following ? 1 : -1;
        if (FindCachedProfile(owner.Id) is { } own)
        {
            var user = own.State.User;
            if (user.FollowingsCount is { } count)
                own.State = own.State with { User = user with { FollowingsCount = Math.Max(0, count + delta) } };
            UpdateProfileMembership(owner.Id, UserSection.Following, LibraryItemRules.ForUser(artist), following);
        }
        if (FindCachedProfile(artist.Id) is { } target)
        {
            var user = target.State.User;
            if (user.FollowersCount is { } count)
                target.State = target.State with { User = user with { FollowersCount = Math.Max(0, count + delta) } };
            UpdateProfileMembership(artist.Id, UserSection.Followers, LibraryItemRules.ForUser(owner), following);
        }
        if (Ui.Navigation.CurrentPage.Value == Page.UserProfile && (ProfileState?.User.Id == owner.Id || ProfileState?.User.Id == artist.Id))
            RenderUserProfile();
    }

    internal void UpdateProfileComment(long userId, SoundCloudTrack track, SoundCloudComment comment, bool posted)
    {
        if (FindCachedProfile(userId) is not { } profile) return;
        var page = profile.State.Comments;
        if (page != null)
        {
            var remaining = page.Comments.Where(entry => entry.Comment.Id != comment.Id);
            profile.State = profile.State with { Comments = page with {
                Comments = (posted ? remaining.Prepend(new(comment, track)) : remaining).ToArray() } };
        }
        MarkProfileChanged(profile, UserSection.Comments, patched: page != null);
    }

    internal void InvalidateProfilePlaylist(long playlistId)
    {
        // A playlist can appear on its owner's page and in other users' likes or reposts.
        var profiles = Ui.Navigation.NavigationHistory.Select(entry => entry.Snapshot?.UserProfile).Append(CachedProfile)
            .OfType<CachedProfile>().Distinct().ToArray();
        foreach (var profile in profiles)
        {
            var sections = profile.State.Sections.Where(pair => pair.Value.Items.Any(item => item.Playlist?.Id == playlistId))
                .Select(pair => pair.Key);
            if (profile.State.User.Id == Ui.Identity.User?.Id)
                sections = sections.Concat([UserSection.Overview, UserSection.Playlists, UserSection.Albums]);
            foreach (var section in sections.Distinct().ToArray())
                MarkProfileChanged(profile, section, patched: false);
        }
    }
}
