using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ProfilePresentation
{
    internal void ShowUserProfileError(string message)
    { UserNotice.Text = message.TrimEnd('.'); UserNotice.IsVisible = true; }

    internal void RefreshUserProfilePlayback()
    {
        Ui.RefreshFeedPlayback();
        foreach (var row in UserSidebarPlaylists) RefreshUserSidebarPlaylist(row);
        foreach (var (item, icon) in userPlaylistPlayIcons)
            icon.Source = Icons.Source(Ui.Queue.State.Context?.Key == item.Key && Ui.PlaybackState.IsPlaying.Value ? "pause-solid" : "play-solid", TrackButtons.OnSurface);
    }

    internal void RenderUserProfile()
    {
        if (Ui.Navigation.CurrentPage.Value != Page.UserProfile || ProfileState is not { } state) return;
        var user = state.User; var section = SelectedSection.Value;
        UserName.Text = user.Username; UserVerified.IsVisible = user.IsVerified;
        UserArtistPro.IsVisible = user.HasArtistPro;
        UserCountryFlagImage.Source = Icons.CountryFlag(user.CountryCode);
        UserCountryFlag.IsVisible = UserCountryFlagImage.Source != null;
        if (UserCountryFlag.IsVisible) UserCountryFlag.Hint(UserLocation(user));
        UserFullName.Text = user.FullName ?? ""; UserFullName.IsVisible = !string.IsNullOrWhiteSpace(user.FullName) && user.FullName != user.Username;
        UserFollowerCount.Text = UserMetricCount(user.FollowersCount);
        UserFollowingCount.Text = UserMetricCount(user.FollowingsCount);
        UserTrackCount.Text = UserMetricCount(user.TrackCount);
        UserCopy.IsEnabled = UserOpen.IsEnabled = ShareContent.TrackLink(user.PermalinkUrl) != null;
        var hasTracks = user.TrackCount is > 0 || user.TrackCount == null && state.Sections.GetValueOrDefault(UserSection.Tracks)?.Items.Any(item => item.Track != null) == true;
        if (UserTracksCounter.IsVisible != hasTracks)
        {
            UserTracksCounter.IsVisible = hasTracks;
            UserCounters.Columns(hasTracks ? "*,*,*" : "*,*");
        }
        UserOverviewScroll.IsVisible = section == UserSection.Overview;
        UserAboutScroll.IsVisible = section == UserSection.About;
        UserCommentsScroll.IsVisible = section == UserSection.Comments;
        UserTrackList.IsVisible = section == UserSection.Tracks;
        UserCardGrid.IsVisible = section is not (UserSection.Overview or UserSection.About or UserSection.Tracks or UserSection.Comments);
        UserDescription.Text = string.IsNullOrWhiteSpace(user.Description) ? UiText.Get("profile.bio.empty") : user.Description;
        UserSidebarBiography.Text = user.Description ?? "";
        UserSidebarAboutSection.IsVisible = !string.IsNullOrWhiteSpace(user.Description);
        UserBioHeading.IsVisible = UserSidebarAboutSection.IsVisible;
        RefreshUserBiographyOverflow();
        userAboutDetails.Text = string.Join("\n", new[] { user.FullName, UserLocation(user) }.Where(value => !string.IsNullOrWhiteSpace(value)));
        userAboutDetails.IsVisible = userAboutDetails.Text.Length > 0;
        var raw = state.Sections.GetValueOrDefault(section);
        var music = CachedProfile!.Music(section);
        var data = UserMusicPage;
        var incomplete = music?.ReadAll == true && raw?.NextHref != null;
        var failed = incomplete && CachedProfile.FailedCursors.ContainsKey(section) && !state.Loading.Contains(section);
        RenderSectionBar(section, user.Username, state.Loading.Contains(section) || incomplete && !failed);
        var visibleItems = (data?.Items ?? []).Where(UserItemVisible).ToArray();
        var itemCount = section == UserSection.Comments ? state.Comments?.Comments.Length ?? 0 : visibleItems.Length;
        var hasPage = section == UserSection.Comments ? state.Comments != null : data != null;
        UserNotice.Text = failed ? UiText.Get("profile.filter.incomplete") :
            hasPage ? "" : state.Errors.GetValueOrDefault(section) ?? state.MetadataError;
        UserNotice.IsVisible = UserNotice.Text.Length > 0;
        var pending = state.Loading.Contains(section) && !hasPage || incomplete && !failed && itemCount == 0;
        UserSectionLoading.Root.IsVisible = section is not (UserSection.Overview or UserSection.About);
        UserSectionLoading.Skeleton.TextOnly = section == UserSection.Comments;
        SetUserLoading(UserSectionLoading, pending && itemCount == 0 && UserSectionLoading.Root.IsVisible,
            section == UserSection.Tracks ? LoadingRowStyle.Waveform : section == UserSection.Comments ? LoadingRowStyle.Compact : LoadingRowStyle.CardRow, 440);
        userEmpty.IsVisible = !pending && section is not (UserSection.Overview or UserSection.About) && itemCount == 0 && !UserNotice.IsVisible;
        userEmpty.Text = music?.Searching == true ? UiText.Get("collection.filter.empty") : section switch
        {
            UserSection.Tracks => UiText.Get("profile.tracks.empty"), UserSection.Albums => UiText.Get("profile.albums.empty"),
            UserSection.Playlists => UiText.Get("profile.playlists.empty"), UserSection.Reposts => UiText.Get("profile.reposts.empty"),
            UserSection.Comments => UiText.Get("profile.comments.empty"),
            UserSection.Likes => UiText.Get("profile.likes.empty"), UserSection.Followers => UiText.Get("profile.followers.empty"), _ => UiText.Get("profile.following.empty")
        };
        if (section == UserSection.Tracks)
            Ui.Lists.SetPageItems(UserTrackList, visibleItems.Select(item => item.Track).OfType<SoundCloudTrack>(), LoadingRowStyle.Waveform);
        else if (UserCardGrid.IsVisible) Ui.Lists.SetPageItems(UserCardGrid, visibleItems, LoadingRowStyle.Card);
        if (section == UserSection.Overview)
        {
            RenderUserOverview(state);
            SetUserLoading(UserOverviewLoading, pending && Ui.Lists.PageItems[UserPublicationList].DataCount == 0,
                LoadingRowStyle.Waveform, TrackRowLayout.Stride * 2);
            RenderUserSidebar(state); Ui.Runtime.Run(Ui.Social.LoadUserPlaylistActionsAsync);
        }
        RenderUserComments(state); RenderUserLinks(state);
        Ui.Social.RefreshFollowingButtons(); LoadUserArtwork(state.User);
    }

    private void RefreshUserBiographyOverflow()
    {
        if (UserSidebarBiography.ActualWidth <= 0 || !UserSidebarAboutSection.IsVisible) return;
        var clipped = UserSidebarBiography.ExtentHeight > 180 + .5;
        UserBioMore.IsVisible = clipped;
    }

    private static string UserMetricCount(long? count) => count switch
    {
        null => "—", >= 1_000_000 => (count.Value / 1_000_000d).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "M",
        >= 1_000 => (count.Value / 1_000d).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "K", _ => count.Value.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)
    };

    private static string UserLocation(SoundCloudUser user)
    {
        var country = user.CountryCode;
        if (!string.IsNullOrWhiteSpace(country))
            try { country = new System.Globalization.RegionInfo(country).DisplayName; } catch (ArgumentException) { }
        return string.Join(", ", new[] { user.City, country }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    private LibraryPage? renderedActivityPage;

    private void RenderUserOverview(UserProfileState state)
    {
        var activity = state.Sections.GetValueOrDefault(UserSection.Overview);
        if (renderedUserId != state.User.Id || renderedUserPublicationGeneration != Ui.Navigation.NavigationGeneration) ClearUserOverview();
        if (renderedUserId != state.User.Id || !ReferenceEquals(activity, renderedActivityPage))
        {
            var entries = (activity?.Items ?? []).Where(item => (item.Track != null || item.Playlist != null) && UserItemVisible(item));
            renderedUserId = state.User.Id; renderedUserPublicationGeneration = Ui.Navigation.NavigationGeneration;
            renderedActivityPage = activity;
            Ui.Lists.SetPageItems(UserPublicationList, entries, LoadingRowStyle.Waveform);
        }
        userActivityEmpty.IsVisible = Ui.Lists.PageItems[UserPublicationList].DataCount == 0 &&
            !state.Loading.Contains(UserSection.Overview) && !state.Errors.ContainsKey(UserSection.Overview);
    }

    internal void ClearUserOverview()
    {
        Ui.Lists.SetPageItems(UserPublicationList, Array.Empty<LibraryItem>(), LoadingRowStyle.Waveform);
        foreach (var host in UserPublicationViews.Keys) ClearUserPublication(host);
        userActivityEmpty.IsVisible = false;
        renderedActivityPage = null; renderedUserId = 0;
    }

    private void RenderUserLinks(UserProfileState state)
    {
        if (ReferenceEquals(renderedUserLinks, state.Links)) return;
        renderedUserLinks = state.Links; UserAboutLinks.Clear(); UserSidebarLinks.Clear();
        UserSidebarLinks.IsVisible = state.Links.Length > 0;
        var icons = new Dictionary<string, List<Image>>();
        foreach (var host in new[] { UserAboutLinks, UserSidebarLinks })
            foreach (var link in state.Links)
            {
                var uri = new Uri(link.Url);
                var label = string.IsNullOrWhiteSpace(link.Title) ? uri.Host : link.Title;
                var text = new TextBlock().Text(label!).FontSize(14).Foreground(Color.FromRgb(166, 195, 246)).TextTrimming(TextTrimming.CharacterEllipsis);
                var icon = Icons.View("globe", 14).StretchMode(Stretch.UniformToFill);
                var origin = uri.GetLeftPart(UriPartial.Authority);
                if (!icons.TryGetValue(origin, out var siteIcons)) icons[origin] = siteIcons = [];
                siteIcons.Add(icon);
                var thumbnail = new Border().Width(14).Height(14).CornerRadius(7).ClipToBounds().Child(icon).CenterVertical().Column(0);
                host.Add(TrackButtons.Action(new Grid().Columns("20,*").Rows("Auto").Spacing(8).Children(thumbnail, text.Column(1)),
                    () => Ui.OpenExternalUrl(link.Url, () => ShowUserProfileError(UiText.Get("links.openFailed"))), TrackButtons.Text, 32).Padding(0).Left());
            }
        if (icons.Count > 0) Ui.Runtime.Run(() => LoadUserLinkIconsAsync(state.Links, icons));
    }

    private async Task LoadUserLinkIconsAsync(UserWebProfile[] links, Dictionary<string, List<Image>> icons)
    {
        var loader = Ui.Artwork.Favicons;
        using var gate = new SemaphoreSlim(4);
        await Task.WhenAll(icons.Take(32).Select(async site =>
        {
            try
            {
                await gate.WaitAsync(Ui.Runtime.Lifetime.Token);
                try
                {
                    if (Ui.Runtime.IsDisposed || !ReferenceEquals(renderedUserLinks, links)) return;
                    var source = await loader.LoadAsync(new Uri(site.Key), Ui.Runtime.Lifetime.Token);
                    if (source == null || Ui.Runtime.IsDisposed || !ReferenceEquals(renderedUserLinks, links)) return;
                    foreach (var icon in site.Value) icon.Source = source;
                }
                finally { gate.Release(); }
            }
            catch (OperationCanceledException) { }
            catch (Exception error) when (error is HttpRequestException or IOException or ArgumentException or NotSupportedException) { }
        }));
    }

    internal void ResetUserLoading()
    {
        if (boundMusic != null && musicDebounce.Pending) boundMusic.Filter = MusicFilter.Text;
        boundMusic = null;
        musicDebounce.Cancel();
        musicActivity.SetLoading(false);
        foreach (var view in new[] { UserOverviewLoading, UserSectionLoading, UserLikesLoading, UserFollowersLoading, UserFollowingLoading, UserCommentsLoading })
            view.SetLoading(false);
        if (!UserArtworkReady) Ui.Artwork.Covers.StopCardArtwork(UserAvatar);
    }

    private static void SetUserLoading(LibraryLoadingView view, bool loading, LoadingRowStyle style, double height)
    {
        view.SetLoading(loading);
        if (!loading) return;
        view.Skeleton.ConfigureLoadingRow(TrackRowLayout.CoverSize, 3, style);
        view.Skeleton.Height = height;
    }

    // Keep decoded hero images across navigation; the disk cache also survives restarts.
    internal readonly Storage.AsyncResourceCache<string, ImageSource> UserHeroImages = new(64, ArtworkLoader.ArtworkCacheBudget, ArtworkLoader.ArtworkBytes);

    internal Task<ImageSource?> UserHeroImageAsync(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return Task.FromResult<ImageSource?>(null);
        return UserHeroImages.GetAsync(url, () => Ui.Artwork.Loader.FetchImageAsync(url, Ui.Runtime.Lifetime.Token, maximumSide: 2048), Ui.Runtime.Lifetime.Token);
    }

    private void LoadUserArtwork(SoundCloudUser user)
    {
        var key = (user.Id, user.AvatarUrl, user.BannerUrl);
        if (UserArtworkKey == key && userArtworkGeneration == Ui.Navigation.NavigationGeneration) return;
        if (UserArtworkKey.Id != user.Id || UserArtworkKey.Avatar != user.AvatarUrl)
        { UserAvatar.Opacity = 0; Ui.Artwork.Covers.SetCardArtwork(UserAvatar, null, user.AvatarUrl, "user-circle"); UserHeader.Reset(); }
        else if (UserArtworkKey.Banner != user.BannerUrl) UserHeader.SetBanner(null);
        UserArtworkKey = key; UserArtworkReady = false;
        var generation = userArtworkGeneration = Ui.Navigation.NavigationGeneration;
        var avatarTask = UserHeroImageAsync(user.AvatarUrl);
        var bannerTask = UserHeroImageAsync(user.BannerUrl);
        Ui.Runtime.Run(async () =>
        {
            await Task.WhenAll(LoadAvatar(), LoadBanner());
            if (IsUserProfileCurrent(user.Id, generation) && UserArtworkKey == key) UserArtworkReady = true;

            async Task LoadAvatar()
            {
                var avatar = await avatarTask;
                if (!IsUserProfileCurrent(user.Id, generation) || UserArtworkKey != key) return;
                Ui.Artwork.Covers.SetCardArtwork(UserAvatar, avatar, user.AvatarUrl, "user-circle", finished: true); UserAvatar.Opacity = 1;
                if (avatar == null) return;
                var palette = await Ui.Artwork.PlayerPalettes.GetValue(avatar, image => Task.Run(() => PlayerPalette.FromArtwork(image), Ui.Runtime.Lifetime.Token));
                if (IsUserProfileCurrent(user.Id, generation) && UserArtworkKey == key) UserHeader.SetPalette(palette);
            }
            async Task LoadBanner()
            {
                var banner = await bannerTask;
                if (IsUserProfileCurrent(user.Id, generation) && UserArtworkKey == key) UserHeader.SetBanner(banner);
            }
        });
    }
}
