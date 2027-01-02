using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyUserProfilesAsync()
    {
        try
        {
            _playback.PollTimer.Stop(); Window.WindowSize = WindowSize.Resizable(1160, 900, minWidth: 1000, minHeight: 680);
            VerifySmoothBackgroundGradients();
            var fixture = new UserProfileFixture();
            _runtime.Api.Session = new("fixture", "fixture-token", "Test"); _runtime.Api.BrowserTransport = fixture;
            _identity.User = new() { Id = 42, Username = "Мой профиль" }; _identity.SignedIn.Value = true; _social.FollowingReady = false;
            _profiles.UserDescriptionLinks.LoadIcon = null;
            _profiles.UserBioLinks.LoadIcon = null;
            _artwork.DescriptionFavicons = new(_runtime.ImageDiskCache, new UserFaviconFixtureHandler(ArtworkFixtureBitmap(32)));
            var customArt = TrackArtFixture();
            _artwork.Loader.TrackArtRequests[fixture.Tracks[0].TrackArtUrl!] = Task.FromResult<ImageSource?>(customArt);
            foreach (var track in fixture.Tracks)
            {
                _artwork.Loader.LibraryCoverCache[track.Id] = ImageSource.FromBgraPixels(1, 1, [160, 120, 75, 255]);
                _rows.WaveformRequests[track.WaveformUrl!] = Task.FromResult<float[]?>(Enumerable.Range(0, 240).Select(i => (float)(.2 + .7 * Math.Abs(Math.Sin(i * .27)))).ToArray());
            }
            await _runtime.ImageDiskCache.WriteAsync(fixture.User.AvatarUrl!, ArtworkFixtureBitmap(128), _runtime.Lifetime.Token);
            await _runtime.ImageDiskCache.WriteAsync(fixture.User.BannerUrl!, ArtworkFixtureBitmap(500), _runtime.Lifetime.Token);
            await _account.ShowWorkspaceAsync();
            var original = _playbackState.CurrentTrack?.Id;
            fixture.ActivityHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.SidebarHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var bannerHold = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _profiles.UserHeroImages[fixture.User.BannerUrl!] = bannerHold.Task;
            var opening = _library.OpenLibraryItemAsync(LibraryItemRules.ForUser(fixture.User with { Username = "Неполное имя", FollowersCount = null }));
            await WaitForLikedLayoutAsync(() => _profiles.UserOverviewLoading.Loading && _profiles.UserOverviewLoading.Skeleton.Running &&
                _profiles.UserOverviewLoading.Root.ActualWidth > 300 && _profiles.UserCommentsLoading.Loading && _profiles.UserHeader.Backdrop.Target != PlayerPalette.Neutral && !_profiles.UserHeader.Backdrop.Running);
            if (_profiles.UserOverviewLoading.Skeleton.Bounds.Right >= _profiles.UserCounters.Bounds.X ||
                _profiles.UserOverviewLoading.Skeleton.Bounds.Y <= _profiles.UserTabs.Bounds.Bottom || _profiles.UserBanner.Source != null ||
                _profiles.UserCommentsLoading.Skeleton.Bounds.X != _profiles.UserCounters.Bounds.X || _profiles.UserSectionLoading.Root.IsVisible)
                throw new InvalidOperationException("Profile loading crossed columns/headings or hid its avatar palette behind a pending banner");
            var headerHeight = _profiles.UserHero.ActualHeight;
            CaptureUiPreview("user-profile-loading");
            fixture.ActivityHold.SetResult();
            await WaitForLikedLayoutAsync(() => _profiles.UserPublicationRows.Count == 2 && !_profiles.UserOverviewLoading.Loading && _profiles.UserOverviewBody.Opacity > 0 && _profiles.UserOverviewBody.Opacity < 1);
            if (!_profiles.UserCommentsLoading.Loading || !_profiles.UserLikesLoading.Loading)
                throw new InvalidOperationException("Activity response prematurely completed unrelated sidebar loaders");
            CaptureUiPreview("user-profile-activity-reveal");
            fixture.SidebarHold.SetResult(); await opening;
            await WaitForLikedLayoutAsync(() => !_profiles.UserOverviewLoading.Skeleton.IsVisible && !_profiles.UserCommentsLoading.Skeleton.IsVisible);
            var timeline = Enumerable.Range(0, _profiles.UserPublicationList.ItemsSource.Count).Select(_profiles.UserPublicationList.ItemsSource.GetItem).Cast<LibraryItem>().ToArray();
            if (timeline.Length != 3 || timeline[0].Track?.Id != fixture.Tracks[0].Id ||
                timeline[1].Playlist?.Id != 101 || timeline[2].Track?.Id != fixture.Tracks[1].Id || _profiles.UserSidebarComments.Children.Count != 3)
                throw new InvalidOperationException("Recent activity must list publications and reposts in stream order, with comments in the sidebar.");
            var sidebarRow = _profiles.UserSidebarRows.Single(); _profiles.RenderUserProfile();
            if (!ReferenceEquals(sidebarRow, _profiles.UserSidebarRows.Single())) throw new InvalidOperationException("An unrelated profile render rebuilt ready sidebar rows");
            CaptureUiPreview("user-profile-avatar-gradient");
            bannerHold.SetResult(ArtworkLoader.PrepareImage(ArtworkFixtureBitmap(500)));
            await WaitForLikedLayoutAsync(() => _profiles.UserHeader.Revealing && _profiles.UserHeader.BannerOpacity > 0 && _profiles.UserHeader.BannerOpacity < 1);
            if (Math.Abs(_profiles.UserHero.ActualHeight - headerHeight) > .5) throw new InvalidOperationException("A banner response changed the hero geometry");
            CaptureUiPreview("user-profile-banner-reveal");
            await WaitForLikedLayoutAsync(() => !_profiles.UserHeader.Revealing && _profiles.UserHeader.BannerOpacity > .999);
            fixture.ActivityHold = fixture.SidebarHold = null;
            await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.UserProfile && _profiles.ProfileState is { MetadataLoading: false } &&
                _profiles.UserHero.ActualHeight > 200 && _profiles.UserArtworkReady && !_navigation.NavigationHistory[_pages.NavigationIndex].Pending);
            if (_profiles.UserName.Text != fixture.User.Username || _profiles.UserPublicationRows.Count != 2 || _profiles.UserPublications.Count != 3 || _profiles.UserSidebarRows.Count != 1 || _profiles.UserSidebarFollowers.Children.Count != 7 || !_profiles.UserBioLinks.Links.Any() || !_profiles.UserVerified.IsVisible || _playbackState.CurrentTrack?.Id != original || _profiles.UserFollowerCount.Text != "321")
                throw new InvalidOperationException($"Profile metadata, overview rows, counts, verification or navigation without playback failed: name={_profiles.UserName.Text}, tracks={_profiles.UserPublicationRows.Count}, publications={_profiles.UserPublications.Count}, sidebar={_profiles.UserSidebarRows.Count}, followers={_profiles.UserSidebarFollowers.Children.Count}, verified={_profiles.UserVerified.IsVisible}, followerCount={_profiles.UserFollowerCount.Text}, offset={_shellControls.ShellScroll.VerticalOffset}, innerOffset={_profiles.UserOverviewScroll.VerticalOffset}, hostReady={_profiles.UserPublicationHost.IsReady}.");
            if (_profiles.UserPublications.Any(entry => entry.Root is not Grid) || _profiles.UserPublications.Any(entry => entry.Item.Playlist is { TrackCount: 0 }))
                throw new InvalidOperationException("Activity kept a card background or an empty playlist");
            await VerifyUserHeaderGlassAsync();
            await VerifyUserProfileBadgesAsync();
            await VerifyUserLinkFaviconsAsync();
            await WaitForLikedLayoutAsync(() => _profiles.UserPublicationRows.Any(row => row.Track?.Id == fixture.Tracks[0].Id && ReferenceEquals(row.TrackArt.Source, customArt)));
            await WaitForLikedLayoutAsync(() => _profiles.UserSidebarBiography.ActualWidth > 100 && _profiles.UserBioHeading.IsVisible && !_profiles.UserBioMore.IsVisible && _profiles.UserSidebarComments.Children.Count == 3);
            _profiles.ProfileState = _profiles.ProfileState! with { User = _profiles.ProfileState.User with { Description = string.Join("\n", Enumerable.Repeat("Длинное описание профиля с музыкой и историями", 32)) } };
            _profiles.RenderUserProfile();
            await WaitForLikedLayoutAsync(() => _profiles.UserBioHeading.IsVisible && _profiles.UserBioMore.IsVisible && _profiles.UserSidebarBiography.ExtentHeight > 180);
            CaptureUiPreview("user-profile-long-bio");
            _profiles.ProfileState = _profiles.ProfileState with { User = fixture.User }; _profiles.RenderUserProfile();
            await WaitForLikedLayoutAsync(() => _profiles.UserBioHeading.IsVisible && !_profiles.UserBioMore.IsVisible);
            await WaitForLoginFrameAsync(); CaptureUiPreview("user-profile-overview");
            foreach (var width in new[] { 1000, VerificationWindowWidth(1600), 1160 })
            {
                Window.WindowSize = WindowSize.Resizable(width, 900, minWidth: 1000, minHeight: 680);
                await WaitForLikedLayoutAsync(() => Math.Abs(Window.ClientSize.Width - width) < 1 && Math.Abs(_shellControls.ContentFrame.ActualWidth - Math.Min(1440, width)) < 1 && !_profiles.UserHero.IsArrangeDirty);
                if (_profiles.UserHero.ActualHeight > 350 || _profiles.UserName.ActualWidth < 50 || _profiles.UserName.Bounds.Right > _profiles.UserHero.Bounds.Right - 20 || _profiles.UserTabs.Bounds.Right > _shellControls.ContentFrame.Bounds.Right + 1)
                    throw new InvalidOperationException("Profile header or tabs overflowed the responsive page.");
                if (_profiles.UserSidebarFollowers.Children.Any(child => child is FrameworkElement avatar && avatar.Bounds.Right > _profiles.UserFollowersSection.Bounds.Right + 1))
                    throw new InvalidOperationException("The follower avatar group escaped the responsive sidebar.");
                var row = _profiles.UserPublicationRows[0];
                var like = FindLikeAction(row.Root);
                if (Math.Abs(row.Cover.ActualWidth - TrackRowLayout.CoverSize) > 1 || Math.Abs(row.Cover.ActualHeight - TrackRowLayout.CoverSize) > 1 ||
                    Math.Abs(row.Waveform.Bounds.X - row.Cover.Bounds.Right - TrackRowLayout.ColumnGap - TrackRowLayout.ContentInset) > 1 || Math.Abs(like.Bounds.X - row.Waveform.Bounds.X) > 1 ||
                    like.Bounds.Y < row.Waveform.Bounds.Bottom || like.Bounds.Bottom > row.Root.Bounds.Bottom + 1)
                    throw new InvalidOperationException("Profile track diverged from the library cover/waveform/footer grid");
                VisualTree.Visit(row.Root, element =>
                {
                    if (element is Button button && button.Bounds.Right > row.Root.Bounds.Right + 1)
                        throw new InvalidOperationException("A profile track action overflowed its content column");
                });
                CaptureUiPreview("user-profile-" + width);
            }
            var heroY = _profiles.UserHero.Bounds.Y;
            _shellControls.ShellScroll.SetScrollOffsets(0, 400);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _profiles.UserHero.Bounds.Y < heroY - 200);
            CaptureUiPreview("user-profile-scrolled");
            var firstPublication = _profiles.UserPublications[0].Root;
            _shellControls.ShellScroll.SetScrollOffsets(0, SmoothScroll.Maximum(_shellControls.ShellScroll));
            await WaitForLikedLayoutAsync(() => _profiles.ProfileState!.Sections[UserSection.Overview].Items.Length == 5 && _profiles.UserPublications.Count == 4);
            if (!ReferenceEquals(firstPublication, _profiles.UserPublications[0].Root) || _profiles.UserPublications.Select(entry => entry.Item.Key).Distinct().Count() != 4)
                throw new InvalidOperationException("Activity pagination replaced existing publications or duplicated an event");
            await _profiles.PlayUserTrackAsync(fixture.Tracks[0]);
            if (_queue.State.Context?.Key != "user:7:activity" || _queue.State.Current?.Track.Id != fixture.Tracks[0].Id)
                throw new InvalidOperationException("Activity playback lost its source context");
            var playlistActions = _profiles.UserPlaylistActionViews.Single();
            _shellControls.ShellScroll.SetScrollOffsets(0, 450);
            await WaitForLikedLayoutAsync(() => playlistActions.Root.ActualWidth > 0 &&
                Math.Abs(_profiles.UserPublicationCovers[0].ActualWidth - TrackRowLayout.CoverSize) <= 1 / Window.DpiScale);
            if (Math.Abs(playlistActions.Root.Bounds.X - _profiles.UserPublicationCovers[0].Bounds.Right - TrackRowLayout.ColumnGap - TrackRowLayout.ContentInset) > 1 ||
                Math.Abs(playlistActions.Like.Bounds.Y - playlistActions.Queue.Bounds.Y) > 1 || playlistActions.Repost.Bounds.Right > playlistActions.Queue.Bounds.X)
                throw new InvalidOperationException("Playlist artwork/actions do not share the library grid and a single footer row");
            await _social.LoadUserPlaylistActionsAsync();
            var playlistView = _profiles.UserPublicationViews.Values.Single(view => view.Item?.Playlist != null);
            if (playlistView.Count.Text != "Все 19 треков" || playlistView.Count.Parent is not Button countButton ||
                countButton.Bounds.X + 7 > playlistView.Count.Bounds.X || countButton.Bounds.Right - 7 < playlistView.Count.Bounds.Right ||
                Math.Abs(playlistView.Count.Bounds.X - playlistActions.Root.Bounds.X) > 1)
                throw new InvalidOperationException("The track-count highlight must extend past both edges of its aligned label.");
            if (!playlistActions.Like.IsEnabled || !playlistActions.Repost.IsEnabled) throw new InvalidOperationException("Profile playlist actions did not load their server state");
            var likePlaylist = _social.TogglePlaylistActionAsync(playlistActions.Item.Playlist!, false);
            if (playlistActions.Like.StyleName != TrackButtons.Selected || _social.LikedPlaylistIds.Contains(101))
                throw new InvalidOperationException("Playlist like must appear before the server confirms it.");
            await _social.TogglePlaylistActionAsync(playlistActions.Item.Playlist!, false); await likePlaylist;
            if (fixture.PlaylistLikeWrites != 1 || !_social.LikedPlaylistIds.Contains(101)) throw new InvalidOperationException("Playlist like lost confirmation or duplicate suppression");
            var repost = _social.TogglePlaylistActionAsync(playlistActions.Item.Playlist!, true);
            if (playlistActions.Repost.StyleName != TrackButtons.Reposted || _social.RepostedPlaylistIds.Contains(101))
                throw new InvalidOperationException("Playlist repost must appear before the server confirms it.");
            await repost;
            if (fixture.PlaylistRepostWrites != 1 || !_social.RepostedPlaylistIds.Contains(101)) throw new InvalidOperationException("Profile playlist repost did not update its shared state");
            fixture.RejectPlaylistRepost = true;
            var undoRepost = _social.TogglePlaylistActionAsync(playlistActions.Item.Playlist!, true);
            if (playlistActions.Repost.StyleName != TrackButtons.Glass) throw new InvalidOperationException("Undo must appear immediately.");
            try { await undoRepost; throw new InvalidOperationException("Expected a rejected playlist write."); }
            catch (SoundCloudException) { }
            if (playlistActions.Repost.StyleName != TrackButtons.Reposted || !playlistActions.Repost.IsEnabled)
                throw new InvalidOperationException("A rejected repost did not restore the confirmed state.");
            CaptureUiPreview("user-profile-playlist-actions");
            var playlistItem = _profiles.UserPublications.Single(entry => entry.Item.Playlist != null).Item;
            await _profiles.PlayUserPlaylistTrackAsync(playlistItem, fixture.Tracks[1]);
            if (_queue.State.Context?.Key != playlistItem.Key || _queue.State.Current?.Track.Id != fixture.Tracks[1].Id)
                throw new InvalidOperationException("Playlist preview playback lost the collection context");
            var manualBefore = _queue.State.Snapshot.ManualUpcoming.Count;
            await _profiles.EnqueueUserPlaylistAsync(playlistItem);
            if (!_queue.State.Snapshot.ManualUpcoming.Skip(manualBefore).Select(entry => entry.Track.Id).SequenceEqual(fixture.Tracks.Take(19).Select(track => track.Id)))
                throw new InvalidOperationException("Playlist queue action enqueued only its preview instead of the full collection");
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            await WaitForLoginFrameAsync();
            var commentsTab = ((StackPanel)_profiles.UserTabs).Children.OfType<Button>().Single(button => button.Content is StackPanel content && content.Children.OfType<TextBlock>().Any(label => label.Text == "Комментарии"));
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _shellControls.ShellScroll.VerticalOffset < 1 && !commentsTab.IsArrangeDirty);
            var tabPoint = commentsTab.TranslatePoint(new Point(commentsTab.ActualWidth / 2, commentsTab.ActualHeight / 2), Window);
            if (!ReferenceEquals(Window.HitTest(tabPoint), commentsTab))
                throw new InvalidOperationException($"Comments tab cannot be clicked at {tabPoint}, bounds={commentsTab.Bounds}, hit={Window.HitTest(tabPoint)?.GetType().Name}, offset={_shellControls.ShellScroll.VerticalOffset}");
            RouteWaveformClick(tabPoint);
            await WaitForLikedLayoutAsync(() => _profiles.SelectedSection.Value == UserSection.Comments);
            await WaitForLikedLayoutAsync(() => _profiles.UserCommentsBody.Children.Count == 30 && _shellControls.ShellPageScroll.IsReady);
            _shellControls.ShellScroll.SetScrollOffsets(0, SmoothScroll.Maximum(_shellControls.ShellScroll));
            await WaitForLikedLayoutAsync(() => _profiles.ProfileState!.Comments?.Comments.Length == 35 && _profiles.UserCommentsBody.Children.Count == 35);
            if (_profiles.ProfileState!.Comments!.NextHref != null) throw new InvalidOperationException("User comments pagination did not deduplicate or reach its end");
            CaptureUiPreview("user-profile-comments");
            await _profiles.OpenUserSectionAsync(UserSection.About);
            var clipboard = new MusicComposerClipboard(""); _profiles.UserDescription.ClipboardService = clipboard;
            _profiles.UserDescription.SelectAll(); _profiles.UserDescription.Copy();
            if (!clipboard.TryGetText(out var bio) || bio != fixture.User.Description || _profiles.UserDescriptionLinks.Links.Count != 2 || _profiles.UserAboutLinks.Children.Count != 1)
                throw new InvalidOperationException("Profile biography lost selectable source text or link formatting.");
            CaptureUiPreview("user-profile-about");
            await _profiles.OpenUserSectionAsync(UserSection.Tracks);
            await WaitForLikedLayoutAsync(() => _profiles.UserTrackList.ItemsSource.Count == 30 && SmoothScroll.Maximum(_shellControls.ShellScroll) > 1000 && _shellControls.ShellPageScroll.IsReady);
            var cached = _profiles.CachedProfile!;
            var beforeRefresh = cached.State.Sections[UserSection.Tracks];
            cached.Reads[UserSection.Tracks] = cached.Reads[UserSection.Tracks] with { Checked = DateTimeOffset.MinValue };
            cached.MetadataChecked = DateTimeOffset.MinValue;
            fixture.FailProfileRefresh = true;
            await _profiles.RefreshVisibleProfileAsync();
            if (_profiles.UserNotice.IsVisible || cached.State.MetadataError.Length != 0 || cached.State.Errors.Count != 0 ||
                !ReferenceEquals(beforeRefresh, cached.State.Sections[UserSection.Tracks]) || !cached.FailedCursors.ContainsKey(UserSection.Tracks))
                throw new InvalidOperationException("Background refresh failure disturbed the loaded profile.");
            fixture.FailProfileRefresh = false;
            await _profiles.RefreshVisibleProfileAsync();
            if (cached.FailedCursors.ContainsKey(UserSection.Tracks) || cached.MetadataChecked == DateTimeOffset.MinValue)
                throw new InvalidOperationException("The next active-window refresh skipped a failed profile request.");
            fixture.FailTrackPage = true;
            _shellControls.ShellScroll.SetScrollOffsets(0, SmoothScroll.Maximum(_shellControls.ShellScroll));
            await WaitForLikedLayoutAsync(() => cached.FailedCursors.GetValueOrDefault(UserSection.Tracks) == beforeRefresh.NextHref);
            if (_profiles.UserNotice.IsVisible || cached.State.Sections[UserSection.Tracks].Items.Length != 30)
                throw new InvalidOperationException("Failed pagination moved or cleared the loaded tracks.");
            fixture.FailTrackPage = false;
            await _profiles.RefreshVisibleProfileAsync();
            await WaitForLikedLayoutAsync(() => _profiles.ProfileState!.Sections[UserSection.Tracks].Items.Length == 45);
            if (_profiles.ProfileState!.Sections[UserSection.Tracks].NextHref != null) throw new InvalidOperationException("Profile pagination failed to reach the end.");
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _shellControls.ShellScroll.VerticalOffset == 0);
            cached.State.Sections[UserSection.Tracks] = beforeRefresh;
            cached.Reads[UserSection.Tracks] = cached.Reads[UserSection.Tracks] with { Pages = 1 };
            _profiles.RenderUserProfile();
            if (_profiles.UserSectionHeading.Text != UiText.Get("profile.heading.tracks") || !_profiles.TrackOrderButton.IsVisible)
                throw new InvalidOperationException("Tracks should show the published tracks heading and offer sorting.");
            _profiles.MusicFilter.Text = "все 45";
            await WaitForLikedLayoutAsync(() => !_profiles.UserSectionLoading.Skeleton.IsVisible &&
                _profiles.UserTrackList.ItemsSource.Count == 1 && _profiles.UserMusicPage?.Items[0].Track?.Id == fixture.Tracks[44].Id);
            CaptureUiPreview("user-profile-track-search");
            _profiles.MusicFilter.Text = "";
            await WaitForLikedLayoutAsync(() => _profiles.UserTrackList.ItemsSource.Count == 45);
            cached.State.Sections[UserSection.Tracks] = beforeRefresh;
            cached.Reads[UserSection.Tracks] = cached.Reads[UserSection.Tracks] with { Pages = 1 };
            _profiles.RenderUserProfile();
            var orderMenu = PopupAppearance.MenuFor(_profiles.TrackOrderButton);
            RouteWaveformClick(SettingsCenter(_profiles.TrackOrderButton));
            await WaitForLikedLayoutAsync(() => orderMenu.IsOpen && orderMenu.Reveal == 1);
            CaptureUiPreview("user-profile-sort");
            RouteWaveformClick(SettingsCenter(orderMenu.Buttons.Last()));
            await WaitForLikedLayoutAsync(() => !orderMenu.IsOpen && _profiles.UserMusicPage?.Items[0].Track?.Id == fixture.Tracks[44].Id);
            CaptureUiPreview("user-profile-popular");
            await _profiles.PlayUserTrackAsync(fixture.Tracks[31]);
            if (_queue.State.Snapshot.Upcoming.FirstOrDefault()?.Track.Id != fixture.Tracks[30].Id)
                throw new InvalidOperationException("Profile playback lost the selected track order.");
            if (_queue.State.Context?.Key != "user:7:tracks" || !_queue.State.Context.LibraryCursor || _queue.State.Current?.Track.Id != fixture.Tracks[31].Id)
                throw new InvalidOperationException("Profile playback lost its artist context or selected track.");
            _shellControls.ShellScroll.SetScrollOffsets(0, 420);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && Math.Abs(_shellControls.ShellScroll.VerticalOffset - 420) < 1);
            await _settingsView.ShowSettingsAsync(SettingsSection.General); await _navigation.PageCoordinator.MoveAsync(-1);
            await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.UserProfile && _profiles.SelectedSection.Value == UserSection.Tracks &&
                _profiles.ProfileState!.Sections[UserSection.Tracks].Items.Length == 45 && _pages.PageScroll.PendingOffset == null && Math.Abs(_shellControls.ShellScroll.VerticalOffset - 420) < 1);
            foreach (var section in new[] { UserSection.Albums, UserSection.Playlists, UserSection.Reposts })
            {
                await _profiles.OpenUserSectionAsync(section);
                await WaitForLikedLayoutAsync(() => _profiles.UserCardGrid.ItemsSource.Count == 1);
            }
            _profiles.ProfileState!.Sections.Remove(UserSection.Likes);
            fixture.FailLikes = true; await _profiles.OpenUserSectionAsync(UserSection.Likes);
            if (!_profiles.UserNotice.IsVisible || _profiles.ProfileState!.Sections.ContainsKey(UserSection.Likes)) throw new InvalidOperationException("An initial failure was shown as an empty section.");
            fixture.FailLikes = false;
            await _profiles.RefreshVisibleProfileAsync();
            await WaitForLikedLayoutAsync(() => _profiles.ProfileState!.Sections.ContainsKey(UserSection.Likes) && !_profiles.UserNotice.IsVisible);
            if (_profiles.UserSectionHeading.Text != UiText.Get("profile.heading.likes") ||
                _profiles.TrackOrderButton.IsVisible || _profiles.MusicFilter.Text.Length != 0)
                throw new InvalidOperationException("Likes should have a dedicated heading, an empty search and no track sorting.");
            _profiles.MusicFilter.Text = "остались автор";
            await WaitForLikedLayoutAsync(() => _profiles.UserCardGrid.ItemsSource.Count == 1 && _profiles.UserMusicPage?.Items[0].Playlist?.Id == 101);
            CaptureUiPreview("user-profile-liked-playlist");
            _profiles.MusicFilter.Text = "";
            await WaitForLikedLayoutAsync(() => _profiles.UserCardGrid.ItemsSource.Count == 2);
            await _profiles.OpenUserSectionAsync(UserSection.Followers);
            await WaitForLikedLayoutAsync(() => _libraryView.CollectionCards.Values.Any(card => card.Item.User?.Id == 8 && card.Cover.ActualWidth > 100));
            var follower = _libraryView.CollectionCards.Single(pair => pair.Value.Item.User?.Id == 8).Key;
            RouteWaveformClick(SettingsCenter(follower));
            await WaitForLikedLayoutAsync(() => _profiles.ProfileState?.User.Id == 8 && !_navigation.NavigationHistory[_pages.NavigationIndex].Pending &&
                _profiles.UserPublicationRows.Count == 1 && _profiles.UserPublicationRows[0].Root.ActualHeight > 0);
            if (_profiles.UserSidebarAboutSection.IsVisible || !string.IsNullOrWhiteSpace(_profiles.UserSidebarBiography.Text) || _profiles.UserSidebarLinks.Children.Count != 1)
                throw new InvalidOperationException("A missing biography left a description block or hid valid external links");
            if (_profiles.ProfileState!.User.TrackCount != 0 || _profiles.UserPublicationRows.Count != 1 || _profiles.UserTracksCounter.IsVisible || _profiles.UserCounters.ColumnDefinitions.Count != 2)
                throw new InvalidOperationException("A listener with no own tracks lost their repost activity");
            await WaitForLikedLayoutAsync(() => !_profiles.UserCounters.IsArrangeDirty);
            var metricButtons = _profiles.UserCounters.Children.OfType<Button>().Where(button => button.IsVisible).ToArray();
            if (metricButtons.Length != 2 || Math.Abs(metricButtons[0].ActualWidth - metricButtons[1].ActualWidth) > 1 ||
                Math.Abs(metricButtons[1].Bounds.Right - _profiles.UserCounters.Bounds.Right) > 1)
                throw new InvalidOperationException("Hiding the zero-track metric left an empty column");
            await WaitForLikedLayoutAsync(() => _profiles.UserArtworkReady && !_profiles.UserHeader.Backdrop.Running);
            if (_profiles.UserBanner.Source != null || _profiles.UserHeader.Backdrop.Target == PlayerPalette.Neutral)
                throw new InvalidOperationException("A profile without a banner lost its avatar-derived gradient");
            if (_profiles.UserOverviewScroll.Padding.Bottom != 0 || _profiles.UserAboutScroll.Padding.Bottom != 0 || _profiles.UserCommentsScroll.Padding.Bottom != 0 ||
                !_shellControls.ContentBottomFade.IsVisible || _profiles.UserOverviewScroll.Bounds.Bottom < _shellControls.ContentBottomFade.Bounds.Bottom - 1)
                throw new InvalidOperationException("Profile content stopped above the shared bottom fade");
            CaptureUiPreview("user-profile-no-tracks");
            await _profiles.PlayUserTrackAsync(_profiles.UserPublicationRows[0].Track!);
            if (_queue.State.Context?.Key != "user:8:activity") throw new InvalidOperationException("Listener playback did not use their reposts");
            await _navigation.PageCoordinator.MoveAsync(-1);
            await WaitForLikedLayoutAsync(() => _profiles.ProfileState?.User.Id == 7 && _profiles.SelectedSection.Value == UserSection.Followers);
            await _profiles.OpenUserSectionAsync(UserSection.Overview);
            Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            var follow = _social.ArtistFollowButtons.Single(entry => entry.Button.Content is StackPanel).Button;
            RouteWaveformClick(SettingsCenter(follow)); RouteWaveformClick(SettingsCenter(follow));
            await WaitForLikedLayoutAsync(() => fixture.FollowWrites == 1 && _social.FollowingIds.Contains(7) && _social.PendingFollows.Count == 0);
            if (((StackPanel)follow.Content!).Children.OfType<TextBlock>().Single().Text != "Вы подписаны")
                throw new InvalidOperationException("Profile follow state did not confirm the server response.");
            var lateBanner = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
            const string lateBannerUrl = "https://i1.sndcdn.com/late-user-profile-banner.jpg";
            _profiles.UserHeroImages[lateBannerUrl] = lateBanner.Task;
            var late = _profiles.OpenUserProfileAsync(fixture.User with { Id = 9, Username = "Delayed", Visuals = new([new(lateBannerUrl)]) });
            await WaitForLikedLayoutAsync(() => _profiles.ProfileState?.User.Id == 9);
            await _profiles.OpenUserProfileAsync(fixture.User);
            await WaitForLikedLayoutAsync(() => _profiles.UserArtworkReady);
            var cachedBanner = _profiles.UserBanner.Source;
            fixture.Delayed.SetResult(); lateBanner.SetResult(TrackArtFixture()); await late;
            await WaitForLoginFrameAsync();
            if (!ReferenceEquals(cachedBanner, _profiles.UserBanner.Source) || !ReferenceEquals(cachedBanner, await _profiles.UserHeroImageAsync(fixture.User.BannerUrl)))
                throw new InvalidOperationException("A stale banner overwrote the active profile or a cached banner was decoded again");
            if (_profiles.ProfileState?.User.Id != 7 || _profiles.UserName.Text != fixture.User.Username)
                throw new InvalidOperationException("A late profile reply replaced the current profile.");
            await VerifySidebarPlaylistInteractionsAsync(fixture.User);
            await _profiles.OpenUserProfileAsync(_identity.User);
            if (follow.IsVisible) throw new InvalidOperationException("The profile offered to follow the current account.");
            _artwork.UpdateProfileAvatar(_identity.User! with { AvatarUrl = fixture.User.AvatarUrl });
            _identity.ProfileName.Value = "freakdaniel";
            await WaitForLikedLayoutAsync(() => _artwork.HasAvatar.Value);
            RouteWaveformClick(SettingsCenter(_shell.ProfileButton));
            var profileMenu = _shellControls.Menus.Entries.Single(menu => ReferenceEquals(menu.State, _shellControls.ProfileOpen)).Layer;
            await WaitForLikedLayoutAsync(() => profileMenu.Reveal > .999);
            if (_artwork.ProfileMenuAvatar.Source != _artwork.ProfileAvatar.Source || VisualTree.Find(profileMenu, element => element is TextBlock { Text: "Твой профиль" }) != null)
                throw new InvalidOperationException("Profile menu lost the avatar or kept its old heading.");
            CaptureUiPreview("profile-menu-avatar");
            var mine = (Button)VisualTree.Find(profileMenu, element => element is Button button &&
                VisualTree.Find(button, child => child is TextBlock { Text: "Мой профиль" }) != null)!;
            RouteWaveformClick(SettingsCenter(mine));
            MoveActionPointer(new(2, 2));
            await WaitForLikedLayoutAsync(() => !_shellControls.ProfileOpen.Value && _navigation.CurrentPage.Value == Page.UserProfile && _profiles.ProfileState?.User.Id == _identity.User!.Id);
            if (KeyboardFocusFeedback.IsVisible(_shell.ProfileButton)) throw new InvalidOperationException("Mouse navigation left the avatar focus ring active.");
            await VerifyProfileChangesAsync(fixture);
            Console.WriteLine("USER_PROFILE_UI_OK: publications and reposts, separate comment previews and pagination, playlist action feedback and rollback, responsive layout, cached artwork, history and account isolation");
        }
        catch (Exception error)
        { VerificationFailure = error; Environment.ExitCode = 1; CaptureUiPreview("user-profile-failure"); Console.Error.WriteLine("USER_PROFILE_UI_FAILED: " + error); }
        finally { Window.Close(); }
    }

    private async Task VerifyProfileChangesAsync(UserProfileFixture fixture)
    {
        var track = fixture.Tracks[3];
        await _profiles.OpenUserProfileAsync(_identity.User!);
        var profile = _profiles.CachedProfile!;
        var reads = fixture.OwnLikesReads;
        var followers = profile.State.Sections[UserSection.Followers];
        await _track.Details.OpenAsync(track);
        await _social.ToggleTrackLikeAsync(track);
        await _navigation.PageCoordinator.MoveAsync(-1);
        if (_profiles.UserSidebarRows.FirstOrDefault()?.Track?.Id != track.Id || fixture.OwnLikesReads != reads ||
            profile.State.Sections[UserSection.Followers] != followers)
            throw new InvalidOperationException("Back did not restore the confirmed like in place.");
        await _profiles.OpenUserSectionAsync(UserSection.Likes);
        await _track.Details.OpenAsync(track);
        await _social.ToggleTrackLikeAsync(track);
        await _navigation.PageCoordinator.MoveAsync(-1);
        if (_profiles.UserMusicPage!.Items.Any(item => item.Track?.Id == track.Id))
            throw new InvalidOperationException("The Likes tab restored a removed track.");
        await _navigation.PageCoordinator.MoveAsync(-1);
        if (_profiles.UserSidebarRows.Any(row => row.Track?.Id == track.Id))
            throw new InvalidOperationException("The overview restored a removed like from a different history entry.");

        // Simulate a like from another client while this profile is retained.
        fixture.OwnLikes.Add(fixture.Tracks[4]);
        var stamp = profile.Reads[UserSection.Likes];
        profile.Reads[UserSection.Likes] = stamp with { Checked = DateTimeOffset.MinValue };
        await _profiles.RefreshVisibleProfileAsync();
        if (_profiles.UserSidebarRows.FirstOrDefault()?.Track?.Id != fixture.Tracks[4].Id || !_social.IsTrackLiked(fixture.Tracks[4]) || fixture.OwnLikesReads != reads + 1 ||
            profile.State.Sections[UserSection.Followers] != followers)
            throw new InvalidOperationException("Refreshing stale likes did not update just the affected profile section.");
        profile.Reads[UserSection.Likes] = stamp with { Checked = DateTimeOffset.MinValue };
        var held = fixture.OwnLikesHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldRead = _profiles.RefreshVisibleProfileAsync();
        try
        {
            if (oldRead.IsCompleted) throw new InvalidOperationException("The delayed likes read did not start.");
            var retained = _profiles.UserSidebarRows.First();
            await _social.ToggleTrackLikeAsync(track);
            if (!_profiles.UserSidebarRows.Contains(retained)) throw new InvalidOperationException("A new like recreated the other visible track.");
        }
        finally { fixture.OwnLikesHold = null; held.TrySetResult(); }
        await oldRead;
        if (_profiles.UserSidebarRows.FirstOrDefault()?.Track?.Id != track.Id || _profiles.UserSidebarRows.Count(row => row.Track?.Id == track.Id) != 1)
            throw new InvalidOperationException("A stale response rolled back or duplicated a confirmed like.");
        Console.WriteLine("PROFILE_CHANGES_OK: confirmed like and unlike across history, shared tabs and scoped background refresh");
    }

    private sealed class UserProfileFixture : ISoundCloudBrowserTransport
    {
        internal SoundCloudUser User { get; } = new() { Id = 7, Username = "kurokovvv", FullName = "Даниил Куроков", City = "Москва", CountryCode = "RU", Verified = true,
            Description = "Музыка и истории, которые остаются с тобой 🎧\nНовые релизы, редкие записи и немного личного\nтгк: kurokovvv\nhttps://example.com/music",
            FollowersCount = 321, FollowingsCount = 24, TrackCount = 45, AvatarUrl = "https://i1.sndcdn.com/user-profile-avatar.jpg",
            PermalinkUrl = "https://soundcloud.com/kurokovvv", Visuals = new([new("https://i1.sndcdn.com/user-profile-banner.jpg")]) };
        internal SoundCloudTrack[] Tracks { get; }
        private static readonly JsonSerializerOptions json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        internal bool FailLikes, RejectPlaylistRepost, FailProfileRefresh, FailTrackPage;
        internal int OwnLikesReads;
        internal TaskCompletionSource? OwnLikesHold;
        internal readonly List<SoundCloudTrack> OwnLikes = [];
        internal TaskCompletionSource? ActivityHold, SidebarHold;
        internal int FollowWrites, PlaylistLikeWrites, PlaylistRepostWrites;
        internal TaskCompletionSource Delayed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal UserProfileFixture() => Tracks = Enumerable.Range(0, 45).Select(i => new SoundCloudTrack { Id = 30000 + i, Title = "Всё ещё звучит — " + (i + 1),
            Visuals = i == 0 ? new(true, [new("https://i1.sndcdn.com/profile-track-art-original.jpg")]) : null,
            User = User, Duration = 120000, CreatedAt = "2026-10-20T14:00:00Z", Genre = "Electronic", PlaybackCount = 13520 + i, LikesCount = 944, RepostsCount = 7, CommentCount = 31, WaveformUrl = $"https://wave.sndcdn.com/profile-{i}.json", PermalinkUrl = "https://soundcloud.com/kurokovvv/track-" + i }).ToArray();
        public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken token = default)
        {
            var path = uri.AbsolutePath;
            if (FailProfileRefresh && path == "/users/7") throw new TaskCanceledException("Timeout");
            if (path == "/users/7/tracks" && (FailProfileRefresh || FailTrackPage && uri.Query.Contains("cursor=")))
                throw new SoundCloudException("Профиль недоступен");
            if (path == "/stream/users/7" && ActivityHold != null) await ActivityHold.Task;
            if (path.StartsWith("/users/7/") && !path.EndsWith("web-profiles") && SidebarHold != null) await SidebarHold.Task;
            if (path == "/users/42/likes")
            {
                OwnLikesReads++;
                var response = JsonSerializer.SerializeToDocument(new { collection = OwnLikes.Select(track => new { track }) }, json);
                if (OwnLikesHold != null) await OwnLikesHold.Task;
                return response;
            }
            if (path == "/me/track_likes/ids") return JsonDocument.Parse("[]");
            if (path == $"/tracks/{Tracks[3].Id}") return JsonSerializer.SerializeToDocument(Tracks[3], SoundCloudJson.Default.SoundCloudTrack);
            if (path == $"/tracks/{Tracks[3].Id}/related" || path == $"/tracks/{Tracks[3].Id}/comments")
                return JsonDocument.Parse("""{"collection":[]}""");
            if (path is "/me/playlist_likes/ids" or "/me/playlist_reposts/ids") return JsonDocument.Parse("[]");
            if (path == "/users/42/followings/ids") return JsonDocument.Parse("[]");
            if (path is "/users/7" or "/users/8" or "/users/9" or "/users/42")
            {
                var id = long.Parse(path.Split('/')[2]);
                if (id == 9) await Delayed.Task;
                return JsonSerializer.SerializeToDocument(User with { Id = id, Username = id == 8 ? "Другой слушатель" : User.Username, Visuals = id == 8 ? null : User.Visuals, TrackCount = id == 8 ? 0 : User.TrackCount, Description = id == 8 ? "  " : User.Description }, SoundCloudJson.Default.SoundCloudUser);
            }
            if (path.EndsWith("web-profiles")) return JsonDocument.Parse("""[{"url":"https://example.com/music","title":"Мой сайт"}]""");
            if (path == "/stream/users/8")
                return JsonSerializer.SerializeToDocument(new { collection = new[] { new { type = "track-repost", created_at = "2026-10-22T12:00:00Z", origin = Tracks[2] } } }, json);
            if (path == "/stream/users/7" && uri.Query.Contains("cursor="))
                return JsonSerializer.SerializeToDocument(new { collection = new[] {
                    new { type = "track-repost", created_at = "2026-10-20T12:00:00Z", origin = Tracks[1] },
                    new { type = "track", created_at = "2026-10-19T12:00:00Z", origin = Tracks[2] }
                } }, json);
            if (path == "/stream/users/7")
                return JsonSerializer.SerializeToDocument(new { collection = new object[] {
                    new { type = "track", created_at = "2026-10-22T12:00:00Z", origin = Tracks[0] },
                    new { type = "playlist", created_at = "2026-10-21T13:00:00Z", origin = new { kind = "playlist", id = 102, title = "Пустой плейлист", track_count = 0,
                        artwork_url = "https://i1.sndcdn.com/user-profile-banner.jpg", user = User, tracks = Array.Empty<SoundCloudTrack>() } },
                    new { type = "playlist", created_at = "2026-10-21T12:00:00Z", origin = new { kind = "playlist", id = 101, title = "Там, где мы остались", track_count = 19, permalink_url = "https://soundcloud.com/kurokovvv/sets/collection",
                        artwork_url = "https://i1.sndcdn.com/user-profile-banner.jpg", user = User, tracks = Tracks.Take(3) } },
                    new { type = "track-repost", created_at = "2026-10-20T12:00:00Z", origin = Tracks[1] with { User = User with { Id = 8, Username = "Другой исполнитель" } } }
                }, next_href = "https://api-v2.soundcloud.com/stream/users/7?cursor=next" }, json);
            if (path == "/playlists/101")
                return JsonSerializer.SerializeToDocument(new SoundCloudPlaylist { Id = 101, Title = "Там, где мы остались", TrackCount = 19, User = User, Tracks = Tracks.Take(19).ToArray() }, SoundCloudJson.Default.SoundCloudPlaylist);
            if (path == "/users/7/comments")
            {
                var next = uri.Query.Contains("cursor=");
                return JsonSerializer.SerializeToDocument(new { collection = Enumerable.Range(next ? 29 : 0, next ? 6 : 30).Select(i => new {
                    id = 50000 + i, body = "Этот момент очень нравится 🎧 — " + i, created_at = new DateTimeOffset(2026, 10, 22, 9, 0, 0, TimeSpan.Zero).AddDays(-i * 3).ToString("O"), user = User, track = Tracks[i % Tracks.Length], timestamp = 15000
                }), next_href = next ? null : "https://api-v2.soundcloud.com/users/7/comments?cursor=next" }, json);
            }
            if (path == "/users/7/tracks")
            {
                var next = uri.Query.Contains("cursor=");
                return JsonSerializer.SerializeToDocument(new { collection = next ? Tracks.Skip(29) : Tracks.Take(30), next_href = next ? null : "https://api-v2.soundcloud.com/users/7/tracks?cursor=next" }, json);
            }
            if (FailLikes && path == "/users/7/likes") throw new SoundCloudException("Временная ошибка", 503);
            if (path == "/users/7/followers")
                return JsonSerializer.SerializeToDocument(new { collection = Enumerable.Range(0, 7).Select(i => new SoundCloudUser
                    { Id = i == 0 ? 8 : 10 + i, Username = i == 0 ? "Другой слушатель" : "Слушатель " + (i + 1), AvatarUrl = User.AvatarUrl, FollowersCount = 12 }) }, json);
            if (path == "/users/7/followings") return JsonDocument.Parse("""{"collection":[{"id":8,"username":"Другой слушатель","followers_count":12}]}""");
            if (path == "/users/7/albums" || path == "/users/7/playlists_without_albums")
                return JsonDocument.Parse("""{"collection":[{"kind":"playlist","id":101,"title":"Там, где мы остались","track_count":19,"artwork_url":"https://i1.sndcdn.com/user-profile-banner.jpg","user":{"id":7,"username":"kurokovvv"}},{"kind":"playlist","id":102,"title":"Пустой плейлист","track_count":0,"artwork_url":"https://i1.sndcdn.com/user-profile-banner.jpg"}]}""");
            if (path == "/users/7/likes")
                return JsonSerializer.SerializeToDocument(new { collection = new object[] {
                    new { playlist = new SoundCloudPlaylist { Id = 101, Title = "Там, где мы остались", TrackCount = 19, User = User with { Id = 8, Username = "Автор подборки" },
                        ArtworkUrl = User.AvatarUrl, Sharing = "public" } }, new { track = Tracks[0] } } }, json);
            if (path == "/stream/users/7/reposts")
                return JsonSerializer.SerializeToDocument(new { collection = new[] { new { track = Tracks[0] } } }, json);
            if (path.StartsWith("/users/") || path.StartsWith("/stream/users/")) return JsonDocument.Parse("""{"collection":[]}""");
            throw new InvalidOperationException("Unexpected profile request: " + path);
        }
        public async Task SetPlaylistLikedAsync(long userId, long playlistId, bool liked, CancellationToken token = default)
        { PlaylistLikeWrites++; await Task.Delay(80, token); }
        public async Task SetPlaylistRepostedAsync(long playlistId, bool reposted, CancellationToken token = default)
        { PlaylistRepostWrites++; await Task.Delay(80, token); if (RejectPlaylistRepost) throw new SoundCloudException("Fixture: rejected", 403); }
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken token = default)
        {
            OwnLikes.RemoveAll(track => track.Id == trackId);
            if (liked) OwnLikes.Insert(0, Tracks.Single(track => track.Id == trackId));
            return Task.CompletedTask;
        }
        public async Task SetFollowingAsync(long userId, long artistId, bool following, CancellationToken token = default)
        { FollowWrites++; await Task.Delay(100, token); }
    }
}
