using System.Numerics;
using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;
using Pookie.App.Home;
using Pookie.App.Playback;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyHomeUiAsync()
    {
        var originalPlayer = player;
        try
        {
            if (OperatingSystem.IsWindows() && !ProbeSetWindowPos(Window.Handle, -1, 0, 0, 0, 0, 0x53))
                throw new InvalidOperationException("Could not expose the native Home fixture.");
            if (Environment.GetEnvironmentVariable("POOKIE_MIX_PROBE") is { Length: > 0 } mixProbe)
            {
                await ProbeHomeMixCarouselAsync(mixProbe == "live");
                return;
            }
            Window.WindowSize = WindowSize.Resizable(1400, 980, minWidth: 1000, minHeight: 680);
            var transport = new HomeFixtureTransport { ChartReady = new(TaskCreationOptions.RunContinuationsAsynchronously) };
            api.Session = new("newfixture", "fixture-token", "Test"); api.BrowserTransport = transport;
            me = new() { Id = 43 }; signedIn.Value = true;
            await imageDiskCache.WriteAsync(HomeFixtureTransport.Artwork, ArtworkFixtureBitmap(500), lifetime.Token);
            SeedHomeMixArtwork();
            await ShowWorkspaceAsync();
            Window.Activate();
            if (!libraryMixesUiSmoke)
            {
                await VerifyNewAccountHomeAsync(transport);
                ClearLibraryData();
                SeedHomeMixArtwork();
                transport.NewAccount = false;
                likedIdsReady = false;
            }
            api.Session = new("homefixture", "fixture-token", "Test"); me = new() { Id = 42, Username = "Home fixture" };
            var load = NavigateHomeAsync();
            await WaitForLikedLayoutAsync(() => HomeItems("recent").Length == 6 && homePending.Contains("recommendations"));
            if (!homeSections.Single(section => section.Key == "recommendations").Loading.Skeleton.IsVisible)
                throw new InvalidOperationException("Slow recommendation request hid the loaded recent section or lost its skeleton.");
            transport.RelatedReady.SetResult(); await load;
            var readsAfterHome = transport.HomeReads;
            await overview.LoadAsync("history");
            await LoadFollowingAsync();
            if (transport.HomeReads != readsAfterHome)
                throw new InvalidOperationException("Fresh Home history or following IDs fetched twice.");
            Console.WriteLine("HOME_LIBRARY_REUSE_OK: opening history and loading follow buttons reused Home results");
            await WaitForLikedLayoutAsync(() => homeChartLeftLoading.Loading && homeChartRightLoading.Loading &&
                homeChartLeftLoading.Skeleton.Running && homeChartLeftLoading.Skeleton.ActualHeight > 300);
            if (homeChartStatus.IsVisible || !homeChart.IsVisible || homeChartRows.Count != 0)
                throw new InvalidOperationException("Slow trends must show row skeletons without a loading label or stale tracks.");
            transport.ChartReady.SetResult();
            await WaitForLikedLayoutAsync(() => homeSections.All(section => section.Root.IsVisible == (section.Key != "buzzing")) && libraryColumns == 6 &&
                collectionCards.Keys.Any(root => homeSections[0].Cards!.IsAncestorOf(root) && root.ActualWidth > 100));
            if (HomeItems("recommendations").Length != 12 || HomeItems("releases").Length != 6 || HomeItems("mixes").Length != 7 ||
                !HomeItems("made-for-you").Select(item => item.Title).SequenceEqual(new[] { "Daily Drops", "Weekly Wave" }) ||
                !HomeItems("trends").Select(item => item.Title).Take(3).SequenceEqual(new[] { "Hip Hop", "All Genres", "Electronic" }) || homePending.Count != 0)
                throw new InvalidOperationException("Personal Home did not bind the expected independent sections.");
            if (homeSections.Any(section => section.Key == "recent"))
                throw new InvalidOperationException("Removed Continue section is still on Home.");
            await WaitForLikedLayoutAsync(() => homeSections.All(section => !section.Loading.Skeleton.IsVisible));
            if (homeLikesCard.CornerRadius != 16 || homeLikesCard.Height != 88 || homeHistoryCard.CornerRadius != 16 ||
                homeLikesSubtitle.Text != "6 треков" || homeHistorySubtitle.Text.Length == 0)
                throw new InvalidOperationException("Home shortcuts lost their card shape or personal captions.");
            MoveActionPointer(new Point(2, 2));
            await WaitForLikedLayoutAsync(() => homeMix.Carousel.ActualHeight > 300 && !homeMix.Carousel.MotionActive && homeChartRows.Count == 10 &&
                !homeChartLeftLoading.Skeleton.IsVisible && !homeChartRightLoading.Skeleton.IsVisible);
            if (Environment.GetEnvironmentVariable("POOKIE_TRENDS_PROBE") == "1")
            {
                await ShowTrendsInViewportAsync();
                await VerifyTrendingActionsAsync(homeChartRows[0]);
                await VerifyTrendingQueueOriginAsync();
                await VerifyHomeGenreMenuAsync();
                return;
            }
            if (homeMix.Carousel.VisibleCoverCount != 5 || homeMix.Root.Children.OfType<Button>().Any())
                throw new InvalidOperationException("The hero must show five covers without a separate playback button.");
            if (libraryMixesUiSmoke)
            {
                player = null;
                await VerifyLibraryMixesUiAsync(transport);
                return;
            }
            await WaitForLoginFrameAsync(); CaptureUiPreview("home-wide");
            player = null;
            var still = homeMix.Carousel.FrontIndex;
            var stage = homeMix.Carousel.Bounds;
            MoveActionPointer(new Point(stage.Center.X + stage.Width * .26, stage.Center.Y - stage.Height * .24));
            await WaitForLikedLayoutAsync(() => homeMix.Carousel.ParallaxOffset.X > .4f && homeMix.Carousel.ParallaxOffset.Y < -.35f);
            await WaitForLikedLayoutAsync(() => !homeMix.Carousel.MotionActive);
            CaptureUiPreview("home-parallax");
            var aimed = homeMix.Carousel.ParallaxOffset;
            MoveActionPointer(new Point(2, 2));
            if (homeMix.Carousel.ParallaxOffset != aimed)
                throw new InvalidOperationException("Parallax snapped when the pointer left.");
            await WaitForLikedLayoutAsync(() => homeMix.Carousel.ParallaxOffset.X > 0 && homeMix.Carousel.ParallaxOffset.X < aimed.X);
            await WaitForLikedLayoutAsync(() => homeMix.Carousel.ParallaxOffset == Vector2.Zero && !homeMix.Carousel.MotionActive);
            if (homeMix.Carousel.FrontIndex != still) throw new InvalidOperationException("Parallax changed the selected mix.");

            var neighbor = (still + 2) % 7;
            var selectedMix = HomeItems("mixes")[neighbor];
            RouteWaveformClick(FindHomeMixPoint(neighbor));
            MoveActionPointer(FindHomeMixPoint(still, play: true));
            await WaitForLikedLayoutAsync(() => homeMix.Carousel.FrontIndex == neighbor && homeMix.Carousel.SelectedOverlayOpacity > .05);
            if (!homeMix.Carousel.MotionActive || !homeMix.Carousel.SelectedGlassReady)
                throw new InvalidOperationException("The new mix did not reveal its glass button during the turn.");
            CaptureUiPreview("home-glass-during-turn");
            await WaitForLikedLayoutAsync(() => homeMix.Carousel.FrontIndex == neighbor && !homeMix.Carousel.MotionActive);
            if (page.Value != Page.Home || playbackQueue.Context != null || homeMix.Carousel.VisibleCoverCount != 5)
                throw new InvalidOperationException("Selecting a side cover changed the page, playback or the number of visible covers.");
            CaptureUiPreview("home-mix-selected");
            RouteWaveformClick(FindHomeMixPoint(neighbor));
            await WaitForLikedLayoutAsync(() => page.Value == Page.LibraryCollection && libraryState.Displayed?.Key == selectedMix.Key);
            if (playbackQueue.Context != null) throw new InvalidOperationException("Opening the centered mix launched playback.");
            await NavigateHomeAsync();
            shellScroll.SetScrollOffsets(0, 0);
            await WaitForLikedLayoutAsync(() => shellPageScroll.IsReady && homeMix.Carousel.ActualHeight > 300 && !homeMix.Carousel.MotionActive);
            var playIndex = homeMix.Carousel.FrontIndex;
            var playPoint = FindHomeMixPoint(playIndex, play: true);
            await WaitForLikedLayoutAsync(() => homeMix.Carousel.SelectedGlassReady);
            MoveActionPointer(playPoint);
            await WaitForLikedLayoutAsync(() => homeMix.Carousel.SelectedOverlayOpacity > .999 && !homeMix.Carousel.MotionActive);
            CaptureUiPreview("home-glass-play");
            RouteWaveformClick(playPoint);
            await WaitForLikedLayoutAsync(() => playbackQueue.Context?.Key == HomeItems("mixes")[playIndex].Key && homeMix.Carousel.FrontIndex == playIndex);
            current = playbackQueue.Current!.Track;
            isPlaying.Value = true;
            RefreshHomeMixPlayback();
            await WaitForLikedLayoutAsync(() => homeMix.Carousel.SelectedMixIsPlaying && homeMix.Carousel.PlayingEmphasis > .99 && !homeMix.Carousel.MotionActive);
            homeMix.Carousel.Focus();
            RouteSettingsKey(Key.Right);
            var manualIndex = (playIndex + 1) % 7;
            await WaitForLikedLayoutAsync(() => homeMix.Carousel.FrontIndex == manualIndex && homeMix.Carousel.FrontCoverEmphasis > .99 && !homeMix.Carousel.MotionActive);
            await Task.Delay(3400, lifetime.Token);
            if (homeMix.Carousel.FrontIndex != manualIndex || homeMix.Carousel.MotionActive || homeMix.Carousel.SelectedMixIsPlaying)
                throw new InvalidOperationException("Playback moved the orbit away from a settled manual selection.");
            current = null;
            isPlaying.Value = false;
            playbackQueue.Clear();
            RefreshHomeMixPlayback();
            var mixPoint = FindHomeMixPoint(homeMix.Carousel.FrontIndex);
            MoveActionPointer(mixPoint);
            RouteHomeCarouselDrag(mixPoint, new Point(mixPoint.X - 160, mixPoint.Y));
            await WaitForLikedLayoutAsync(() => homeMix.Carousel.FrontIndex != manualIndex && !homeMix.Carousel.MotionActive);
            if (playbackQueue.Context != null)
                throw new InvalidOperationException("Dragging a mix launched playback.");
            CaptureUiPreview("home-mixes");
            await ShowTrendsInViewportAsync();
            var picker = homeChartGenreSlot.Children.OfType<MaterialSelect>().Single();
            if (picker.SelectedText != "Все жанры" || !homeChartRows.Select(row => row.Track!.Id).SequenceEqual(transport.Chart.Take(10).Select(track => track.Id)) ||
                homeChartLeft.Children.Count != 5 || homeChartRight.Children.Count != 5)
                throw new InvalidOperationException("Home did not default to the general chart in SoundCloud order.");
            CaptureUiPreview("home-trending");
            await VerifyTrendingActionsAsync(homeChartRows[0]);
            await VerifyTrendingQueueOriginAsync();
            await VerifyHomeChartRefreshAsync(transport, picker);
            await VerifyHomeGenreMenuAsync();
            var chartScroll = shellScroll.VerticalOffset;
            transport.ChartReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
            picker.SelectedIndex = 0;
            await WaitForLikedLayoutAsync(() => homeChartLeftLoading.Loading && homeChartRightLoading.Loading &&
                homeChartLeftLoading.Skeleton.ActualHeight > 300 && shellPageScroll.IsReady);
            if (homeChartStatus.IsVisible || homeChartLeft.IsHitTestVisible || homeChartRight.IsHitTestVisible)
                throw new InvalidOperationException("Changing trends genres retained a loading label or interactive stale rows.");
            CaptureUiPreview("home-trending-loading");
            transport.ChartReady.SetResult();
            await WaitForLikedLayoutAsync(() => homeChartRows.Count == 10 && homeChartRows[0].Track?.Id == transport.Chart[^1].Id && shellPageScroll.IsReady &&
                !homeChartLeftLoading.Skeleton.IsVisible && !homeChartRightLoading.Skeleton.IsVisible);
            if (Math.Abs(shellScroll.VerticalOffset - chartScroll) > 1)
                throw new InvalidOperationException("Switching genres moved the page vertically.");
            ClickHomeElement(homeChartOpen);
            await WaitForLikedLayoutAsync(() => page.Value == Page.LibraryCollection &&
                libraryState.Displayed?.Key == "playlist:soundcloud:system-playlists:trending-by-genre:genre-0" &&
                libraryState.Collection?.Items.Length == transport.Chart.Length);
            await NavigateHomeAsync();
            shellScroll.SetScrollOffsets(0, 0);
            await WaitForLoginFrameAsync();
            homeScroll.SetScrollOffsets(0, 400); await WaitForLoginFrameAsync(); CaptureUiPreview("home-recommendations");
            if (homeScroll.VerticalOffset < 350) throw new InvalidOperationException("Home sections are not vertically scrollable.");
            shellScroll.SetScrollOffsets(0, 0);
            Window.WindowSize = WindowSize.Resizable(1000, 980, minWidth: 1000, minHeight: 680);
            var recommendations = homeSections.Single(section => section.Key == "recommendations");
            // A 1000-DIP native window rounds to physical pixels at fractional display DPI.
            await WaitForLikedLayoutAsync(() => libraryColumns == 4 && Math.Abs(homeMix.Carousel.ActualHeight - 310) < 1 &&
                recommendations.Cards!.ItemsSource.Count == 4);
            await WaitForLoginFrameAsync(); CaptureUiPreview("home-narrow");
            Window.WindowSize = WindowSize.Resizable(1400, 980, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => libraryColumns == 6 && recommendations.Cards!.ItemsSource.Count == 6);
            shellScroll.SetScrollOffsets(0, 0);
            await WaitForLoginFrameAsync();
            if (homeChart.Bounds.Bottom > recommendations.Root.Bounds.Top)
                throw new InvalidOperationException("The chart must appear above the discovery shelf.");
            shellScroll.SetScrollOffsets(0, shellScroll.VerticalOffset + recommendations.Root.Bounds.Y - startupHeader.Bounds.Bottom - 20);
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => collectionCards.Keys.Any(root => recommendations.Cards!.IsAncestorOf(root) && root.ActualWidth > 100));
            var root = collectionCards.Keys.First(root => recommendations.Cards!.IsAncestorOf(root) && root.ActualWidth > 100);
            var card = CollectionCard(root)!; var id = card.Item!.Track!.Id;
            CaptureUiPreview("home-card-before-hover");
            MoveActionPointer(new(card.Frame.Bounds.X + 12, card.Frame.Bounds.Y + 12));
            await WaitForLikedLayoutAsync(() => card.Playback.Opacity > .999);
            ClickHomeElement(card.Playback.PlaybackButton!);
            await WaitForLikedLayoutAsync(() => playbackQueue.Context?.Key == "home:recommendations");
            if (page.Value != Page.Home || playbackQueue.Current?.Track.Id != id || playbackQueue.Snapshot.Source.Count != 12)
                throw new InvalidOperationException("Home play button navigated or copied the wrong queue.");
            var queueIds = playbackQueue.Snapshot.Source.Select(entry => entry.Track.Id).ToArray();
            var reads = transport.HomeReads;
            ClickHomeElement(card.Title);
            await WaitForLikedLayoutAsync(() => page.Value == Page.Track && trackDetails.State?.Track.Id == id && !trackDetails.State.MetadataLoading);
            if (current != null || !queueIds.SequenceEqual(playbackQueue.Snapshot.Source.Select(entry => entry.Track.Id)))
                throw new InvalidOperationException("Home card navigation started playback or replaced its queue.");
            library.Played(transport.Recent[5]);
            await NavigateHomeAsync();
            if (HomeItems("recent")[0].Track?.Id != 106) throw new InvalidOperationException("Cached Home did not include the latest local playback.");
            if (transport.HomeReads != reads) throw new InvalidOperationException("Cached Home repeated section requests on return.");
            await VerifyLibraryMixesUiAsync(transport);
            transport.FailMixes = true;
            var chartBeforeError = homeChartRows.ToArray();
            await NavigateHomeAsync(force: true);
            if (!homeErrors.Contains("mixes") || HomeItems("recent").Length != 6 || HomeItems("recommendations").Length != 12 ||
                homeSections.Any(section => section.Shelf == null && !section.Root.IsVisible) ||
                !homeChartRows.SequenceEqual(chartBeforeError) || homeChartLeftLoading.Loading)
                throw new InvalidOperationException("One failed section cleared other Home content or has no retry indication.");
            transport.FailMixes = false;
            await NavigateHomeAsync(force: true);
            if (homeErrors.Count != 0 || HomeItems("mixes").Length != 7) throw new InvalidOperationException("Home refresh did not recover a failed section.");

            // Compact rows now live in the feed's recent sidebar; the former
            // standalone list is no longer attached to the feed page.
            library.ClearRecent();
            foreach (var track in transport.Recent.Reverse()) library.Played(track);
            await OpenFeedAsync(force:true);
            Window.Activate();
            shellScroll.SetScrollOffsets(0, 0);
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => Window.IsActive && shellPageScroll.IsReady && feedSidebarRows.Any(row => row.Track?.Id == 101 && row.Root.ActualWidth > 100));
            var row = feedSidebarRows.First(row => row.Track?.Id == 101);
            if (row.Title.ActualWidth > row.Root.ActualWidth / 2) throw new InvalidOperationException("Short compact title stretches across the row.");
            MoveActionPointer(new(row.Title.Bounds.Right + 60, row.Title.Bounds.Y + 8));
            if (row.Title.Opacity != 1) throw new InvalidOperationException("Empty row space triggers the title link hover.");
            var restingTitle = row.Title.Foreground;
            var titlePoint = SettingsCenter(row.Title);
            MoveActionPointer(titlePoint);
            var hoveredTitle = Color.FromArgb((byte)Math.Round(restingTitle.A*.72),restingTitle.R,restingTitle.G,restingTitle.B);
            await WaitForLikedLayoutAsync(() => row.Title.Foreground == hoveredTitle);
            if (row.Title.Opacity != 1)
                throw new InvalidOperationException("Actual title lost its foreground hover or allocated an opacity layer.");
            playbackQueue.Clear(); MoveActionPointer(new(row.Cover.Bounds.X + 10, row.Cover.Bounds.Y + 10));
            await WaitForLikedLayoutAsync(() => row.Overlay.Opacity > .999);
            ClickHomeElement(row.PlaybackButton);
            await WaitForLikedLayoutAsync(() => playbackQueue.Current?.Track.Id == 101);
            if (page.Value != Page.Feed) throw new InvalidOperationException("Compact play button opened the track page.");
            ClickHomeElement(row.Title);
            await WaitForLikedLayoutAsync(() => page.Value == Page.Track && trackDetails.State?.Track.Id == 101);
            libraryState.Likes = new(transport.Recent, null); ShowLibraryTracks(); libraryState.LikesMode.Value = TrackViewMode.Cards; RefreshLikedViews();
            // Recycled tiles still have their old bounds until the new page is arranged.
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => likedTiles.Values.Any(tile => tile.Track?.Id == 101 && likedGrid.IsAncestorOf(tile.Root) && tile.Root.ActualWidth > 100));
            var tile = likedTiles.Values.First(tile => tile.Track?.Id == 101 && likedGrid.IsAncestorOf(tile.Root));
            playbackQueue.Clear(); MoveActionPointer(new(tile.Cover.Bounds.X + 10, tile.Cover.Bounds.Y + 10));
            await WaitForLikedLayoutAsync(() => tile.OverlayOpacity > .999);
            ClickHomeElement(tile.PlaybackButton);
            await WaitForLikedLayoutAsync(() => playbackQueue.Current?.Track.Id == 101);
            if (page.Value != Page.LibraryTracks) throw new InvalidOperationException("Liked tile play button opened the track page.");
            ClickHomeElement(tile.Title);
            await WaitForLikedLayoutAsync(() => page.Value == Page.Track && trackDetails.State?.Track.Id == 101);
            transport.RelatedReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var late = NavigateHomeAsync(force: true);
            await WaitForLikedLayoutAsync(() => homePending.Contains("recommendations"));
            api.Session = new("otherfixture", "fixture-token", "Test"); me = new() { Id = 43 }; ClearLibraryData();
            transport.RelatedReady.SetResult(); await late;
            if (homeContent != null || homeSession != null) throw new InvalidOperationException("Cleared account retained personal Home data.");
            Console.WriteLine("HOME_UI_OK: five-cover orbit, pointer parallax with a smooth idle return, selection, keyboard/drag and cover playback, ranked genre charts and in-place refresh, independent loading, responsive grids, shortcuts, cache/retry, account isolation and track links");
        }
        catch (Exception error)
        { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("HOME_UI_FAILED: " + error); }
        finally
        {
            if (OperatingSystem.IsWindows()) ProbeSetWindowPos(Window.Handle, -2, 0, 0, 0, 0, 0x13);
            player = originalPlayer; Window.Close();
        }
    }

    private async Task VerifyNewAccountHomeAsync(HomeFixtureTransport transport)
    {
        transport.NewAccount = true;
        var buzzing = homeSections.Single(section => section.Key == "buzzing");
        await NavigateHomeAsync(force: true);
        if (!buzzing.Root.IsVisible || buzzing.BoundItems.Length != 4 || buzzing.BoundItems[0].Title != "Buzzing Electronic" ||
            homeSections.Any(section => section != buzzing && section.Root.IsVisible) ||
            homeShortcuts.IsVisible || homeMix.Root.IsVisible || homeChart.IsVisible || !homeGenres.IsVisible)
            throw new InvalidOperationException("A first visit must show public playlists without empty personal shelves.");
        var card = collectionPlaybackViews.Single(pair => buzzing.Root.IsAncestorOf(pair.Key) && pair.Value.Item?.Playlist?.Id == 701).Value;
        await WaitForLikedLayoutAsync(() => !buzzing.Loading.Skeleton.IsVisible && card.Cover.Source != null && card.Title.ActualWidth > 0);
        CaptureUiPreview("home-new-account");
        Window.WindowSize = WindowSize.Resizable(1000, 680, minWidth: 1000, minHeight: 680);
        await WaitForLikedLayoutAsync(() => Window.ClientSize.Width == 1000 && card.Title.Bounds.Bottom <= Window.ClientSize.Height);
        CaptureUiPreview("home-new-account-narrow");
        var reads = transport.BuzzingReads;
        ClickHomeElement(card.Title);
        await WaitForLikedLayoutAsync(() => page.Value == Page.LibraryCollection && libraryState.Collection?.Items.FirstOrDefault()?.Track?.Id == 601);
        await NavigateHomeAsync();
        if (reads != transport.BuzzingReads) throw new InvalidOperationException("Cached Home fetched Buzzing again.");
        transport.FailBuzzing = true;
        await NavigateHomeAsync(force: true);
        if (buzzing.BoundItems.Length != 4 || !homeBuzzingRetry.IsVisible)
            throw new InvalidOperationException("Refreshing an unavailable catalog lost the cached playlist.");
        ClearHome();
        await NavigateHomeAsync(force: true);
        if (!homeGenres.IsVisible || !homeBuzzingRetry.IsVisible || buzzing.BoundItems.Length != 0)
            throw new InvalidOperationException("An unavailable catalog left a new listener without discovery actions.");
        transport.FailBuzzing = false;
        await WaitForLoginFrameAsync();
        ClickHomeElement(homeBuzzingRetry);
        await WaitForLikedLayoutAsync(() => buzzing.BoundItems.Length == 4 && !homeBuzzingRetry.IsVisible);
        transport.EmptyBuzzing = true;
        await NavigateHomeAsync(force: true);
        if (buzzing.Root.IsVisible || !homeGenres.IsVisible)
            throw new InvalidOperationException("An empty catalog must offer genre search.");
        await WaitForLoginFrameAsync();
        ClickHomeElement(homeGenres.Children.OfType<StackPanel>().Single().Children.OfType<Button>().First());
        await WaitForLikedLayoutAsync(() => page.Value == Page.Search && transport.GenreSearched);
        Window.WindowSize = WindowSize.Resizable(1400, 980, minWidth: 1000, minHeight: 680);
        Console.WriteLine("HOME_NEW_ACCOUNT_OK: public playlists, cached refresh, retry and genre search");
    }

    private async Task ShowTrendsInViewportAsync()
    {
        var chartTop = startupHeader.Bounds.Bottom + 20;
        shellScroll.SetScrollOffsets(0, shellScroll.VerticalOffset + homeChart.Bounds.Y - chartTop);
        await WaitForLikedLayoutAsync(() => shellPageScroll.IsReady && !homeMix.Carousel.MotionActive && Math.Abs(homeChart.Bounds.Y - chartTop) < 2 &&
            homeChartOpen.Bounds.Y > startupHeader.Bounds.Bottom && homeChartOpen.Bounds.Bottom < homeScroll.Bounds.Bottom);
    }

    private async Task VerifyHomeGenreMenuAsync()
    {
        var picker = homeChartGenreSlot.Children.OfType<MaterialSelect>().Single();
        var previousSize = Window.WindowSize;
        var previousViewport = Window.Content!.Bounds.Size;
        var previousOffset = shellScroll.VerticalOffset;
        try
        {
            Window.WindowSize = WindowSize.Resizable(1000, 680, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => Window.Content!.Bounds.Size == new Size(1000, 680) && shellPageScroll.IsReady);
            foreach (var offset in new[] { -8, 8 })
            {
                var viewport = Window.Content!.Bounds;
                var y = viewport.Center.Y - picker.ActualHeight / 2 + offset;
                for (var attempt = 0; attempt < 5 && Math.Abs(picker.Bounds.Y - y) > 2; attempt++)
                {
                    shellScroll.SetScrollOffsets(0, shellScroll.VerticalOffset + picker.Bounds.Y - y);
                    await WaitForLoginFrameAsync();
                }
                if (Math.Abs(picker.Bounds.Y - y) > 2)
                    throw new InvalidOperationException($"Could not center genre trigger {picker.Bounds} at {y}, shell={shellScroll.VerticalOffset}/{SmoothScroll.Maximum(shellScroll)}, inner={homeScroll.VerticalOffset}, chart={homeChart.Bounds}, viewport={viewport}.");
                ClickHomeElement(picker);
                await WaitForLikedLayoutAsync(() => picker.IsDropDownOpen && picker.MenuReveal == 1);
                var menu = picker.Menu!;
                var above = picker.Bounds.Y - viewport.Y - 16;
                var below = viewport.Bottom - picker.Bounds.Bottom - 16;
                var expectedTop = below > above ? picker.Bounds.Bottom + 8 : viewport.Y + 8;
                if (menu.ActualHeight >= picker.MaxDropDownHeight || Math.Abs(menu.ActualHeight - Math.Max(above, below)) > 1 ||
                    Math.Abs(menu.Bounds.Y - expectedTop) > 1)
                    throw new InvalidOperationException($"Genre menu {menu.Bounds} does not fit the roomier side of {picker.Bounds} in {viewport}.");
                CaptureUiPreview(offset < 0 ? "trending-menu-below" : "trending-menu-above");
                RouteSettingsKey(Key.End);
                await WaitForLikedLayoutAsync(() => menu.Options[^1].IsFocused && menu.Bounds.Contains(menu.Options[^1].Bounds.Center));
                RouteSettingsKey(Key.Escape);
                await WaitForLikedLayoutAsync(() => !picker.IsDropDownOpen && picker.MenuReveal == 0);
            }
            Console.WriteLine("TRENDING_MENU_OK: the scrollable genre list fits above and below its trigger at 1000x680.");
        }
        finally
        {
            picker.IsDropDownOpen = false;
            Window.WindowSize = previousSize;
            await WaitForLikedLayoutAsync(() => Window.Content!.Bounds.Size == previousViewport && shellPageScroll.IsReady);
            shellScroll.SetScrollOffsets(0, previousOffset);
            await WaitForLoginFrameAsync();
        }
    }

    private async Task VerifyTrendingQueueOriginAsync()
    {
        var chart = homeChartDetail!;
        const int index = 1;
        var tracks = chart.Tracks.Tracks.ToArray();
        tracks[index] = tracks[index] with { Policy = "SNIP", Access = "preview" };
        SetHomeChartDetail(chart with { Tracks = chart.Tracks with { Tracks = tracks } });
        var row = homeChartRows[index];
        MoveActionPointer(row.Cover.Bounds.Center);
        await WaitForLikedLayoutAsync(() => row.Overlay.Opacity > .999);
        if (!row.PlaybackButton.IsEnabled) throw new InvalidOperationException("Chart metadata disabled a resolvable track.");
        ClickHomeElement(row.PlaybackButton);
        void VerifyQueue()
        {
            var queue = playbackQueue.Snapshot;
            if (queue.Context?.Key != chart.Item.Key || queue.Current?.Track.Id != tracks[index].Id ||
                !queue.ContextUpcoming.Select(entry => entry.Track.Id).SequenceEqual(tracks.Skip(index + 1).Select(track => track.Id)))
                throw new InvalidOperationException("Starting a preview-listed track lost the following chart tracks.");
        }
        VerifyQueue();
        playbackQueue.Clear();
        ClickHomeElement(row.Title);
        await WaitForLikedLayoutAsync(() => page.Value == Page.Track && trackDetails.State?.Track.Id == tracks[index].Id && shellPageScroll.IsReady);
        if (playbackQueue.Current != null) throw new InvalidOperationException("Opening chart track details started playback.");
        ClickHomeElement(trackDetails.PlayButton);
        VerifyQueue();
        await pageCoordinator.MoveAsync(-1);
        await WaitForLikedLayoutAsync(() => page.Value == Page.Home && shellPageScroll.IsReady);
        SetHomeChartDetail(chart);
        playbackQueue.Clear(); RefreshQueue();
        Console.WriteLine("TRENDING_QUEUE_ORIGIN_OK: preview-listed selection and following chart tracks from the row and detail page");
    }

    private async Task VerifyHomeChartRefreshAsync(HomeFixtureTransport transport, MaterialSelect picker)
    {
        var previous = homeChartRows.ToArray();
        var focused = previous[0].PlaybackButton;
        MoveActionPointer(previous[0].Cover.Bounds.Center);
        await WaitForLikedLayoutAsync(() => focused.IsHitTestVisible);
        if (!focused.Focus()) throw new InvalidOperationException("Could not focus a retained trends row.");
        var offset = shellScroll.VerticalOffset;
        var reads = transport.ChartReads;
        var chart = transport.Chart.ToArray();
        (chart[0], chart[6]) = (chart[6], chart[0] with { PlaybackCount = 1234 });
        (chart[2], chart[10]) = (chart[10], chart[2]);
        transport.Chart = chart;
        transport.ChartReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await LoadHomeAsync(force: true);
        await WaitForLikedLayoutAsync(() => transport.ChartReads == reads + 1);
        if (homeChartLeftLoading.Skeleton.IsVisible || homeChartRightLoading.Skeleton.IsVisible ||
            !homeChartRows.SequenceEqual(previous) || !focused.IsFocused ||
            !ReferenceEquals(homeChartGenreSlot.Children.Single(), picker))
            throw new InvalidOperationException("A pending trends refresh hid the current chart or replaced its controls.");

        transport.ChartReady.SetResult();
        var motion = (LibraryItemMotion)previous[0].Root.LogicalParent!;
        var oldPosition = motion.PaintedPosition;
        await WaitForLikedLayoutAsync(() => ReferenceEquals(homeChartRows[6], previous[0]));
        await WaitForLoginFrameAsync();
        if (!motion.Moving || motion.PaintedPosition == new Point(motion.Bounds.X, motion.Bounds.Y))
            throw new InvalidOperationException($"Trends reorder did not animate from {oldPosition}, painted {motion.PaintedPosition}, bounds {motion.Bounds}, chart {homeChartColumns.Bounds}, viewport {homeScroll.Bounds}.");
        if (!ReferenceEquals(homeChartRows[0], previous[6]) || !ReferenceEquals(homeChartRows[1], previous[1]) ||
            previous[0].Track?.PlaybackCount != 1234 || homeChartRows[2].Track?.Id != chart[2].Id ||
            previous[2].Root.FindVisualRoot() == Window || !focused.IsFocused ||
            Math.Abs(shellScroll.VerticalOffset - offset) > 1)
            throw new InvalidOperationException("A trends update lost row identity, scroll position, focus or updated data.");
        await WaitForLikedLayoutAsync(() => !motion.Moving);

        transport.FailChart = true;
        await LoadHomeAsync(force: true);
        await WaitForLikedLayoutAsync(() => homeChartRequest == null && homeChartFailed);
        if (!ReferenceEquals(homeChartRows[6], previous[0]) || homeChartLeftLoading.Loading || homeChartStatus.IsVisible)
            throw new InvalidOperationException("A failed trends refresh hid the last successful chart.");
        transport.FailChart = false;
        Window.FocusManager.ClearFocus();
        MoveActionPointer(new Point(2, 2));
    }

    private void SeedHomeMixArtwork()
    {
        Color[] colors = [Color.FromRgb(174, 73, 119), Color.FromRgb(78, 117, 196), Color.FromRgb(198, 87, 60),
            Color.FromRgb(58, 154, 127), Color.FromRgb(149, 106, 198), Color.FromRgb(224, 160, 80), Color.FromRgb(70, 142, 179)];
        const int side = 64;
        for (var i = 0; i < colors.Length; i++)
        {
            var pixels = new byte[side * side * 4];
            for (var y = 0; y < side; y++)
            for (var x = 0; x < side; x++)
            {
                var color = colors[i].Lerp(Color.FromRgb(26, 20, 30), ((x + y) % side) / (2d * side));
                if (y is >= 53 and <= 60 && x is >= 5 and <= 59) color = FixtureMixBadgeColor(i + 1);
                if (y is >= 55 and <= 59 && x is >= 8 and <= 25 && x % 4 != 0) color = Color.FromRgb(0, 0, 0);
                var offset = (y * side + x) * 4;
                pixels[offset] = color.B; pixels[offset + 1] = color.G; pixels[offset + 2] = color.R; pixels[offset + 3] = 255;
            }
            artworkLoader.CollectionImages[HomeFixtureTransport.MixArtwork(i + 1)] = ImageSource.FromBgraPixels(side, side, pixels);
        }
    }

    private static Color FixtureMixBadgeColor(int index)
    {
        Color[] colors = [Color.FromRgb(255, 101, 0), Color.FromRgb(82, 140, 216), Color.FromRgb(198, 42, 124),
            Color.FromRgb(18, 34, 85), Color.FromRgb(255, 210, 62), Color.FromRgb(48, 168, 127), Color.FromRgb(190, 190, 196)];
        return colors[index - 1];
    }

    private Point FindHomeMixPoint(int index, bool play = false)
    {
        var bounds = homeMix.Carousel.Bounds;
        bool Hits(double x, double y) => homeMix.Carousel.CardAt(new Point(x, y), out var badge) == index && badge == play;
        var inset = play ? 4 : 10;
        for (var y = bounds.Y + inset; y < bounds.Bottom - inset; y += 4)
            for (var x = bounds.X + inset; x < bounds.Right - inset; x += 4)
                if (Hits(x, y) && Hits(x - inset, y - inset) && Hits(x + inset, y + inset))
                    return new Point(x, y);
        throw new InvalidOperationException($"Mix {index} has no visible {(play ? "Play" : "body")} hit area.");
    }

    private void RouteHomeCarouselDrag(Point from, Point to)
    {
        var router = typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowInputRouter", throwOnError: true)!;
        var methods = router.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        var button = methods.Single(method => method.Name == "MouseButton" && method.GetParameters().Length == 10);
        var move = methods.Single(method => method.Name == "MouseMove" && method.GetParameters().Length == 7);
        button.Invoke(null, [Window, from, new Point(0, 0), MouseButton.Left, true, true, false, false, 1, ModifierKeys.None]);
        move.Invoke(null, [Window, to, new Point(0, 0), true, false, false, ModifierKeys.None]);
        button.Invoke(null, [Window, to, new Point(0, 0), MouseButton.Left, false, false, false, false, 1, ModifierKeys.None]);
    }

    private void ClickHomeElement(FrameworkElement element) =>
        RouteWaveformClick(new(element.Bounds.X + element.ActualWidth / 2, element.Bounds.Y + element.ActualHeight / 2));

    private sealed class HomeFixtureTransport : ISoundCloudBrowserTransport
    {
        internal const string Artwork = "https://i1.sndcdn.com/home-fixture-t500x500.jpg";
        internal static string MixArtwork(int index) => $"https://i1.sndcdn.com/home-mix-{index}-t500x500.jpg";
        public SoundCloudTransportCapabilities Capabilities => SoundCloudTransportCapabilities.Read |
            SoundCloudTransportCapabilities.TrackLikes | SoundCloudTransportCapabilities.SystemPlaylistPrivacy;
        internal bool MixPublic, FailMixPrivacy;
        internal long MixListener = 42;
        internal int MixPrivacyWrites;
        internal TaskCompletionSource? MixWriteGate;
        public async Task SetSystemPlaylistPublicAsync(string urn, bool isPublic, CancellationToken token = default)
        {
            if (urn != "soundcloud:system-playlists:your-moods:42:1") throw new InvalidOperationException("Unexpected mix");
            MixPrivacyWrites++;
            if (MixWriteGate is { } gate) await gate.Task.WaitAsync(token);
            if (FailMixPrivacy) throw new HttpRequestException("Fixture: mix privacy update failed");
            MixPublic = isPublic;
        }
        internal bool FailMixes, FailChart;
        internal bool NewAccount, FailBuzzing, EmptyBuzzing, GenreSearched;
        internal int BuzzingReads;
        internal int HomeReads, ChartReads, MixReads;
        internal TaskCompletionSource RelatedReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? ChartReady;
        internal SoundCloudTrack[] Recent { get; } = Enumerable.Range(101, 6).Select(id => Track(id, id - 100,
            new[] { "Тихая гавань", "Там, где свет", "Волны", "После полуночи", "Новый день", "До весны" }[id - 101])).ToArray();
        internal SoundCloudTrack[] Chart { get; set; } = Enumerable.Range(1, 12)
            .Select(index => Track(600 + index, 30 + index, "Трек из чарта " + index)).ToArray();
        private static SoundCloudTrack Track(long id, long artist, string title) => new()
        { Id = id, Title = title, Duration = 180000, ArtworkUrl = Artwork, CreatedAt = DateTimeOffset.UtcNow.AddDays(-2).ToString("O"),
          User = new() { Id = artist, Username = "Исполнитель " + artist }, PermalinkUrl = "https://soundcloud.com/fixture/track-" + id };
        private static JsonDocument Tracks(IEnumerable<SoundCloudTrack> tracks) => JsonDocument.Parse("{\"collection\":[" +
            string.Join(',', tracks.Select(track => JsonSerializer.Serialize(track, SoundCloudJson.Default.SoundCloudTrack))) + "]}");
        public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            var path = uri.AbsolutePath;
            if (NewAccount)
            {
                if (path is "/me/track_likes/ids" or "/me/playlist_likes/ids" or "/me/playlist_reposts/ids" or "/users/43/followings/ids")
                    return JsonDocument.Parse("[]");
                if (path is "/me/play-history/contexts" or "/me/play-history/tracks" or "/users/43/likes" or "/stream" or "/mixed-selections")
                    return Tracks([]);
                if (path == "/resolve" && Uri.UnescapeDataString(uri.Query).Contains("https://soundcloud.com/buzzing-playlists"))
                {
                    BuzzingReads++;
                    if (FailBuzzing) throw new HttpRequestException("Fixture: catalog unavailable");
                    return JsonDocument.Parse("""{"kind":"user","id":77,"username":"Buzzing"}""");
                }
                if (path == "/users/77/playlists_without_albums")
                    return EmptyBuzzing ? Tracks([]) : JsonSerializer.SerializeToDocument(new { collection =
                        new[] { "Electronic", "Hip Hop", "Pop", "R&B" }.Select((genre, index) => new {
                            kind = "playlist", id = 701 + index, title = "Buzzing " + genre, track_count = 12, artwork_url = MixArtwork(index + 1) }) });
                if (path == "/playlists/701") return JsonSerializer.SerializeToDocument(new SoundCloudPlaylist {
                    Id = 701, Title = "Buzzing Electronic", Tracks = Chart, TrackCount = Chart.Length, ArtworkUrl = MixArtwork(1) }, SoundCloudJson.Default.SoundCloudPlaylist);
                if (path is "/search/playlists" or "/search/playlists_without_albums")
                {
                    GenreSearched = Uri.UnescapeDataString(uri.Query).Contains("q=Hip Hop");
                    return Tracks([]);
                }
            }
            if (path is "/me/play-history/contexts" or "/me/play-history/tracks" or "/users/42/likes" or "/me/track_likes/ids" or "/stream" or "/mixed-selections") HomeReads++;
            if (path is "/me/play-history/contexts" or "/me/play-history/tracks" or "/users/42/likes") return Tracks(Recent);
            if (path == "/me/track_likes/ids") return JsonDocument.Parse("[101,102,103,104,105,106]");
            if (path == "/users/42/followings/ids") { HomeReads++; return JsonDocument.Parse("[7,8,9]"); }
            if (path is "/me/library/all" or "/me/library/stations" or "/users/42/followings")
                return JsonDocument.Parse("{\"collection\":[]}");
            if (path == "/stream") return Tracks(Enumerable.Range(301, 6).Select(id => Track(id, 7 + id % 3, "Новый релиз " + (id - 300))));
            if (path == "/mixed-selections")
            {
                MixReads++;
                if (FailMixes) throw new HttpRequestException("Fixture: mixes unavailable");
                static object Playlist(string urn, string title, string description, string artwork = Artwork) => new
                {
                    kind = "system-playlist", id = "soundcloud:system-playlists:" + urn, title,
                    short_description = description, artwork_url = artwork, track_count = 30
                };
                var genres = new[] { "Hip Hop", "All Genres", "Electronic", "Trap", "Indie", "Dance", "Pop", "Rock", "Ambient", "Techno", "Jazz", "Metal" };
                return JsonSerializer.SerializeToDocument(new
                {
                    collection = new[]
                    {
                        new { items = Enumerable.Range(1, 7).Select(id => Playlist($"your-moods:42:{id}", $"Your Mix {id}", "Fixture artists", MixArtwork(id))).ToArray() },
                        new { items = new[] { Playlist("new-for-you::test", "Daily Drops", "New releases"), Playlist("weekly::test", "Weekly Wave", "Weekly discoveries") } },
                        new { items = genres.Select((genre, index) => Playlist("trending-by-genre:" + (index == 1 ? "all-genres" : "genre-" + index), genre, "Trending")).ToArray() }
                    }
                });
            }
            if (path.EndsWith("/related"))
            {
                await RelatedReady.Task.WaitAsync(cancellationToken);
                var seed = long.Parse(path.Split('/')[2]);
                var start = seed < 200 ? 201 : 401 + (int)(seed % 3) * 100;
                return Tracks(Enumerable.Range(start, 18).Select(id => Track(id, 20 + (id - start) / 2, "Открытие " + (id - 200))));
            }
            if (path.StartsWith("/system-playlists/"))
            {
                var urn = Uri.UnescapeDataString(path["/system-playlists/".Length..]);
                if (urn.Contains(":trending-by-genre:"))
                {
                    ChartReads++;
                    if (ChartReady is { } ready) await ready.Task.WaitAsync(cancellationToken);
                    if (FailChart) throw new HttpRequestException("Fixture: chart unavailable");
                }
                var hipHop = urn.EndsWith(":genre-0");
                var general = urn.EndsWith(":all-genres");
                var entries = hipHop ? Chart.Reverse().ToArray() : general ? Chart : Recent;
                var artwork = urn.Contains(":your-moods:") && int.TryParse(urn.Split(':')[^1], out var mixIndex) ? MixArtwork(mixIndex) : Artwork;
                var mix = new SoundCloudPlaylist { Urn = urn, Title = hipHop ? "Hip Hop" : general ? "All Genres" : "Your Mix " + urn.Split(':')[^1],
                    Tracks = entries, TrackCount = entries.Length, ArtworkUrl = artwork, IsPublic = MixPublic,
                    MadeFor = new() { Id = MixListener, Username = "Слушатель" }, Permalink = urn["soundcloud:system-playlists:".Length..],
                    Genre = "Electronic", TagList = "\"Alternative Rock\" ambient electronic",
                    Description = "Исполнитель 1, Исполнитель 2, Исполнитель 3", ShortDescription = "Fixture artists" };
                return JsonDocument.Parse(JsonSerializer.Serialize(mix, SoundCloudJson.Default.SoundCloudPlaylist));
            }
            if (path.StartsWith("/tracks/"))
            {
                var id = long.Parse(path.Split('/')[2]);
                var track = Recent.FirstOrDefault(track => track.Id == id) ?? Track(id, 20 + (id - 201) / 2, "Открытие " + (id - 200));
                return JsonDocument.Parse(JsonSerializer.Serialize(track, SoundCloudJson.Default.SoundCloudTrack));
            }
            throw new InvalidOperationException("Unexpected Home fixture request: " + path);
        }
        public Task<JsonDocument> ReadTrackAsync(TrackReadRequest request, CancellationToken cancellationToken = default) => Task.FromResult(JsonDocument.Parse(
            request.Kind == "sidebar" ? "{\"data\":{\"playlists\":[],\"albums\":[]}}" :
            "{\"data\":{\"trackComments\":{\"comments\":[],\"pageInfo\":{\"hasNextPage\":false}}}}"));
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
