using System.Numerics;
using System.Runtime.CompilerServices;
using Aprillz.MewUI.Rendering;
using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_wholeFrames")]
    private static extern ref int WholeFrames(Window window);

    private sealed class HomeRenderClock : TimeProvider
    {
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        internal TimeSpan Elapsed { get; set; }
        public override long GetTimestamp() => Elapsed.Ticks;
    }

    private sealed class HomeRenderDevice : IGpuInteropInvalidationSource
    {
        public event EventHandler<GpuInteropInvalidatedEventArgs>? GpuInteropInvalidated;
        internal void LoseDevice() => GpuInteropInvalidated?.Invoke(this, new(GpuInteropInvalidationReason.DeviceLost));
    }

    private async Task VerifyHomeFrameRecoveryAsync()
    {
        var device = new HomeRenderDevice();
        var clock = new HomeRenderClock();
        using var recovery = new WindowFrameRecovery(Window, device, clock);
        var previous = WindowPresentation.HoldFrame(Window);
        WindowPresentation.HoldFrame(Window) = () =>
        {
            if (previous?.Invoke() == true) return true;
            recovery.BeforeRender();
            return false;
        };
        try
        {
            var surface = WindowPresentation.RetainedFrame(Window);
            var count = WholeFrames(Window);
            recovery.RequestRepaint();
            await WaitForLoginFrameAsync();
            if (WholeFrames(Window) == count || surface != WindowPresentation.RetainedFrame(Window))
                throw new InvalidOperationException("Restoring Home must repaint the full frame without reallocating its surface.");

            recovery.Deactivated();
            clock.Elapsed = TimeSpan.FromMinutes(30);
            recovery.ObserveExposure();
            await WaitForLoginFrameAsync();
            if (surface != null && (!surface.IsDisposed || WindowPresentation.RetainedFrame(Window) is not { IsDisposed: false }))
                throw new InvalidOperationException("Uncovering Home without focus kept the old frame.");
            surface = WindowPresentation.RetainedFrame(Window);
            device.LoseDevice();
            recovery.RequestRepaint();
            await WaitForLoginFrameAsync();
            if (surface != null && (!surface.IsDisposed || WindowPresentation.RetainedFrame(Window) is not { IsDisposed: false }))
                throw new InvalidOperationException("Home reused a lost render surface.");
            Console.WriteLine("HOME_FRAME_RECOVERY_OK: full repaint, 30 min simulated occlusion without activation, simulated device loss, unchanged window size");
        }
        finally { WindowPresentation.HoldFrame(Window) = previous; }
    }

    private async Task VerifyHomeUiAsync()
    {
        var originalPlayer = _playbackState.AudioPlayer;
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
            _runtime.Api.Session = new("newfixture", "fixture-token", "Test"); _runtime.Api.BrowserTransport = transport;
            _identity.User = new() { Id = 43 }; _identity.SignedIn.Value = true;
            await _runtime.ImageDiskCache.WriteAsync(HomeFixtureTransport.Artwork, ArtworkFixtureBitmap(500), _runtime.Lifetime.Token);
            SeedHomeMixArtwork();
            await _account.ShowWorkspaceAsync();
            Window.Activate();
            if (!libraryMixesUiSmoke)
            {
                await VerifyNewAccountHomeAsync(transport);
                _library.ClearLibraryData();
                SeedHomeMixArtwork();
                transport.NewAccount = false;
                _social.LikedIdsReady = false;
            }
            _runtime.Api.Session = new("homefixture", "fixture-token", "Test"); _identity.User = new() { Id = 42, Username = "Home fixture" };
            var load = _home.NavigateHomeAsync();
            await WaitForLikedLayoutAsync(() => _home.HomeItems("recent").Length == 6 && _home.HomePending.Contains("recommendations"));
            if (!_home.HomeSections.Single(section => section.Key == "recommendations").Loading.Skeleton.IsVisible)
                throw new InvalidOperationException("Slow recommendation request hid the loaded recent section or lost its skeleton.");
            transport.RelatedReady.SetResult(); await load;
            var readsAfterHome = transport.HomeReads;
            await _library.Overview.LoadAsync("history");
            await _social.LoadFollowingAsync();
            if (transport.HomeReads != readsAfterHome)
                throw new InvalidOperationException("Fresh Home history or following IDs fetched twice.");
            Console.WriteLine("HOME_LIBRARY_REUSE_OK: opening history and loading follow buttons reused Home results");
            await WaitForLikedLayoutAsync(() => _home.HomeChartLeftLoading.Loading && _home.HomeChartRightLoading.Loading &&
                _home.HomeChartLeftLoading.Skeleton.Running && _home.HomeChartLeftLoading.Skeleton.ActualHeight > 300);
            if (_home.HomeChartStatus.IsVisible || !_home.HomeChart.IsVisible || _home.HomeChartRows.Count != 0)
                throw new InvalidOperationException("Slow trends must show row skeletons without a loading label or stale tracks.");
            transport.ChartReady.SetResult();
            await WaitForLikedLayoutAsync(() => _home.HomeSections.All(section => section.Root.IsVisible == (section.Key != "buzzing")) && _likesState.LibraryColumns == 6 &&
                _libraryView.CollectionCards.Keys.Any(root => _home.HomeSections[0].Cards!.IsAncestorOf(root) && root.ActualWidth > 100));
            if (_home.HomeItems("recommendations").Length != 12 || _home.HomeItems("releases").Length != 6 || _home.HomeItems("mixes").Length != 7 ||
                !_home.HomeItems("made-for-you").Select(item => item.Title).SequenceEqual(new[] { "Daily Drops", "Weekly Wave" }) ||
                !_home.HomeItems("trends").Select(item => item.Title).Take(3).SequenceEqual(new[] { "Hip Hop", "All Genres", "Electronic" }) || _home.HomePending.Count != 0)
                throw new InvalidOperationException("Personal Home did not bind the expected independent sections.");
            if (_home.HomeSections.Any(section => section.Key == "recent"))
                throw new InvalidOperationException("Removed Continue section is still on Home.");
            await WaitForLikedLayoutAsync(() => _home.HomeSections.All(section => !section.Loading.Skeleton.IsVisible));
            if (_home.HomeLikesCard.CornerRadius != 16 || _home.HomeLikesCard.Height != 88 || _home.HomeHistoryCard.CornerRadius != 16 ||
                _home.HomeLikesSubtitle.Text != "6 треков" || _home.HomeHistorySubtitle.Text.Length == 0)
                throw new InvalidOperationException("Home shortcuts lost their card shape or personal captions.");
            MoveActionPointer(new Point(2, 2));
            await WaitForLikedLayoutAsync(() => _home.HomeMix.Carousel.ActualHeight > 300 && !_home.HomeMix.Carousel.MotionActive && _home.HomeChartRows.Count == 10 &&
                !_home.HomeChartLeftLoading.Skeleton.IsVisible && !_home.HomeChartRightLoading.Skeleton.IsVisible);
            if (!libraryMixesUiSmoke) await VerifyHomeFrameRecoveryAsync();
            if (Environment.GetEnvironmentVariable("POOKIE_TRENDS_PROBE") == "1")
            {
                await ShowTrendsInViewportAsync();
                await VerifyTrendingActionsAsync(_home.HomeChartRows[0]);
                await VerifyTrendingQueueOriginAsync();
                await VerifyHomeGenreMenuAsync();
                return;
            }
            if (_home.HomeMix.Carousel.VisibleCoverCount != 5 || _home.HomeMix.Root.Children.OfType<Button>().Any())
                throw new InvalidOperationException("The hero must show five covers without a separate playback button.");
            if (libraryMixesUiSmoke)
            {
                _playbackState.AudioPlayer = null;
                await VerifyLibraryMixesUiAsync(transport);
                return;
            }
            await WaitForLoginFrameAsync(); CaptureUiPreview("home-wide");
            _playbackState.AudioPlayer = null;
            var still = _home.HomeMix.Carousel.FrontIndex;
            var stage = _home.HomeMix.Carousel.Bounds;
            MoveActionPointer(new Point(stage.Center.X + stage.Width * .26, stage.Center.Y - stage.Height * .24));
            await WaitForLikedLayoutAsync(() => _home.HomeMix.Carousel.ParallaxOffset.X > .4f && _home.HomeMix.Carousel.ParallaxOffset.Y < -.35f);
            await WaitForLikedLayoutAsync(() => !_home.HomeMix.Carousel.MotionActive);
            CaptureUiPreview("home-parallax");
            var aimed = _home.HomeMix.Carousel.ParallaxOffset;
            MoveActionPointer(new Point(2, 2));
            if (_home.HomeMix.Carousel.ParallaxOffset != aimed)
                throw new InvalidOperationException("Parallax snapped when the pointer left.");
            await WaitForLikedLayoutAsync(() => _home.HomeMix.Carousel.ParallaxOffset.X > 0 && _home.HomeMix.Carousel.ParallaxOffset.X < aimed.X);
            await WaitForLikedLayoutAsync(() => _home.HomeMix.Carousel.ParallaxOffset == Vector2.Zero && !_home.HomeMix.Carousel.MotionActive);
            if (_home.HomeMix.Carousel.FrontIndex != still) throw new InvalidOperationException("Parallax changed the selected mix.");

            var neighbor = (still + 2) % 7;
            var selectedMix = _home.HomeItems("mixes")[neighbor];
            RouteWaveformClick(FindHomeMixPoint(neighbor));
            MoveActionPointer(FindHomeMixPoint(still, play: true));
            await WaitForLikedLayoutAsync(() => _home.HomeMix.Carousel.FrontIndex == neighbor && _home.HomeMix.Carousel.SelectedOverlayOpacity > .05);
            if (!_home.HomeMix.Carousel.MotionActive || !_home.HomeMix.Carousel.SelectedGlassReady)
                throw new InvalidOperationException("The new mix did not reveal its glass button during the turn.");
            CaptureUiPreview("home-glass-during-turn");
            await WaitForLikedLayoutAsync(() => _home.HomeMix.Carousel.FrontIndex == neighbor && !_home.HomeMix.Carousel.MotionActive);
            if (_navigation.CurrentPage.Value != Page.Home || _queue.State.Context != null || _home.HomeMix.Carousel.VisibleCoverCount != 5)
                throw new InvalidOperationException("Selecting a side cover changed the page, playback or the number of visible covers.");
            CaptureUiPreview("home-mix-selected");
            RouteWaveformClick(FindHomeMixPoint(neighbor));
            await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.LibraryCollection && _libraryView.State.Displayed?.Key == selectedMix.Key);
            if (_queue.State.Context != null) throw new InvalidOperationException("Opening the centered mix launched playback.");
            await _home.NavigateHomeAsync();
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _home.HomeMix.Carousel.ActualHeight > 300 && !_home.HomeMix.Carousel.MotionActive);
            var playIndex = _home.HomeMix.Carousel.FrontIndex;
            var playPoint = FindHomeMixPoint(playIndex, play: true);
            await WaitForLikedLayoutAsync(() => _home.HomeMix.Carousel.SelectedGlassReady);
            MoveActionPointer(playPoint);
            await WaitForLikedLayoutAsync(() => _home.HomeMix.Carousel.SelectedOverlayOpacity > .999 && !_home.HomeMix.Carousel.MotionActive);
            CaptureUiPreview("home-glass-play");
            RouteWaveformClick(playPoint);
            await WaitForLikedLayoutAsync(() => _queue.State.Context?.Key == _home.HomeItems("mixes")[playIndex].Key && _home.HomeMix.Carousel.FrontIndex == playIndex);
            _playbackState.CurrentTrack = _queue.State.Current!.Track;
            _playbackState.IsPlaying.Value = true;
            _home.RefreshHomeMixPlayback();
            await WaitForLikedLayoutAsync(() => _home.HomeMix.Carousel.SelectedMixIsPlaying && _home.HomeMix.Carousel.PlayingEmphasis > .99 && !_home.HomeMix.Carousel.MotionActive);
            _home.HomeMix.Carousel.Focus();
            RouteSettingsKey(Key.Right);
            var manualIndex = (playIndex + 1) % 7;
            await WaitForLikedLayoutAsync(() => _home.HomeMix.Carousel.FrontIndex == manualIndex && _home.HomeMix.Carousel.FrontCoverEmphasis > .99 && !_home.HomeMix.Carousel.MotionActive);
            await Task.Delay(3400, _runtime.Lifetime.Token);
            if (_home.HomeMix.Carousel.FrontIndex != manualIndex || _home.HomeMix.Carousel.MotionActive || _home.HomeMix.Carousel.SelectedMixIsPlaying)
                throw new InvalidOperationException("Playback moved the orbit away from a settled manual selection.");
            _playbackState.CurrentTrack = null;
            _playbackState.IsPlaying.Value = false;
            _queue.State.Clear();
            _home.RefreshHomeMixPlayback();
            var mixPoint = FindHomeMixPoint(_home.HomeMix.Carousel.FrontIndex);
            MoveActionPointer(mixPoint);
            RouteHomeCarouselDrag(mixPoint, new Point(mixPoint.X - 160, mixPoint.Y));
            await WaitForLikedLayoutAsync(() => _home.HomeMix.Carousel.FrontIndex != manualIndex && !_home.HomeMix.Carousel.MotionActive);
            if (_queue.State.Context != null)
                throw new InvalidOperationException("Dragging a mix launched playback.");
            CaptureUiPreview("home-mixes");
            await ShowTrendsInViewportAsync();
            var picker = _home.HomeChartGenreSlot.Children.OfType<MaterialSelect>().Single();
            if (picker.SelectedText != "Все жанры" || !_home.HomeChartRows.Select(row => row.Track!.Id).SequenceEqual(transport.Chart.Take(10).Select(track => track.Id)) ||
                _home.HomeChartLeft.Children.Count != 5 || _home.HomeChartRight.Children.Count != 5)
                throw new InvalidOperationException("Home did not default to the general chart in SoundCloud order.");
            CaptureUiPreview("home-trending");
            await VerifyTrendingActionsAsync(_home.HomeChartRows[0]);
            await VerifyTrendingQueueOriginAsync();
            await VerifyHomeChartRefreshAsync(transport, picker);
            await VerifyHomeGenreMenuAsync();
            var chartScroll = _shellControls.ShellScroll.VerticalOffset;
            transport.ChartReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
            picker.SelectedIndex = 0;
            await WaitForLikedLayoutAsync(() => _home.HomeChartLeftLoading.Loading && _home.HomeChartRightLoading.Loading &&
                _home.HomeChartLeftLoading.Skeleton.ActualHeight > 300 && _shellControls.ShellPageScroll.IsReady);
            if (_home.HomeChartStatus.IsVisible || _home.HomeChartLeft.IsHitTestVisible || _home.HomeChartRight.IsHitTestVisible)
                throw new InvalidOperationException("Changing trends genres retained a loading label or interactive stale rows.");
            CaptureUiPreview("home-trending-loading");
            transport.ChartReady.SetResult();
            await WaitForLikedLayoutAsync(() => _home.HomeChartRows.Count == 10 && _home.HomeChartRows[0].Track?.Id == transport.Chart[^1].Id && _shellControls.ShellPageScroll.IsReady &&
                !_home.HomeChartLeftLoading.Skeleton.IsVisible && !_home.HomeChartRightLoading.Skeleton.IsVisible);
            if (Math.Abs(_shellControls.ShellScroll.VerticalOffset - chartScroll) > 1)
                throw new InvalidOperationException("Switching genres moved the page vertically.");
            ClickHomeElement(_home.HomeChartOpen);
            await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.LibraryCollection &&
                _libraryView.State.Displayed?.Key == "playlist:soundcloud:system-playlists:trending-by-genre:genre-0" &&
                _libraryView.State.Collection?.Items.Length == transport.Chart.Length);
            await _home.NavigateHomeAsync();
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            await WaitForLoginFrameAsync();
            _home.HomeScroll.SetScrollOffsets(0, 400); await WaitForLoginFrameAsync(); CaptureUiPreview("home-recommendations");
            if (_home.HomeScroll.VerticalOffset < 350) throw new InvalidOperationException("Home sections are not vertically scrollable.");
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            Window.WindowSize = WindowSize.Resizable(1000, 980, minWidth: 1000, minHeight: 680);
            var recommendations = _home.HomeSections.Single(section => section.Key == "recommendations");
            // A 1000-DIP native window rounds to physical pixels at fractional display DPI.
            await WaitForLikedLayoutAsync(() => _likesState.LibraryColumns == 4 && Math.Abs(_home.HomeMix.Carousel.ActualHeight - 310) < 1 &&
                recommendations.Cards!.ItemsSource.Count == 4);
            await WaitForLoginFrameAsync(); CaptureUiPreview("home-narrow");
            Window.WindowSize = WindowSize.Resizable(1400, 980, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => _likesState.LibraryColumns == 6 && recommendations.Cards!.ItemsSource.Count == 6);
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            await WaitForLoginFrameAsync();
            if (_home.HomeChart.Bounds.Bottom > recommendations.Root.Bounds.Top)
                throw new InvalidOperationException("The chart must appear above the discovery shelf.");
            _shellControls.ShellScroll.SetScrollOffsets(0, _shellControls.ShellScroll.VerticalOffset + recommendations.Root.Bounds.Y - _shellControls.StartupHeader.Bounds.Bottom - 20);
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => _libraryView.CollectionCards.Keys.Any(root => recommendations.Cards!.IsAncestorOf(root) && root.ActualWidth > 100));
            var root = _libraryView.CollectionCards.Keys.First(root => recommendations.Cards!.IsAncestorOf(root) && root.ActualWidth > 100);
            var card = _library.CollectionCard(root)!; var id = card.Item!.Track!.Id;
            CaptureUiPreview("home-card-before-hover");
            MoveActionPointer(new(card.Frame.Bounds.X + 12, card.Frame.Bounds.Y + 12));
            await WaitForLikedLayoutAsync(() => card.Playback.Opacity > .999);
            ClickHomeElement(card.Playback.PlaybackButton!);
            await WaitForLikedLayoutAsync(() => _queue.State.Context?.Key == "home:recommendations");
            if (_navigation.CurrentPage.Value != Page.Home || _queue.State.Current?.Track.Id != id || _queue.State.Snapshot.Source.Count != 12)
                throw new InvalidOperationException("Home play button navigated or copied the wrong queue.");
            var queueIds = _queue.State.Snapshot.Source.Select(entry => entry.Track.Id).ToArray();
            var reads = transport.HomeReads;
            ClickHomeElement(card.Title);
            await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Track && _track.Details.State?.Track.Id == id && !_track.Details.State.MetadataLoading);
            if (_playbackState.CurrentTrack != null || !queueIds.SequenceEqual(_queue.State.Snapshot.Source.Select(entry => entry.Track.Id)))
                throw new InvalidOperationException("Home card navigation started playback or replaced its queue.");
            _library.Catalog.Played(transport.Recent[5]);
            await _home.NavigateHomeAsync();
            if (_home.HomeItems("recent")[0].Track?.Id != 106) throw new InvalidOperationException("Cached Home did not include the latest local playback.");
            if (transport.HomeReads != reads) throw new InvalidOperationException("Cached Home repeated section requests on return.");
            await VerifyLibraryMixesUiAsync(transport);
            transport.FailMixes = true;
            var chartBeforeError = _home.HomeChartRows.ToArray();
            await _home.NavigateHomeAsync(force: true);
            if (!_home.HomeErrors.Contains("mixes") || _home.HomeItems("recent").Length != 6 || _home.HomeItems("recommendations").Length != 12 ||
                _home.HomeSections.Any(section => section.Shelf == null && !section.Root.IsVisible) ||
                !_home.HomeChartRows.SequenceEqual(chartBeforeError) || _home.HomeChartLeftLoading.Loading)
                throw new InvalidOperationException("One failed section cleared other Home content or has no retry indication.");
            transport.FailMixes = false;
            await _home.NavigateHomeAsync(force: true);
            if (_home.HomeErrors.Count != 0 || _home.HomeItems("mixes").Length != 7) throw new InvalidOperationException("Home refresh did not recover a failed section.");

            // Compact rows now live in the feed's recent sidebar; the former
            // standalone list is no longer attached to the feed page.
            _library.Catalog.ClearRecent();
            foreach (var track in transport.Recent.Reverse()) _library.Catalog.Played(track);
            await _feed.OpenFeedAsync(force:true);
            Window.Activate();
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => Window.IsActive && _shellControls.ShellPageScroll.IsReady && _feed.FeedSidebarRows.Any(row => row.Track?.Id == 101 && row.Root.ActualWidth > 100));
            var row = _feed.FeedSidebarRows.First(row => row.Track?.Id == 101);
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
            _queue.State.Clear(); MoveActionPointer(new(row.Cover.Bounds.X + 10, row.Cover.Bounds.Y + 10));
            await WaitForLikedLayoutAsync(() => row.Overlay.Opacity > .999);
            ClickHomeElement(row.PlaybackButton);
            await WaitForLikedLayoutAsync(() => _queue.State.Current?.Track.Id == 101);
            if (_navigation.CurrentPage.Value != Page.Feed) throw new InvalidOperationException("Compact play button opened the track page.");
            ClickHomeElement(row.Title);
            await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Track && _track.Details.State?.Track.Id == 101);
            _libraryView.State.Likes = new(transport.Recent, null); _likes.ShowLibraryTracks(); _libraryView.State.LikesMode.Value = TrackViewMode.Cards; _likes.RefreshLikedViews();
            // Recycled tiles still have their old bounds until the new page is arranged.
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => _likes.LikedTiles.Values.Any(tile => tile.Track?.Id == 101 && _likes.LikedGrid.IsAncestorOf(tile.Root) && tile.Root.ActualWidth > 100));
            var tile = _likes.LikedTiles.Values.First(tile => tile.Track?.Id == 101 && _likes.LikedGrid.IsAncestorOf(tile.Root));
            _queue.State.Clear(); MoveActionPointer(new(tile.Cover.Bounds.X + 10, tile.Cover.Bounds.Y + 10));
            await WaitForLikedLayoutAsync(() => tile.OverlayOpacity > .999);
            ClickHomeElement(tile.PlaybackButton);
            await WaitForLikedLayoutAsync(() => _queue.State.Current?.Track.Id == 101);
            if (_navigation.CurrentPage.Value != Page.LibraryTracks) throw new InvalidOperationException("Liked tile play button opened the track page.");
            ClickHomeElement(tile.Title);
            await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Track && _track.Details.State?.Track.Id == 101);
            transport.RelatedReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var late = _home.NavigateHomeAsync(force: true);
            await WaitForLikedLayoutAsync(() => _home.HomePending.Contains("recommendations"));
            _runtime.Api.Session = new("otherfixture", "fixture-token", "Test"); _identity.User = new() { Id = 43 }; _library.ClearLibraryData();
            transport.RelatedReady.SetResult(); await late;
            if (_home.HomeContent != null || _home.HomeSession != null) throw new InvalidOperationException("Cleared account retained personal Home data.");
            Console.WriteLine("HOME_UI_OK: five-cover orbit, pointer parallax with a smooth idle return, selection, keyboard/drag and cover playback, ranked genre charts and in-place refresh, independent loading, responsive grids, shortcuts, cache/retry, account isolation and track links");
        }
        catch (Exception error)
        { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("HOME_UI_FAILED: " + error); }
        finally
        {
            if (OperatingSystem.IsWindows()) ProbeSetWindowPos(Window.Handle, -2, 0, 0, 0, 0, 0x13);
            _playbackState.AudioPlayer = originalPlayer; Window.Close();
        }
    }

    private async Task VerifyNewAccountHomeAsync(HomeFixtureTransport transport)
    {
        transport.NewAccount = true;
        var buzzing = _home.HomeSections.Single(section => section.Key == "buzzing");
        await _home.NavigateHomeAsync(force: true);
        if (!buzzing.Root.IsVisible || buzzing.BoundItems.Length != 4 || buzzing.BoundItems[0].Title != "Buzzing Electronic" ||
            _home.HomeSections.Any(section => section != buzzing && section.Root.IsVisible) ||
            _home.HomeShortcuts.IsVisible || _home.HomeMix.Root.IsVisible || _home.HomeChart.IsVisible || !_home.HomeGenres.IsVisible)
            throw new InvalidOperationException("A first visit must show public playlists without empty personal shelves.");
        var card = _library.CollectionPlaybackViews.Single(pair => buzzing.Root.IsAncestorOf(pair.Key) && pair.Value.Item?.Playlist?.Id == 701).Value;
        await WaitForLikedLayoutAsync(() => !buzzing.Loading.Skeleton.IsVisible && card.Cover.Source != null && card.Title.ActualWidth > 0);
        CaptureUiPreview("home-new-account");
        Window.WindowSize = WindowSize.Resizable(1000, 680, minWidth: 1000, minHeight: 680);
        await WaitForLikedLayoutAsync(() => Window.ClientSize.Width == 1000 && card.Title.Bounds.Bottom <= Window.ClientSize.Height);
        CaptureUiPreview("home-new-account-narrow");
        var reads = transport.BuzzingReads;
        ClickHomeElement(card.Title);
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.LibraryCollection && _libraryView.State.Collection?.Items.FirstOrDefault()?.Track?.Id == 601);
        await _home.NavigateHomeAsync();
        if (reads != transport.BuzzingReads) throw new InvalidOperationException("Cached Home fetched Buzzing again.");
        transport.FailBuzzing = true;
        await _home.NavigateHomeAsync(force: true);
        if (buzzing.BoundItems.Length != 4 || !_home.HomeBuzzingRetry.IsVisible)
            throw new InvalidOperationException("Refreshing an unavailable catalog lost the cached playlist.");
        _home.ClearHome();
        await _home.NavigateHomeAsync(force: true);
        if (!_home.HomeGenres.IsVisible || !_home.HomeBuzzingRetry.IsVisible || buzzing.BoundItems.Length != 0)
            throw new InvalidOperationException("An unavailable catalog left a new listener without discovery actions.");
        transport.FailBuzzing = false;
        await WaitForLoginFrameAsync();
        ClickHomeElement(_home.HomeBuzzingRetry);
        await WaitForLikedLayoutAsync(() => buzzing.BoundItems.Length == 4 && !_home.HomeBuzzingRetry.IsVisible);
        transport.EmptyBuzzing = true;
        await _home.NavigateHomeAsync(force: true);
        if (buzzing.Root.IsVisible || !_home.HomeGenres.IsVisible)
            throw new InvalidOperationException("An empty catalog must offer genre search.");
        await WaitForLoginFrameAsync();
        ClickHomeElement(_home.HomeGenres.Children.OfType<StackPanel>().Single().Children.OfType<Button>().First());
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Search && transport.GenreSearched);
        Window.WindowSize = WindowSize.Resizable(1400, 980, minWidth: 1000, minHeight: 680);
        Console.WriteLine("HOME_NEW_ACCOUNT_OK: public playlists, cached refresh, retry and genre search");
    }

    private async Task ShowTrendsInViewportAsync()
    {
        var chartTop = _shellControls.StartupHeader.Bounds.Bottom + 20;
        _shellControls.ShellScroll.SetScrollOffsets(0, _shellControls.ShellScroll.VerticalOffset + _home.HomeChart.Bounds.Y - chartTop);
        await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && !_home.HomeMix.Carousel.MotionActive && Math.Abs(_home.HomeChart.Bounds.Y - chartTop) < 2 &&
            _home.HomeChartOpen.Bounds.Y > _shellControls.StartupHeader.Bounds.Bottom && _home.HomeChartOpen.Bounds.Bottom < _home.HomeScroll.Bounds.Bottom);
    }

    private async Task VerifyHomeGenreMenuAsync()
    {
        var picker = _home.HomeChartGenreSlot.Children.OfType<MaterialSelect>().Single();
        var previousSize = Window.WindowSize;
        var previousViewport = Window.Content!.Bounds.Size;
        var previousOffset = _shellControls.ShellScroll.VerticalOffset;
        try
        {
            Window.WindowSize = WindowSize.Resizable(1000, 680, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => Window.Content!.Bounds.Size == new Size(1000, 680) && _shellControls.ShellPageScroll.IsReady);
            foreach (var offset in new[] { -8, 8 })
            {
                var viewport = Window.Content!.Bounds;
                var y = viewport.Center.Y - picker.ActualHeight / 2 + offset;
                for (var attempt = 0; attempt < 5 && Math.Abs(picker.Bounds.Y - y) > 2; attempt++)
                {
                    _shellControls.ShellScroll.SetScrollOffsets(0, _shellControls.ShellScroll.VerticalOffset + picker.Bounds.Y - y);
                    await WaitForLoginFrameAsync();
                }
                if (Math.Abs(picker.Bounds.Y - y) > 2)
                    throw new InvalidOperationException($"Could not center genre trigger {picker.Bounds} at {y}, shell={_shellControls.ShellScroll.VerticalOffset}/{SmoothScroll.Maximum(_shellControls.ShellScroll)}, inner={_home.HomeScroll.VerticalOffset}, chart={_home.HomeChart.Bounds}, viewport={viewport}.");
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
            await WaitForLikedLayoutAsync(() => Window.Content!.Bounds.Size == previousViewport && _shellControls.ShellPageScroll.IsReady);
            _shellControls.ShellScroll.SetScrollOffsets(0, previousOffset);
            await WaitForLoginFrameAsync();
        }
    }

    private async Task VerifyTrendingQueueOriginAsync()
    {
        var chart = _home.HomeChartDetail!;
        const int index = 1;
        var tracks = chart.Tracks.Tracks.ToArray();
        tracks[index] = tracks[index] with { Policy = "SNIP", Access = "preview" };
        _home.SetHomeChartDetail(chart with { Tracks = chart.Tracks with { Tracks = tracks } });
        var row = _home.HomeChartRows[index];
        MoveActionPointer(row.Cover.Bounds.Center);
        await WaitForLikedLayoutAsync(() => row.Overlay.Opacity > .999);
        if (!row.PlaybackButton.IsEnabled) throw new InvalidOperationException("Chart metadata disabled a resolvable track.");
        ClickHomeElement(row.PlaybackButton);
        void VerifyQueue()
        {
            var queue = _queue.State.Snapshot;
            if (queue.Context?.Key != chart.Item.Key || queue.Current?.Track.Id != tracks[index].Id ||
                !queue.ContextUpcoming.Select(entry => entry.Track.Id).SequenceEqual(tracks.Skip(index + 1).Select(track => track.Id)))
                throw new InvalidOperationException("Starting a preview-listed track lost the following chart tracks.");
        }
        VerifyQueue();
        _queue.State.Clear();
        ClickHomeElement(row.Title);
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Track && _track.Details.State?.Track.Id == tracks[index].Id && _shellControls.ShellPageScroll.IsReady);
        if (_queue.State.Current != null) throw new InvalidOperationException("Opening chart track details started playback.");
        ClickHomeElement(_track.Details.PlayButton);
        VerifyQueue();
        await _navigation.PageCoordinator.MoveAsync(-1);
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Home && _shellControls.ShellPageScroll.IsReady);
        _home.SetHomeChartDetail(chart);
        _queue.State.Clear(); _queue.RefreshQueue();
        Console.WriteLine("TRENDING_QUEUE_ORIGIN_OK: preview-listed selection and following chart tracks from the row and detail page");
    }

    private async Task VerifyHomeChartRefreshAsync(HomeFixtureTransport transport, MaterialSelect picker)
    {
        var previous = _home.HomeChartRows.ToArray();
        var focused = previous[0].PlaybackButton;
        MoveActionPointer(previous[0].Cover.Bounds.Center);
        await WaitForLikedLayoutAsync(() => focused.IsHitTestVisible);
        if (!focused.Focus()) throw new InvalidOperationException("Could not focus a retained trends row.");
        var offset = _shellControls.ShellScroll.VerticalOffset;
        var reads = transport.ChartReads;
        var chart = transport.Chart.ToArray();
        (chart[0], chart[6]) = (chart[6], chart[0] with { PlaybackCount = 1234 });
        (chart[2], chart[10]) = (chart[10], chart[2]);
        transport.Chart = chart;
        transport.ChartReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await _home.LoadHomeAsync(force: true);
        await WaitForLikedLayoutAsync(() => transport.ChartReads == reads + 1);
        if (_home.HomeChartLeftLoading.Skeleton.IsVisible || _home.HomeChartRightLoading.Skeleton.IsVisible ||
            !_home.HomeChartRows.SequenceEqual(previous) || !focused.IsFocused ||
            !ReferenceEquals(_home.HomeChartGenreSlot.Children.Single(), picker))
            throw new InvalidOperationException("A pending trends refresh hid the current chart or replaced its controls.");

        transport.ChartReady.SetResult();
        var motion = (LibraryItemMotion)previous[0].Root.LogicalParent!;
        var oldPosition = motion.PaintedPosition;
        await WaitForLikedLayoutAsync(() => ReferenceEquals(_home.HomeChartRows[6], previous[0]));
        await WaitForLoginFrameAsync();
        if (!motion.Moving || motion.PaintedPosition == new Point(motion.Bounds.X, motion.Bounds.Y))
            throw new InvalidOperationException($"Trends reorder did not animate from {oldPosition}, painted {motion.PaintedPosition}, bounds {motion.Bounds}, chart {_home.HomeChartColumns.Bounds}, viewport {_home.HomeScroll.Bounds}.");
        if (!ReferenceEquals(_home.HomeChartRows[0], previous[6]) || !ReferenceEquals(_home.HomeChartRows[1], previous[1]) ||
            previous[0].Track?.PlaybackCount != 1234 || _home.HomeChartRows[2].Track?.Id != chart[2].Id ||
            previous[2].Root.FindVisualRoot() == Window || !focused.IsFocused ||
            Math.Abs(_shellControls.ShellScroll.VerticalOffset - offset) > 1)
            throw new InvalidOperationException("A trends update lost row identity, scroll position, focus or updated data.");
        await WaitForLikedLayoutAsync(() => !motion.Moving);

        transport.FailChart = true;
        await _home.LoadHomeAsync(force: true);
        await WaitForLikedLayoutAsync(() => _home.HomeChartRequest == null && _home.HomeChartFailed);
        if (!ReferenceEquals(_home.HomeChartRows[6], previous[0]) || _home.HomeChartLeftLoading.Loading || _home.HomeChartStatus.IsVisible)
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
            _artwork.Loader.CollectionImages[HomeFixtureTransport.MixArtwork(i + 1)] = ImageSource.FromBgraPixels(side, side, pixels);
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
        var bounds = _home.HomeMix.Carousel.Bounds;
        bool Hits(double x, double y) => _home.HomeMix.Carousel.CardAt(new Point(x, y), out var badge) == index && badge == play;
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
