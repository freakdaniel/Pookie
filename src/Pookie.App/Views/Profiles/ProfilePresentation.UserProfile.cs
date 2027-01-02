using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.App.Playback;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ProfilePresentation
{
    internal CachedProfile? CachedProfile;

    internal UserProfileState? ProfileState
    {
        get => CachedProfile?.State;
        set
        {
            if (value == null) CachedProfile = null;
            else if (CachedProfile?.State.User.Id == value.User.Id) CachedProfile.State = value;
            else CachedProfile = new(value);
        }
    }

    private CachedProfile? FindCachedProfile(long userId) => CachedProfile?.State.User.Id == userId ? CachedProfile :
        Ui.Navigation.NavigationHistory.Select(entry => entry.Snapshot?.UserProfile).FirstOrDefault(profile => profile?.State.User.Id == userId);

    private UserSection[] VisibleProfileSections => SelectedSection.Value switch
    {
        UserSection.Overview => UserOverviewSources,
        UserSection.About => [UserSection.Tracks],
        _ => [SelectedSection.Value]
    };

    internal Task RefreshVisibleProfileAsync()
    {
        if (Ui.Runtime.IsDisposed || Ui.Navigation.CurrentPage.Value != Page.UserProfile || CachedProfile is not { } profile || Ui.Runtime.Api.Session == null || !Ui.Navigation.History.HasLoad)
            return Task.CompletedTask;
        var generation = Ui.Navigation.NavigationGeneration;
        var token = Ui.Navigation.History.Token;
        var stale = VisibleProfileSections.Where(section => !profile.State.Loading.Contains(section) &&
            (profile.FailedCursors.ContainsKey(section) ||
             DateTimeOffset.UtcNow - profile.Reads.GetValueOrDefault(section).Checked >= PageCoordinator.Freshness)).ToArray();
        var tasks = stale.Select(section => LoadUserSectionAsync(section, generation, token,
            profile.FailedCursors.GetValueOrDefault(section))).ToList();
        if (profile.MetadataGeneration != generation && DateTimeOffset.UtcNow - profile.MetadataChecked >= PageCoordinator.Freshness)
            tasks.Add(LoadUserMetadataAsync(profile.State.User.Id, generation, token));
        return Task.WhenAll(tasks);
    }
    internal readonly ObservableValue<UserSection> SelectedSection = new(UserSection.Overview);

    internal ScrollViewer? UserProfileScroll => SelectedSection.Value switch
    {
        UserSection.Overview => UserOverviewScroll,
        UserSection.About => UserAboutScroll,
        UserSection.Comments => UserCommentsScroll,
        UserSection.Tracks => UserTrackList.FindVisualChild<ScrollViewer>() as ScrollViewer,
        _ => UserCardGrid.FindVisualChild<ScrollViewer>() as ScrollViewer
    };

    private static readonly UserSection[] UserOverviewSources = [UserSection.Overview, UserSection.Tracks, UserSection.Likes, UserSection.Followers, UserSection.Following, UserSection.Comments];

    private static string UserSectionTitle(UserSection section) => section switch
    {
        UserSection.Overview => UiText.Get("library.overview"), UserSection.Tracks => UiText.Get("common.tracks"), UserSection.Albums => UiText.Get("library.albums"),
        UserSection.Playlists => UiText.Get("library.playlists"), UserSection.Reposts => UiText.Get("profile.reposts.title"), UserSection.Likes => UiText.Get("library.likes"),
        UserSection.About => UiText.Get("profile.about"), UserSection.Comments => UiText.Get("track.comments.heading"), UserSection.Followers => UiText.Get("profile.followers"), _ => UiText.Get("library.following")
    };

    private static string UserSectionApi(UserSection section) => section switch
    {
        UserSection.Overview => "activity", UserSection.Tracks => "tracks", UserSection.Albums => "albums", UserSection.Playlists => "playlists",
        UserSection.Reposts => "reposts", UserSection.Likes => "likes", UserSection.Followers => "followers",
        UserSection.Following => "following", UserSection.Comments => "comments", _ => throw new ArgumentOutOfRangeException(nameof(section))
    };

    private bool IsUserProfileCurrent(long id, long generation) => !Ui.Runtime.IsDisposed && Ui.Navigation.CurrentPage.Value == Page.UserProfile &&
        ProfileState?.User.Id == id && Ui.Navigation.NavigationGeneration == generation;

    internal Task OpenUserProfileAsync(SoundCloudUser user, UserSection section = UserSection.Overview)
    {
        if (user.Id <= 0) return Task.CompletedTask;
        var previous = FindCachedProfile(user.Id);
        return Ui.Navigation.PageCoordinator.LoadAsync(new(Page.UserProfile, Item: LibraryItemRules.ForUser(user), UserSection: section), async generation =>
        {
            SelectedSection.Value = section;
            CachedProfile = previous ?? new(new(user, [], [], [], []));
            var sections = VisibleProfileSections;
            var missing = sections.Where(source => source == UserSection.Comments ? CachedProfile.State.Comments == null : !CachedProfile.State.Sections.ContainsKey(source)).ToArray();
            // Reserve every pending section before the first frame, not one request at a time.
            ProfileState = CachedProfile.State with { Loading = [.. missing] };
            RenderUserProfile();
            var token = Ui.Navigation.History.Token;
            if (Ui.Runtime.Demo && Ui.Runtime.Api.Session == null) { ProfileState = ProfileState with { Loading = [], MetadataLoading = false, MetadataError = UiText.Get("profile.signInPrompt") }; RenderUserProfile(); return; }
            var tasks = new List<Task>();
            if (ProfileState.MetadataLoading || ProfileState.MetadataError.Length > 0 || !ProfileState.LinksLoaded) tasks.Add(LoadUserMetadataAsync(user.Id, generation, token));
            tasks.Add(RefreshVisibleProfileAsync());
            foreach (var source in missing) tasks.Add(LoadUserSectionAsync(source, generation, token, scheduled: true));
            Ui.Runtime.Run(Ui.Social.LoadFollowingAsync);
            await Task.WhenAll(tasks);
        });
    }

    private async Task LoadUserMetadataAsync(long id, long generation, CancellationToken token)
    {
        var profile = CachedProfile!;
        profile.MetadataGeneration = generation;
        var checkedAt = DateTimeOffset.MinValue;
        try
        {
            var followersRevision = CachedProfile!.Reads.GetValueOrDefault(UserSection.Followers).Revision;
            var followingRevision = CachedProfile.Reads.GetValueOrDefault(UserSection.Following).Revision;
            var user = await Ui.Runtime.Api.GetUserAsync(id, token);
            if (!IsUserProfileCurrent(id, generation)) return;
            if (followersRevision != CachedProfile!.Reads.GetValueOrDefault(UserSection.Followers).Revision)
                user = user with { FollowersCount = CachedProfile.State.User.FollowersCount };
            if (followingRevision != CachedProfile.Reads.GetValueOrDefault(UserSection.Following).Revision)
                user = user with { FollowingsCount = CachedProfile.State.User.FollowingsCount };
            checkedAt = DateTimeOffset.UtcNow;
            ProfileState = ProfileState! with { User = user, MetadataLoading = false, MetadataError = "" };
            RenderUserProfile();
            try
            {
                var links = await Ui.Runtime.Api.GetUserLinksAsync(id, token);
                if (!IsUserProfileCurrent(id, generation)) return;
                if (!profile.State.LinksLoaded || !profile.State.Links.SequenceEqual(links))
                { ProfileState = profile.State with { Links = links, LinksLoaded = true }; RenderUserProfile(); }
            }
            catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or TimeoutException or OperationCanceledException) { }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or TimeoutException or OperationCanceledException)
        {
            if (!IsUserProfileCurrent(id, generation)) return;
            var state = profile.State;
            if (!state.MetadataLoading && state.MetadataError.Length == 0) return;
            ProfileState = state with { MetadataLoading = false, MetadataError = WindowFeedback.FriendlyError(error).TrimEnd('.') };
            RenderUserProfile();
        }
        finally
        {
            if (IsUserProfileCurrent(id, generation))
            {
                profile.MetadataChecked = checkedAt;
                profile.MetadataGeneration = -1;
            }
        }
    }

    private async Task LoadUserSectionAsync(UserSection section, long generation, CancellationToken token, string? cursor = null, bool scheduled = false)
    {
        if (ProfileState is not { } state || !scheduled && state.Loading.Contains(section)) return;
        var id = state.User.Id;
        var pending = new HashSet<UserSection>(state.Loading) { section };
        var errors = new Dictionary<UserSection, string>(state.Errors); errors.Remove(section);
        ProfileState = state with { Loading = pending, Errors = errors }; RenderUserProfile();
        var profile = CachedProfile!;
        var read = profile.Reads.GetValueOrDefault(section);
        try
        {
            // A refresh replaces the loaded prefix atomically, including removals.
            // Keep the old rows and cursor on screen until every page is available.
            var music = profile.Music(section);
            // Publish partial search results in batches instead of rebuilding the grid on every page.
            var pagesToRead = cursor == null ? Math.Max(1, read.Pages) : music?.ReadAll == true ? 5 : 1;
            var next = cursor;
            var cursors = new HashSet<string>();
            var items = new List<LibraryItem>();
            var comments = new List<UserComment>();
            if (cursor != null)
            {
                if (section == UserSection.Comments) comments.AddRange(state.Comments?.Comments ?? []);
                else items.AddRange(state.Sections.GetValueOrDefault(section)?.Items ?? []);
                cursors.Add(cursor);
            }
            var pagesRead = cursor == null ? 0 : read.Pages;
            var incomplete = false;
            for (int i = 0; i < pagesToRead; i++)
            {
                if (section == UserSection.Comments)
                {
                    var result = await Ui.Runtime.Api.GetUserCommentsAsync(id, next, token);
                    comments.AddRange(result.Comments);
                    next = next != null && result.Comments.Length == 0 ? null : result.NextHref;
                }
                else
                {
                    var result = await Ui.Runtime.Api.GetUserSectionAsync(id, UserSectionApi(section), next, token,
                        publicTrackCount: Ui.Identity.User?.Id == id ? null : state.User.TrackCount ?? 0,
                        publicPlaylistCount: Ui.Identity.User?.Id == id ? null : state.User.PlaylistCount ?? 0);
                    incomplete |= result.RegionalLookupFailed;
                    items.AddRange(result.Items);
                    next = music == null && next != null && result.Items.Length == 0 ? null : result.NextHref;
                }
                if (!IsUserProfileCurrent(id, generation)) return;
                // A confirmed write during this read takes precedence over an older response.
                if (profile.Reads.GetValueOrDefault(section).Revision != read.Revision) return;
                if (incomplete && state.Sections.ContainsKey(section))
                {
                    profile.FailedCursors[section] = cursor;
                    return;
                }
                pagesRead++;
                if (next == null || !cursors.Add(next) || (cursor != null && music?.HasRead(next) == true))
                {
                    next = null;
                    break;
                }
                if (cursor != null && music?.ReadAll != true) break;
            }
            if (section == UserSection.Comments)
                ProfileState = profile.State with { Comments = new(comments.DistinctBy(entry => entry.Comment.Id).ToArray(), next) };
            else
            {
                music?.RecordPages(cursor, cursors, next);
                var pages = new Dictionary<UserSection, LibraryPage>(profile.State.Sections);
                var previous = pages.GetValueOrDefault(section);
                var updated = items.DistinctBy(item => item.Key).ToArray();
                pages[section] = new(previous != null && previous.Items.SequenceEqual(updated) ? previous.Items : updated, next);
                if (section == UserSection.Likes && Ui.Identity.User?.Id == id)
                    ObserveOwnLikes(previous, pages[section]);
                ProfileState = profile.State with { Sections = pages };
            }
            if (incomplete) profile.FailedCursors[section] = cursor;
            else profile.FailedCursors.Remove(section);
            profile.Reads[section] = read with { Pages = pagesRead, Checked = cursor == null ? DateTimeOffset.UtcNow : read.Checked };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or TimeoutException or OperationCanceledException)
        {
            if (!IsUserProfileCurrent(id, generation)) return;
            if (profile.Reads.GetValueOrDefault(section).Revision != read.Revision) return;
            // The next active-window refresh retries this exact page without moving existing rows.
            profile.FailedCursors[section] = cursor;
            if (section == UserSection.Comments ? state.Comments != null : state.Sections.ContainsKey(section)) return;
            errors = new(ProfileState!.Errors) { [section] = WindowFeedback.FriendlyError(error).TrimEnd('.') };
            ProfileState = ProfileState with { Errors = errors };
        }
        finally
        {
            if (IsUserProfileCurrent(id, generation))
            {
                pending = [.. ProfileState!.Loading]; pending.Remove(section);
                ProfileState = ProfileState with { Loading = pending }; RenderUserProfile();
                if (profile.Reads.GetValueOrDefault(section).Revision != read.Revision && VisibleProfileSections.Contains(section))
                    Ui.Runtime.Run(RefreshVisibleProfileAsync);
            }
        }
    }

    internal Task OpenUserSectionAsync(UserSection section) => ProfileState is { } state && SelectedSection.Value != section
        ? OpenUserProfileAsync(state.User, section) : Task.CompletedTask;

    internal void CheckUserProfileEnd()
    {
        if (Ui.Navigation.CurrentPage.Value == Page.UserProfile && SelectedSection.Value == UserSection.Overview) RefreshUserBiographyOverflow();
        if (Ui.Navigation.CurrentPage.Value != Page.UserProfile || SelectedSection.Value is UserSection.About ||
            ProfileState is not { } state || Ui.Navigation.History.Current.Pending) return;
        if (SelectedSection.Value == UserSection.Overview && !UserPublicationHost.IsReady) return;
        var section = SelectedSection.Value;
        var cursor = section == UserSection.Comments ? state.Comments?.NextHref : state.Sections.GetValueOrDefault(section)?.NextHref;
        if (state.Loading.Contains(section) || cursor == null || CachedProfile!.FailedCursors.ContainsKey(section)) return;
        if (CachedProfile.Music(section)?.ReadAll != true &&
            (UserProfileScroll is not { ViewportHeight: > 0 } scroll ||
             SmoothScroll.Maximum(scroll) - scroll.VerticalOffset > Math.Max(160, scroll.ViewportHeight * .5))) return;
        Ui.Runtime.Run(() => LoadUserSectionAsync(section, Ui.Navigation.NavigationGeneration, Ui.Navigation.History.Token, cursor));
    }

    internal LibraryPage? UserMusicPage
    {
        get
        {
            var section = SelectedSection.Value;
            var page = ProfileState?.Sections.GetValueOrDefault(section);
            return page == null ? null : CachedProfile!.Music(section)?.Project(page) ?? page;
        }
    }

    internal Task PlayUserTrackAsync(SoundCloudTrack track) =>
        Ui.Navigation.CurrentPage.Value == Page.UserProfile && ProfileState is { } state
            ? PlayProfileTrackAsync(state.User, SelectedSection.Value, UserMusicPage, track, CachedProfile?.Music(SelectedSection.Value)?.Filter)
            : Task.CompletedTask;

    internal async Task PlayProfileTrackAsync(SoundCloudUser user, UserSection source, LibraryPage? items, SoundCloudTrack track, string? filter = null)
    {
        var key = $"user:{user.Id}:{UserSectionApi(source)}";
        if (Ui.Likes.IsCurrentTrack(track)) { await Ui.Playback.ToggleAsync(); return; }
        Ui.Queue.StartQueueContext(new(key, user.Username, UiText.Get("queue.source.profile"), items?.NextHref,
            LibraryCursor: true, Kind: PlaybackContextKind.Artist, Filter: filter), items?.Items.Select(item => item.Track).OfType<SoundCloudTrack>().ToArray() ?? [track], track);
        await Ui.Playback.PlayAsync(track);
    }

    internal async Task SeekUserTrackAsync(SoundCloudTrack track, double fraction)
    {
        if (Ui.PlaybackState.CurrentTrack?.Id != track.Id) await PlayUserTrackAsync(track);
        await Ui.Rows.SeekLikedTrackAsync(track, fraction);
    }
}
