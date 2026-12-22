using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;
using Pookie.Audio;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private DispatcherTimer? startupLayoutProbe;
    private string? startupLayoutFailure;
    private int startupFadeFrames;
    private int startupSlideFrames;
    private double startupMaxCenterError;

    private void StartStartupLayoutProbe()
    {
        startupLayoutProbe = new DispatcherTimer(TimeSpan.FromMilliseconds(16));
        startupLayoutProbe.Tick += SampleStartupLayout;
        startupLayoutProbe.Start();
    }

    private void SampleStartupLayout()
    {
        var viewport = _startupView.Splash.Bounds;
        if (viewport.Width <= 0 || viewport.Height <= 0) return;
        var clientSize = Window.ClientSize;
        if (Math.Abs(viewport.X) > 1 || Math.Abs(viewport.Y) > 1 ||
            Math.Abs(viewport.Width - clientSize.Width) > 1 || Math.Abs(viewport.Height - clientSize.Height) > 1)
            startupLayoutFailure ??= "Startup overlay stopped covering the full client area";

        var curtainTop = _splash.StartupCurtain.Bounds.Y - viewport.Y;
        if (_startupView.StartupBrandLayer.IsVisible && _startupView.StartupBrand.Opacity > 0)
        {
            var brand = _startupView.StartupBrand.Bounds;
            var centerError = Math.Max(
                Math.Abs(brand.X + brand.Width / 2 - (viewport.X + viewport.Width / 2)),
                Math.Abs(brand.Y + brand.Height / 2 - (viewport.Y + viewport.Height / 2)));
            startupMaxCenterError = Math.Max(startupMaxCenterError, centerError);
            if (centerError > 1)
                startupLayoutFailure ??= $"Visible loader moved off center by {centerError:F2} DIP";
            if (curtainTop > 1)
                startupLayoutFailure ??= "Curtain moved before the loader disappeared";
            if (_startupView.StartupBrand.Opacity < 1) startupFadeFrames++;
        }

        if (_splash.StartupCurtainOffset is >= 0 and < 64)
        {
            if (_startupView.StartupBrandLayer.IsVisible)
                startupLayoutFailure ??= "Loader layer remained visible during curtain movement";
            if (_shellControls.StartupHeader.Opacity > 0 || _shellControls.StartupContent.Opacity > 0)
                startupLayoutFailure ??= "Page elements appeared before curtain movement completed";
            if (curtainTop is > 1 and < 63) startupSlideFrames++;
            var expectedColor = ShellAppearance.Surface.Lerp(ShellAppearance.HeaderSurface, _splash.StartupCurtainOffset / 64);
            if (_shellControls.StartupBackdrop.Background != expectedColor)
                startupLayoutFailure ??= "Top bar color and curtain position used different animation progress";
        }
    }

    private void StopStartupLayoutProbe()
    {
        SampleStartupLayout();
        startupLayoutProbe?.Stop();
        if (startupFadeFrames < 3 || startupSlideFrames < 3)
            startupLayoutFailure ??= $"Missing intermediate animation frames: fade={startupFadeFrames}, slide={startupSlideFrames}";
        var finalOffset = _splash.StartupCurtain.Bounds.Y - _startupView.Splash.Bounds.Y;
        if (Math.Abs(finalOffset - 64) > 1)
            startupLayoutFailure ??= $"Curtain finished at {finalOffset:F2} DIP instead of 64";
    }

    private async Task VerifyUiAsync()
    {
        try
        {
            if (startupLayoutFailure != null) throw new InvalidOperationException(startupLayoutFailure);
            Console.WriteLine($"STARTUP_ANIMATION_OK: {startupFadeFrames} fade frames, {startupSlideFrames} slide frames; max loader center error {startupMaxCenterError:F2} DIP; synchronized curtain and top bar color");
            await VerifySearchInputAsync();
            await VerifyPlaybackLoadingAsync();
            await VerifySeekingAsync();
            if (_playbackState.CurrentTrack?.Id != 1 || !_playbackState.IsPlaying.Value) throw new InvalidOperationException("Initial playback failed");
            await _playback.ToggleAsync();
            if (_playbackState.IsPlaying.Value) throw new InvalidOperationException("Pause failed");
            await _playback.ToggleAsync();
            await _queue.SkipAsync(1);
            if (_playbackState.CurrentTrack?.Id != 2) throw new InvalidOperationException("Next track failed");
            await _queue.SkipAsync(-1);
            if (_playbackState.CurrentTrack?.Id != 1) throw new InvalidOperationException("Previous track failed");
            _queue.Shuffle.Value = true;
            await _queue.SkipAsync(1);
            if (_playbackState.CurrentTrack?.Id == 1) throw new InvalidOperationException("Shuffle repeated current track");
            await _playback.ToggleAsync();
            _queue.QueueOpen.Value = true;
            var ids = _queue.State.Snapshot.Source.Select(entry => entry.Track.Id).ToArray();
            await _navigation.PageCoordinator.OpenAsync(Page.Feed);
            if (!ids.SequenceEqual(_queue.State.Snapshot.Source.Select(entry => entry.Track.Id))) throw new InvalidOperationException("Navigation changed playback queue");
            await _navigation.PageCoordinator.OpenAsync(Page.Library);
            await _navigation.PageCoordinator.OpenAsync(Page.Home);
            _playerControls.Volume.Value = 0;
            _player.ToggleMute();
            if (_playerControls.Volume.Value == 0) throw new InvalidOperationException("Unmute failed");
            await VerifyLikesLayoutAsync();
            await VerifyPlayerColorsAsync();
            await VerifyNavigationAsync();
            await VerifySearchScrollingAsync();
            await VerifySectionTabsAsync();
            await VerifyPlaybackQueueAsync();
            Console.WriteLine("UI_SMOKE_OK: native layout, local playback, pause/resume, next/previous, shuffle, mute and persistent queue across navigation");
            await Task.Delay(5000, _runtime.Lifetime.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            VerificationFailure = error;
            Environment.ExitCode = 1;
            Console.Error.WriteLine($"UI_SMOKE_FAILED: {error}");
        }
        finally { Window.Close(); }
    }

    private async Task VerifyPlaybackLoadingAsync()
    {
        var audio = _playbackState.AudioPlayer ?? throw new InvalidOperationException("No audio player available");
        var controlled = new ControlledAudioPlayer(audio);
        _playbackState.AudioPlayer = controlled;
        var playerRevealFrames = 0;
        string? playerLayoutFailure = null;
        void SamplePlayerReveal()
        {
            if (_shellControls.PlayerChrome.ActualHeight is <= 0 or >= PlayerAppearance.BarHeight) return;
            playerRevealFrames++;
            if (_shellControls.ContentSurface.Bounds.Bottom > _shellControls.PlayerChrome.Bounds.Top + 1)
                playerLayoutFailure ??= "Player reveal overlapped the content instead of reserving a lower row";
        }
        Window.FrameRendered += SamplePlayerReveal;
        _likes.ShowLibraryTracks();
        await WaitForLikedLayoutAsync(() => _likes.LikedTiles.Values.Any(tile => tile.Track?.Id == _likesState.Tracks[0].Id));
        void CheckSelected(SoundCloudTrack track)
        {
            if (_playbackState.CurrentTrack?.Id != track.Id || _playerControls.Title.Value != track.Title || _playerControls.Artist.Value != track.Author ||
                !_playerControls.PlayerVisible.Value || !_playbackState.IsPlaying.Value || !_playbackState.Loading.Value || !_playerControls.Timeline.Loading.Running ||
                _playerControls.CurrentTime.Value != "0:00" || _playerControls.TotalTime.Value != TrackText.FormatTime(track.DurationSeconds) || _playerControls.Progress.Value != 0 ||
                !_likes.LikedTiles.Values.Any(tile => tile.Track?.Id == track.Id && tile.ShowsPause))
                throw new InvalidOperationException("Player or card waited for audio readiness before selecting the track");
        }
        try
        {
            if (_playerControls.PlayerVisible.Value) throw new InvalidOperationException("Player appeared before selecting a track");
            _queue.SetQueue(_likesState.Tracks[0]);
            var first = _playback.PlayAsync(_likesState.Tracks[0]);
            CheckSelected(_likesState.Tracks[0]);
            await Task.Delay(300, _runtime.Lifetime.Token);
            var phase = _playerControls.Timeline.Loading.Phase;
            await Task.Delay(1350, _runtime.Lifetime.Token);
            CheckSelected(_likesState.Tracks[0]);
            if (playerLayoutFailure != null) throw new InvalidOperationException(playerLayoutFailure);
            if (playerRevealFrames < 3) throw new InvalidOperationException("Player appearance skipped intermediate layout frames");
            CheckPlayerRegion();
            await VerifyPlayerTimelineAsync();
            CaptureUiPreview("player-loading");
            if (Math.Abs(phase - _playerControls.Timeline.Loading.Phase) < 0.01 || _playerControls.Timeline.Loading.ActualWidth < 100 || _playerControls.Progress.IsVisible)
                throw new InvalidOperationException("Loading rail did not animate across a complete loop");
            await _playback.ToggleAsync();
            if (_playbackState.IsPlaying.Value || _likes.LikedTiles.Values.Any(tile => tile.Track?.Id == _likesState.Tracks[0].Id && tile.ShowsPause))
                throw new InvalidOperationException("Pause during loading did not update the card");
            controlled.Release();
            await first;
            if (_playbackState.Loading.Value || _playerControls.Timeline.Loading.Running || !_playerControls.Progress.IsVisible || _playbackState.IsPlaying.Value || audio.Poll().Playing)
                throw new InvalidOperationException("Audio readiness failed to stop loading or preserve pause");

            var second = _playback.PlayAsync(_likesState.Tracks[1]);
            CheckSelected(_likesState.Tracks[1]);
            var third = _playback.PlayAsync(_likesState.Tracks[2]);
            await second;
            CheckSelected(_likesState.Tracks[2]);
            if (_likes.LikedTiles.Values.Any(tile => tile.Track?.Id == _likesState.Tracks[1].Id && tile.ShowsPause))
                throw new InvalidOperationException("Previous card kept the pause icon after switching tracks");
            controlled.Release();
            await third;
            if (!_playbackState.AudioReady || _playbackState.Loading.Value || _playerControls.Timeline.Loading.Running || _playbackState.CurrentTrack?.Id != _likesState.Tracks[2].Id)
                throw new InvalidOperationException("Superseded load changed playback state");

            var failed = _playback.PlayAsync(_likesState.Tracks[0]);
            controlled.Fail();
            try { await failed; throw new InvalidOperationException("Expected controlled audio failure"); }
            catch (IOException) { }
            if (_playbackState.Loading.Value || _playerControls.Timeline.Loading.Running || _playbackState.IsPlaying.Value || _playbackState.AudioReady)
                throw new InvalidOperationException("Failed loading left playback or animation active");
            var retry = _playback.ToggleAsync();
            CheckSelected(_likesState.Tracks[0]);
            controlled.Release();
            await retry;
            Console.WriteLine("UI_LOADING_OK: immediate first player/card selection, looping gradient, pause during loading, rapid switching, failure and retry");
        }
        finally { Window.FrameRendered -= SamplePlayerReveal; controlled.Release(); _playbackState.AudioPlayer = audio; }
        await _navigation.PageCoordinator.OpenAsync(Page.Home);
    }

    private sealed class ControlledAudioPlayer(IAudioPlayer inner) : IAudioPlayer
    {
        private TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task PlayAsync(AudioSource source, CancellationToken cancellationToken = default)
        {
            ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await ready.Task.WaitAsync(cancellationToken);
            await inner.PlayAsync(source, cancellationToken);
        }
        public void Release() => ready.TrySetResult();
        public void Fail() => ready.TrySetException(new IOException("Controlled readiness failure"));
        public Task SeekAsync(double seconds, CancellationToken cancellationToken = default) => inner.SeekAsync(seconds, cancellationToken);
        public void Stop() => inner.Stop();
        public void Pause(bool paused) => inner.Pause(paused);
        public void Volume(double percent) => inner.Volume(percent);
        public AudioState Poll() => inner.Poll();
        public void Dispose() => inner.Dispose();
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private async Task VerifySeekingAsync()
    {
        var audio = _playbackState.AudioPlayer ?? throw new InvalidOperationException("Audio unavailable");
        var recording = new SeekRecordingPlayer(audio);
        _playbackState.AudioPlayer = recording;
        async Task WaitFor(Func<bool> condition)
        {
            for (var i = 0; i < 100; i++)
            {
                if (condition()) return;
                await Task.Delay(40, _runtime.Lifetime.Token);
            }
            throw new InvalidOperationException("Seek input did not settle");
        }
        try
        {
            await _playback.ToggleAsync();
            _playback.BeginSeekDrag();
            for (var i = 0; i < 60; i++)
            {
                _playerControls.Progress.Value = 2 + i * .05;
                await Task.Delay(8, _runtime.Lifetime.Token);
            }
            var target = _playerControls.Progress.Value;
            _playback.Poll();
            if (recording.Seeks.Count != 0 || _playerControls.Progress.Value != target || _playerControls.CurrentTime.Value != TrackText.FormatTime(target))
                throw new InvalidOperationException("Drag reopened audio or polling overwrote the seek preview");
            _playback.EndSeekDrag();
            if (recording.Seeks.Count != 1 || Math.Abs(recording.Seeks[0] - target) > .001)
                throw new InvalidOperationException("Drag release did not commit exactly one seek");
            for (var i = 0; i < 10; i++) { _playerControls.Progress.Value = 6 + i * .1; await Task.Delay(20, _runtime.Lifetime.Token); }
            await Task.Delay(200, _runtime.Lifetime.Token);
            if (recording.Seeks.Count != 1) throw new InvalidOperationException("Seek changes opened overlapping streams");
            recording.Release();
            await WaitFor(() => recording.Seeks.Count == 2 && !_playback.Seeking);
            if (Math.Abs(recording.Seeks[1] - 6.9) > .001) throw new InvalidOperationException("Queued seek lost its latest position");
            var beforeKeyboard = recording.Seeks.Count;
            for (var i = 0; i < 10; i++) { _playerControls.Progress.Value = 3 + i * .1; await Task.Delay(20, _runtime.Lifetime.Token); }
            await WaitFor(() => recording.Seeks.Count == beforeKeyboard + 1 && !_playback.Seeking);
            if (Math.Abs(recording.Seeks[^1] - 3.9) > .001) throw new InvalidOperationException("Keyboard seeks were not coalesced");
            recording.Hold();
            _playerControls.Progress.Value = 8;
            await WaitFor(() => recording.Seeks.Count == beforeKeyboard + 2);
            await _playback.PlayAsync(_likesState.Tracks[1]);
            if (!recording.LastHeldSeekCancelled || _playback.Seeking || _playback.PendingSeek != null)
                throw new InvalidOperationException("Track switch retained an old seek");
            var beforeSwitch = recording.Seeks.Count;
            _playerControls.Progress.Value = 2;
            _queue.SetQueue(_likesState.Tracks[0]);
            await _playback.PlayAsync(_likesState.Tracks[0]);
            await Task.Delay(220, _runtime.Lifetime.Token);
            if (recording.Seeks.Count != beforeSwitch) throw new InvalidOperationException("Debounced seek was applied to the new track");
            Console.WriteLine("UI_SEEK_OK: drag previews without reopening streams, one seek on release, keyboard coalescing, no overlapping seeks, latest position retained, track-switch cancellation");
        }
        finally { recording.Release(); _playbackState.AudioPlayer = audio; }
    }

    private sealed class SeekRecordingPlayer(IAudioPlayer inner) : IAudioPlayer
    {
        private TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<double> Seeks { get; } = [];
        public bool LastHeldSeekCancelled { get; private set; }
        public void Hold() { gate = new(TaskCreationOptions.RunContinuationsAsynchronously); LastHeldSeekCancelled = false; }
        public void Release() => gate.TrySetResult();
        public async Task SeekAsync(double seconds, CancellationToken cancellationToken = default)
        {
            Seeks.Add(seconds);
            try { await gate.Task.WaitAsync(cancellationToken); await inner.SeekAsync(seconds, cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { LastHeldSeekCancelled = true; throw; }
        }
        public Task PlayAsync(AudioSource source, CancellationToken cancellationToken = default) => inner.PlayAsync(source, cancellationToken);
        public void Stop() => inner.Stop();
        public void Pause(bool paused) => inner.Pause(paused);
        public void Volume(double percent) => inner.Volume(percent);
        public AudioState Poll() => inner.Poll();
        public void Dispose() => inner.Dispose();
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private async Task VerifyLikesLayoutAsync()
    {
        _queue.QueueOpen.Value = false;
        var fixtures = Enumerable.Range(0, 30).Select(index => new SoundCloudTrack
        {
            Id = 1000 + index, Duration = 12000, PlaybackCount = 12345, LikesCount = 321, CommentCount = 7,
            CreatedAt = "2026-09-15T12:00:00Z", Genre = "Ambient",
            PermalinkUrl = "https://soundcloud.com/fixture/track-" + index,
            Title = index == 19 ? "needle / длинное название для проверки фильтра" : $"Трек {index + 1}",
            User = new SoundCloudUser { Username = index % 3 == 2 ? "Север" : $"Исполнитель {index % 3}" }
        }).ToArray();
        _library.Catalog.ClearRecent();
        _likes.ReplaceTracks(new TrackPage(fixtures, null));
        _likes.ShowLibraryTracks();
        await WaitForLikedLayoutAsync(() => _likes.LikedTiles.Values.Count(tile => tile.Track != null && tile.Root.ActualWidth > 100) >= 12);
        await VerifyLibraryLoadingAsync();
        var visible = _likes.LikedTiles.Values.Where(tile => tile.Track != null).ToArray();
        var firstRow = visible.GroupBy(tile => Math.Round(tile.Root.Bounds.Y)).OrderBy(group => group.Key).First().ToArray();
        if (firstRow.Length != 6) throw new InvalidOperationException($"Expected six likes columns, got {firstRow.Length}");
        if (visible.Any(tile => tile.Root.Bounds.Right > _likes.LikedGrid.Bounds.Right + 1 ||
            tile.Author.Bounds.Y < tile.Cover.Bounds.Bottom || tile.Title.Bounds.Width > tile.Cover.Bounds.Width))
            throw new InvalidOperationException("Likes card artwork, caption or viewport bounds are incorrect");

        await _playback.PlayAsync(fixtures[0]);
        await Task.Delay(220, _runtime.Lifetime.Token);
        var expectedSize = visible[0].Cover.ActualWidth;
        await _navigation.PageCoordinator.OpenAsync(Page.Library);
        await WaitForLikedLayoutAsync(() => _library.LibraryTiles.Values.Count(tile => tile.Track != null && tile.Cover.ActualWidth > 100) == 6);
        if (_library.LibraryTiles.Values.Any(tile => tile.Track != null && (Math.Abs(tile.Cover.ActualWidth - expectedSize) > 1 ||
            tile.Title.FontSize != visible[0].Title.FontSize || tile.Author.FontWeight != visible[0].Author.FontWeight)))
            throw new InvalidOperationException("Overview and likes use different card geometry or typography");
        CaptureUiPreview("overview");
        _likes.ShowLibraryTracks();
        await WaitForLikedLayoutAsync(() => _likes.LikedGrid.ActualWidth > 100);

        for (var switchIndex = 0; switchIndex < 3; switchIndex++)
        {
            _navigation.CurrentPage.Value = Page.Library; _library.RefreshLibraryCards();
            await WaitForLikedLayoutAsync(() => _library.LibraryTiles.Values.Any(tile => tile.Track?.Id == fixtures[0].Id && tile.Cover.ActualWidth > 100));
            var overviewActive = _library.LibraryTiles.Values.Single(tile => tile.Track?.Id == fixtures[0].Id);
            if (!overviewActive.ShowsPause) throw new InvalidOperationException("Overview lost the globally active recording while preparing artwork glass");
            // Detachment retires owned artwork glass. Its next visible frame
            // rebuilds the blurred sample asynchronously before revealing the
            // action; the playing state must already be correct during that work.
            await WaitForLikedLayoutAsync(() => overviewActive.OverlayOpacity > .999);
            var overviewSource = _library.LibraryGrid.ItemsSource;
            var overviewSlots = _library.LibraryTiles.Count;
            var changes = 0;
            void Changed(ItemsChange _) => changes++;
            overviewSource.Changed += Changed;
            try { for (var refresh = 0; refresh < 3; refresh++) _library.RefreshLibraryCards(); }
            finally { overviewSource.Changed -= Changed; }
            await WaitForLoginFrameAsync(); await WaitForLoginFrameAsync();
            if (!ReferenceEquals(overviewSource, _library.LibraryGrid.ItemsSource) || changes != 0 || _library.LibraryTiles.Count != overviewSlots ||
                !ReferenceEquals(overviewActive, _library.LibraryTiles.Values.Single(tile => tile.Track?.Id == fixtures[0].Id)) ||
                overviewActive.OverlayOpacity < .999 || !overviewActive.ShowsPause)
                throw new InvalidOperationException("Unchanged overview refresh replaced/rebound its source or restarted the prepared active action");
            _likes.ShowLibraryTracks();
            await WaitForLikedLayoutAsync(() => _likes.LikedTiles.Values.Any(tile => tile.Track?.Id == fixtures[0].Id && tile.Cover.ActualWidth > 100));
            var likedActive = _likes.LikedTiles.Values.Single(tile => tile.Track?.Id == fixtures[0].Id);
            if (!likedActive.ShowsPause) throw new InvalidOperationException("Likes lost the globally active recording while preparing artwork glass");
            await WaitForLikedLayoutAsync(() => likedActive.OverlayOpacity > .999);
        }
        _library.Catalog.Store("collections", new([
            new("playlist:one", "Плейлист", "Исполнитель", null, Playlist: new() { Id = 91, Title = "Плейлист", Tracks = [] }),
            new("playlist:two", "Альбом", "Исполнитель", null, Playlist: new() { Id = 92, Title = "Альбом", IsAlbum = true, Tracks = [] })], null));
        _library.Catalog.Store("stations", new([new("station:one", "Станция", "Artist station", null,
            Playlist: new() { Urn = "soundcloud:system-playlists:artist-stations:1:2", Title = "Станция" })], null));
        _library.Catalog.Store("following", new([new("user:one", "Исполнитель", "123 подписчика", null,
            User: new() { Id = 77, Username = "Исполнитель" })], null));
        _library.Catalog.Store("history", new(fixtures.Take(6).Select(LibraryItem.FromTrack).ToArray(), null));
        foreach (var target in new[] { Page.LibraryPlaylists, Page.LibraryAlbums, Page.LibraryStations, Page.LibraryFollowing, Page.LibraryHistory })
        {
            await _library.ShowLibrarySectionAsync(target);
            await WaitForLikedLayoutAsync(() => _library.CollectionGrid.ActualWidth > 100);
            var expected = target == Page.LibraryHistory ? 6 : 1;
            if (_library.CollectionGrid.ItemsSource.Count != expected || _libraryView.State.Title.Value != LibraryPageState.SectionTitle(target))
                throw new InvalidOperationException("Library section loaded the wrong resource type or title");
        }
        await VerifyHistoryTrackCardsAsync(fixtures);
        await VerifyHistoryArtworkAsync(fixtures);
        _navigation.CurrentPage.Value = Page.Library; _library.RefreshOverviewSections();
        if (_library.OverviewSections["recent"].Grid.ItemsSource.Count == 0) throw new InvalidOperationException("Recently played was not updated after playback");
        _likes.ShowLibraryTracks();
        Console.WriteLine("UI_LIBRARY_OK: all seven tabs, album/playlist separation, stations/following/history, recently played and stable active-card overlays on repeated navigation");

        _likes.LikedFilter.Text = "NEEDLE";
        await WaitForLikedLayoutAsync(() => _likes.LikedTiles.Values.Any(tile => tile.Track?.Id == 1019 && tile.Root.ActualWidth > 0));
        if (_likes.LikedGrid.ItemsSource.Count != 1 || _likes.LikedList.ItemsSource.Count != 1)
            throw new InvalidOperationException("Likes filter did not find an offscreen track in both views");
        _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
        await WaitForLikedLayoutAsync(() => _likes.LikedList.ActualWidth > 100);
        await WaitForLikedLayoutAsync(() => _rowState.LikedRows.Values.Any(row => row.Track?.Id == 1019 && row.Waveform.ActualWidth > 100));
        var filteredRow = _rowState.LikedRows.Values.Single(row => row.Track?.Id == 1019);
        var pixelTolerance = 1 / Window.DpiScale;
        if (Math.Abs(filteredRow.Cover.ActualWidth - TrackRowLayout.CoverSize) > pixelTolerance || Math.Abs(filteredRow.Cover.ActualHeight - TrackRowLayout.CoverSize) > pixelTolerance ||
            filteredRow.Author.Bounds.Y >= filteredRow.Title.Bounds.Y || filteredRow.Waveform.Bounds.X <= filteredRow.Cover.Bounds.Right ||
            filteredRow.Root.Bounds.Right > _likes.LikedList.Bounds.Right + 1 || Math.Abs(filteredRow.PlayButton.ActualHeight - TrackRowLayout.ActionSize) > pixelTolerance)
            throw new InvalidOperationException($"SoundCloud list layout clipped cover, title, waveform or playback controls: " +
                $"cover={filteredRow.Cover.ActualWidth:F2}x{filteredRow.Cover.ActualHeight:F2}, " +
                $"authorY={filteredRow.Author.Bounds.Y:F2}, titleY={filteredRow.Title.Bounds.Y:F2}, " +
                $"waveX={filteredRow.Waveform.Bounds.X:F2}, coverRight={filteredRow.Cover.Bounds.Right:F2}, " +
                $"rowRight={filteredRow.Root.Bounds.Right:F2}, listRight={_likes.LikedList.Bounds.Right:F2}, playHeight={filteredRow.PlayButton.ActualHeight:F2}");
        _likes.LikedFilter.Text = "нет такого трека";
        await WaitForLikedLayoutAsync(() => !_likes.LikedFilterDebounce.Pending);
        if (!_libraryView.State.LikesEmpty.Value || _likes.LikedGrid.ItemsSource.Count != 0 || _likes.LikedList.ItemsSource.Count != 0)
            throw new InvalidOperationException("Likes empty filter state failed");
        _likes.LikedFilter.Text = "север";
        await WaitForLikedLayoutAsync(() => !_likes.LikedFilterDebounce.Pending);
        if (_likes.LikedGrid.ItemsSource.Count != 10) throw new InvalidOperationException("Artist filtering failed");
        _likes.LikedFilter.Text = "";
        await WaitForLikedLayoutAsync(() => _rowState.LikedRows.Values.Count(row => row.Track != null && row.Waveform.ActualWidth > 100) >= 3);
        CheckLikedRowsGeometry();
        var firstTrack = fixtures[0];
        await _playback.PlayAsync(firstTrack);
        var firstListRow = _rowState.LikedRows.Values.Single(row => row.Track?.Id == firstTrack.Id);
        if (!firstListRow.ShowsPause) throw new InvalidOperationException("List play button did not select the track immediately");
        await _playback.ToggleAsync();
        if (firstListRow.ShowsPause) throw new InvalidOperationException("List pause state did not follow playback");
        await _rows.SeekLikedTrackAsync(firstTrack, .25);
        await WaitForLikedLayoutAsync(() => !_playback.Seeking && _playbackState.AudioPlayer!.Poll().Position >= 2.9);
        if (firstListRow.Waveform.Progress < .24) throw new InvalidOperationException("Waveform click did not seek or show playback position");
        foreach (var row in _rowState.LikedRows.Values.Where(row => row.Track != null))
            row.Waveform.SetSamples(Enumerable.Range(0, 1800).Select(index => (float)(.15 + .65 * Math.Abs(Math.Sin(index * .04)))).ToArray());
        await VerifyWaveformMotionAsync(firstListRow);
        await VerifyLikedActionHoverAsync(firstListRow);
        await VerifyPlayerHoverAsync();
        CaptureUiPreview("list");
        Console.WriteLine("UI_LIKES_LIST_OK: shared overview/grid cards, padded 184px artwork rows, artist above title, waveform bounds, play/pause synchronization and waveform seeking");
        _libraryView.State.LikesMode.Value = TrackViewMode.Cards;
        Window.WindowSize = WindowSize.Resizable(1000, 840, minWidth: 1000, minHeight: 680);
        
        await WaitForLikedLayoutAsync(() => Window.ClientSize.Width < ShellAppearance.DefaultWindowWidth - 100 && _likes.LikedTiles.Values
            .Where(tile => tile.Track != null).GroupBy(tile => Math.Round(tile.Root.Bounds.Y)).OrderBy(group => group.Key).FirstOrDefault()?.Count() == 4);
        if (_likes.LikedGrid.ItemsSource.Count != 30) throw new InvalidOperationException("Resize lost liked tracks");
        _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
        await WaitForLikedLayoutAsync(() => Math.Abs(_likes.LikedList.ActualWidth - _likes.LikedGrid.ActualWidth) <= 1 && _rowState.LikedRows.Values.Any(row =>
            row.Track != null && row.Waveform.ActualWidth > 100 && row.Root.Bounds.Right <= _likes.LikedList.Bounds.Right));
        CheckLikedRowsGeometry();
        if (_rowState.LikedRows.Values.Any(row => row.Track != null && row.Root.Bounds.Right > _likes.LikedList.Bounds.Right + 1))
            throw new InvalidOperationException("List rows overflowed the narrow window");
        CheckPlayerRegion();
        CaptureUiPreview("list-narrow");
        Console.WriteLine("UI_LIKES_OK: six/four responsive columns, caption bounds, offscreen filtering, artist filter, list/grid toggle and empty state");
    }

    private void CheckPlayerRegion()
    {
        var bounds = _shellControls.PlayerChrome.Bounds;
        var client = Window.ClientSize;
        if (Math.Abs(bounds.X) > 1 || Math.Abs(bounds.Width - client.Width) > 1 ||
            Math.Abs(bounds.Bottom - client.Height) > 1 || Math.Abs(bounds.Height - PlayerAppearance.BarHeight) > 1 ||
            _shellControls.ContentSurface.Bounds.Bottom > bounds.Top + 1)
            throw new InvalidOperationException("Player did not occupy its own full-width bottom region");
        var controls = ((Grid)_shellControls.PlayerContentFrame.Child!).Children[1] as FrameworkElement;
        if (controls == null || Math.Abs((controls.Bounds.Top - bounds.Top) - (bounds.Bottom - controls.Bounds.Bottom)) > 1)
            throw new InvalidOperationException("Player controls have unequal top and bottom spacing");
        VisualTree.Visit(_shellControls.PlayerContentFrame, element =>
        {
            if (element is FrameworkElement control && control.IsVisible && element is Button or TextBlock &&
                (control.Bounds.X < bounds.Left - 1 || control.Bounds.Right > bounds.Right + 1 ||
                 control.Bounds.Y < bounds.Top - 1 || control.Bounds.Bottom > bounds.Bottom + 1))
                throw new InvalidOperationException("Player text or controls escaped the bottom region after resizing");
        });
    }

    private async Task VerifyPlayerTimelineAsync()
    {
        var rail = (Grid)_playerControls.Timeline.Root.Children[1];
        var expected = rail.Bounds;
        var savedPosition = _playerControls.CurrentTime.Value;
        var savedDuration = _playerControls.TotalTime.Value;
        try
        {
            foreach (var (position, duration) in new[]
            {
                ("0:00", "2:33"), ("0:11", "2:33"), ("0:59", "9:59"), ("1:00", "10:00"),
                ("9:59", "59:59"), ("10:00", "1:00:00"), ("1:00:00", "11:11:11"), ("11:11:11", "88:58:58")
            })
            {
                _playerControls.CurrentTime.Value = position; _playerControls.TotalTime.Value = duration;
                await WaitForLoginFrameAsync();
                if (Math.Abs(rail.Bounds.X - expected.X) > .01 || Math.Abs(rail.Bounds.Width - expected.Width) > .01 ||
                    Math.Abs(_playerControls.Timeline.Loading.Bounds.X - expected.X) > 1 || Math.Abs(_playerControls.Timeline.Loading.ActualWidth - expected.Width) > 1)
                    throw new InvalidOperationException("Playback timeline moved or changed width when time digits changed");
                foreach (var text in _playerControls.Timeline.Root.Children.OfType<TextBlock>())
                    if (text.Bounds.Left < _playerControls.Timeline.Root.Bounds.Left - 1 || text.Bounds.Right > _playerControls.Timeline.Root.Bounds.Right + 1)
                        throw new InvalidOperationException("Playback time escaped its fixed container");
            }
        }
        finally { _playerControls.CurrentTime.Value = savedPosition; _playerControls.TotalTime.Value = savedDuration; }
        await WaitForLoginFrameAsync();
        Console.WriteLine("UI_PLAYER_LAYOUT_OK: equal vertical spacing and stable timeline bounds across different digits, minute rollover and hour-long durations");
    }

    private void CheckLikedRowsGeometry()
    {
        var rows = _rowState.LikedRows.Values.Where(row => row.Track != null).OrderBy(row => row.Root.Bounds.Y).ToArray();
        for (var index = 1; index < rows.Length; index++)
            if (rows[index].Root.Bounds.Y < rows[index - 1].Root.Bounds.Bottom + 30)
                throw new InvalidOperationException("Liked list rows overlap or lose their vertical gap");
        if (rows.Any(row => row.Title.Bounds.Bottom > row.Waveform.Bounds.Y ||
            row.Waveform.Bounds.Bottom > row.Root.Bounds.Bottom + 1))
            throw new InvalidOperationException("Liked list content overlaps or escapes its row");
    }

    // Optional rendering of the app's own visual tree into a CPU surface for visual QA.
    private void CaptureUiPreview(string name, UIElement? popup = null)
    {
        if (Environment.GetEnvironmentVariable("POOKIE_UI_PREVIEW") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        var metrics = _lifecycle.Display;
        var scale = metrics.RenderScale;
        var width = metrics.RenderWidth;
        var height = metrics.RenderHeight;
        using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(Aprillz.MewUI.Rendering.RenderSurfaceDescriptor.CpuPixels(width, height, scale));
        using var context = Window.GraphicsFactory.CreateContext(surface);
        using var viewport = WindowPresentation.CaptureViewport(surface);
        context.BeginFrame(surface);
        context.Clear(ShellAppearance.HeaderSurface);
        Window.Content?.Render(context);
        // In-window menus were already painted with the main visual tree.
        if (popup != null && Window.Content?.IsAncestorOf(popup) != true) popup.Render(context);
        context.EndFrame();
        if (surface is not Aprillz.MewUI.Rendering.ICpuPixelSurface cpu) throw new InvalidOperationException("Preview surface is not readable");
        var pixels = cpu.GetReadOnlyPixelSpan();
        using var file = File.Create(Path.Combine(directory, name + ".ppm"));
        file.Write(System.Text.Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n"));
        var row = new byte[width * 3];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = y * cpu.StrideBytes + x * 4;
                row[x * 3] = pixels[offset + 2]; row[x * 3 + 1] = pixels[offset + 1]; row[x * 3 + 2] = pixels[offset];
            }
            file.Write(row);
        }
    }

    private async Task WaitForLikedLayoutAsync(Func<bool> ready, int timeoutMs = 4000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (ready()) return;
            await Task.Delay(50, _runtime.Lifetime.Token);
        }
        var rows = string.Join(",", _likes.LikedTiles.Values.Where(tile => tile.Track != null)
            .GroupBy(tile => Math.Round(tile.Root.Bounds.Y)).Select(group => $"{group.Key}:{group.Count()}"));
        throw new InvalidOperationException($"Likes layout did not settle: grid={_likes.LikedGrid.ActualWidth}x{_likes.LikedGrid.ActualHeight}, items={_likes.LikedGrid.ItemsSource.Count}, tiles={_likes.LikedTiles.Count}, rows={rows}, window={Window.ClientSize.Width}, tile width={_likes.LikedTiles.Values.FirstOrDefault()?.Root.ActualWidth}, active={Window.IsActive}, state={Window.WindowState}, page={_navigation.CurrentPage.Value}, mixHit={_home.HomeMix.Carousel?.IsMouseOver}, mixFront={_home.HomeMix.Carousel?.FrontIndex}, mixMotion={_home.HomeMix.Carousel?.MotionActive}, {_home.HomeMix.Carousel?.MotionState}");
    }
}
