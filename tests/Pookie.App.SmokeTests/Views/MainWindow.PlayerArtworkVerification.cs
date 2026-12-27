using System.Reflection;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyPlayerArtworkAsync()
    {
        var original = _playbackState.AudioPlayer;
        using var audio = new BufferFixturePlayer();
        _playback.PollTimer.Stop(); _playbackState.AudioPlayer = audio;
        try
        {
            const string url = "https://i1.sndcdn.com/player-artwork-fixture-large.jpg";
            const string fullUrl = "https://i1.sndcdn.com/player-artwork-fixture-t500x500.jpg";
            var fullBytes = ArtworkFixtureBitmap(500);
            await _runtime.ImageDiskCache.WriteAsync(url, ArtworkFixtureBitmap(100), _runtime.Lifetime.Token);
            await _runtime.ImageDiskCache.WriteAsync(fullUrl, fullBytes, _runtime.Lifetime.Token);
            var track = new SoundCloudTrack { Id = 79001, Title = "Проверка обложки", ArtworkUrl = url,
                Duration = 180000, User = new() { Username = "Pookie preview" } };
            _likes.ReplaceTracks(new([track], null)); _queue.SetQueue(track);
            await _playback.PlayAsync(track);
            await WaitForLikedLayoutAsync(() => _playerControls.Artwork.Source is ImageSource image && image.PixelWidth == 500);
            var shared = _artwork.Loader.LibraryCoverCache[track.Id];
            if (!ReferenceEquals(_playerControls.Artwork.Source, shared) || !ReferenceEquals(_playerControls.Expanded.Artwork.Source, shared) ||
                !ReferenceEquals(await _artwork.Loader.GetLibraryArtworkAsync(track), shared))
                throw new InvalidOperationException("Player and card used different cover sources.");
            await VerifyMainPlaybackGlassAsync();
            _playerControls.Expanded.SetOpen(true);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning && _playerControls.Expanded.Artwork.ActualWidth > 200);
            VerifyExpandedArtworkPixels(); CaptureUiPreview("artwork-first-open");
            _playerControls.Expanded.SetOpen(false); await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning);
            _playerControls.Expanded.SetOpen(true); await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning);
            VerifyExpandedArtworkPixels(); CaptureUiPreview("artwork-reopened");
            _playerControls.Expanded.SetOpen(false); await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning);

            await VerifyMiniArtworkFadeAsync(track, shared);
            // A compact-row cache from earlier playback cannot lock in a thumbnail.
            var next = track with { Id = 79002 };
            _artwork.Loader.CoverCache[next.Id] = ImageSource.FromBytes(ArtworkFixtureBitmap(100));
            _queue.SetQueue(next); await _playback.PlayAsync(next);
            await WaitForLikedLayoutAsync(() => _playerControls.Artwork.Source is ImageSource image && image.PixelWidth == 500);
            if (!ReferenceEquals(_playerControls.Artwork.Source, shared) || !ReferenceEquals(_artwork.Loader.CoverCache[next.Id], shared))
                throw new InvalidOperationException("A thumbnail cache suppressed full-size playback artwork.");

            const string arrivingUrl = "https://i1.sndcdn.com/player-artwork-arriving-large.jpg";
            var arrivingReply = new TaskCompletionSource<ImageSource?>();
            _artwork.Loader.ArtworkRequests[arrivingUrl] = arrivingReply.Task;
            var arriving = track with { Id = 79004, ArtworkUrl = arrivingUrl };
            _playerControls.Expanded.SetOpen(true);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning);
            _queue.SetQueue(arriving); await _playback.PlayAsync(arriving);
            await WaitForLoginFrameAsync();
            if (!ReferenceEquals(_playerControls.Expanded.Artwork.Source, shared) || _playerControls.Expanded.ArtworkFade.ContentOpacity != 0)
                throw new InvalidOperationException("The fullscreen player replaced its cover while the next one was pending.");
            await WaitForLikedLayoutAsync(() => _playerControls.Expanded.GlassBackdrop.IsCurrent);
            var center = _playerControls.Expanded.Artwork.Bounds.Center;
            var lensBounds = new Rect(center.X - 24, center.Y - 24, 48, 48);
            using var lens = new LiquidGlassLens();
            var beforeGlass = ReadArtworkLens(lensBounds, lens);
            var arrivingPixels = new byte[500 * 500 * 4];
            for (var i = 0; i < arrivingPixels.Length; i += 4)
            {
                arrivingPixels[i] = 32; arrivingPixels[i + 1] = 155; arrivingPixels[i + 2] = 225; arrivingPixels[i + 3] = 255;
            }
            var arrivingSource = ImageSource.FromBgraPixels(500, 500, arrivingPixels, hasAlpha: false);
            var blended = false;
            Color duringGlass = default;
            var previousOpacity = 0d;
            void SampleCover()
            {
                if (blended || !ReferenceEquals(_playerControls.Expanded.Artwork.Source, arrivingSource) ||
                    !ReferenceEquals(_playerControls.Expanded.OutgoingArtwork.Source, shared) || _playerControls.Expanded.ArtworkFade.ContentOpacity is not (> .35 and < .65)) return;
                blended = true;
                previousOpacity = _playerControls.Expanded.ArtworkFade.ContentOpacity;
                if (!_playerControls.Expanded.GlassBackdrop.IsBlending || !_playerControls.Expanded.GlassBackdrop.IsCurrent)
                    throw new InvalidOperationException("The artwork started to fade before both glass samples were ready.");
                duringGlass = ReadArtworkLens(lensBounds, lens);
                CaptureUiPreview("artwork-crossfade");
            }
            Window.FrameRendered += SampleCover;
            try
            {
                arrivingReply.SetResult(arrivingSource);
                await WaitForLikedLayoutAsync(() => ReferenceEquals(_playerControls.Expanded.Artwork.Source, arrivingSource) &&
                    _playerControls.Expanded.ArtworkFade.ContentOpacity == 0 && !_playerControls.Expanded.Artwork.IsMeasureDirty && !_playerControls.Expanded.Artwork.IsArrangeDirty);
            }
            finally { Window.FrameRendered -= SampleCover; }
            if (!blended || _playerControls.Expanded.OutgoingArtwork.Source != null)
                throw new InvalidOperationException("The new artwork skipped intermediate blend frames or retained the previous cover.");
            await WaitForLoginFrameAsync();
            var afterGlass = ReadArtworkLens(lensBounds, lens);
            var expectedGlass = beforeGlass.Lerp(afterGlass, 1 - previousOpacity);
            if (Math.Abs(beforeGlass.R - afterGlass.R) < 30 ||
                Math.Abs(duringGlass.R - expectedGlass.R) > 4 || Math.Abs(duringGlass.G - expectedGlass.G) > 4 ||
                Math.Abs(duringGlass.B - expectedGlass.B) > 4 || _playerControls.Expanded.GlassBackdrop.IsBlending)
                throw new InvalidOperationException($"Glass pixels did not follow the artwork fade: {beforeGlass} → {duringGlass} → {afterGlass}, expected {expectedGlass}.");
            VerifyExpandedArtworkPixels(); CaptureUiPreview("artwork-arrives-while-open");
            await VerifyQueueArtworkRevealAsync(arriving);

            // Rapid changes finish the current blend and discard stale completions.
            const string delayedUrl = "https://i1.sndcdn.com/player-artwork-delayed-large.jpg";
            var reply = new TaskCompletionSource<ImageSource?>();
            _artwork.Loader.ArtworkRequests[delayedUrl] = reply.Task;
            var oldGeneration = _playbackState.PlayGeneration;
            var delayed = _artwork.LoadArtworkAsync(track with { Id = 79003, ArtworkUrl = delayedUrl }, oldGeneration);
            _artwork.SetPlayerArtwork(shared, oldGeneration);
            await WaitForLikedLayoutAsync(() => ReferenceEquals(_playerControls.Expanded.Artwork.Source, shared) && _playerControls.Expanded.ArtworkFade.ContentOpacity > 0);
            _playbackState.Controller.Stop();
            var latest = ImageSource.FromBytes(ArtworkFixtureBitmap(300));
            _artwork.SetPlayerArtwork(latest, _playbackState.PlayGeneration);
            if (!ReferenceEquals(_playerControls.Expanded.Artwork.Source, shared) || !ReferenceEquals(_playerControls.Expanded.OutgoingArtwork.Source, arrivingSource))
                throw new InvalidOperationException("A rapid cover change interrupted the current blend.");
            reply.SetResult(shared); await delayed;
            await WaitForLikedLayoutAsync(() => ReferenceEquals(_playerControls.Expanded.Artwork.Source, latest) && _playerControls.Expanded.ArtworkFade.ContentOpacity == 0);
            if (!ReferenceEquals(_playerControls.Artwork.Source, latest) || !ReferenceEquals(_playerControls.Expanded.Artwork.Source, latest))
                throw new InvalidOperationException("A stale cover replaced the selected track.");
            await VerifyPlayerColorsAsync();
            CaptureUiPreview("artwork-missing-fullscreen");
            await VerifyPausedPlayerRestoreAsync(track, audio);
            Console.WriteLine("ARTWORK_UI_OK: full-size shared sources, sharp fullscreen textures, delayed and rapid cover crossfades, queue thumbnail reveal, thumbnail-cache upgrades and stale completion rejection");
        }
        catch (Exception error) { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("ARTWORK_UI_FAILED: " + error); }
        finally { _playbackState.AudioPlayer = original; Window.Close(); }
    }

    private async Task VerifyMiniArtworkFadeAsync(SoundCloudTrack track, ImageSource original)
    {
        const string url = "https://i1.sndcdn.com/mini-fade-fixture-large.jpg";
        var reply = new TaskCompletionSource<ImageSource?>();
        _artwork.Loader.ArtworkRequests[url] = reply.Task;
        var next = track with { Id = 79007, ArtworkUrl = url };
        _queue.StartQueueContext(new("mini-artwork", "Проверка очереди", ""), [track, next], track);
        await _queue.SkipAsync(1, naturalEnd: true);
        await WaitForLoginFrameAsync();
        if (!ReferenceEquals(_playerControls.Artwork.Source, original) || _playerControls.MiniArtworkFade.ContentOpacity != 0)
            throw new InvalidOperationException("A pending mini cover replaced the displayed artwork.");
        var incoming = ImageSource.FromBytes(ArtworkFixtureBitmap(256));
        reply.SetResult(incoming);
        await WaitForLikedLayoutAsync(() => ReferenceEquals(_playerControls.Artwork.Source, incoming) && _playerControls.MiniArtworkFade.ContentOpacity is > 0 and < 1);
        if (!ReferenceEquals(_playerControls.OutgoingMiniArtwork.Source, original))
            throw new InvalidOperationException("The mini cover fade did not retain the previous artwork.");
        var newer = ImageSource.FromBytes(ArtworkFixtureBitmap(64));
        _artwork.SetPlayerArtwork(newer, _playbackState.Controller.Stop());
        _artwork.SetPlayerArtwork(original, _playbackState.PlayGeneration - 1);
        await WaitForLikedLayoutAsync(() => ReferenceEquals(_playerControls.Artwork.Source, newer) && _playerControls.MiniArtworkFade.ContentOpacity == 0);
        if (_playerControls.OutgoingMiniArtwork.Source != null) throw new InvalidOperationException("Mini cover retained the faded image.");
        _artwork.SetPlayerArtwork(null, _playbackState.PlayGeneration);
        await WaitForLikedLayoutAsync(() => ReferenceEquals(_playerControls.Artwork.Source, Icons.Source(Icons.MissingTrackArtwork)) && _playerControls.MiniArtworkFade.ContentOpacity == 0);
        Console.WriteLine("MINI_ARTWORK_FADE_OK: delayed, rapid, stale and missing covers");
    }

    private async Task VerifyPausedPlayerRestoreAsync(SoundCloudTrack track, BufferFixturePlayer audio)
    {
        const long count = 1_234_567;
        track = track with { PlaybackCount = count };
        var owner = new SoundCloudUser { Id = 71, Username = "Fixture" };
        _identity.User = owner;
        if (!_options.Preferences.RestoreLastTrack) throw new InvalidOperationException("Restore must default to on.");
        await _playback.PlayAsync(track);
        await _settings.Configuration.FlushAsync();
        var saved = _settings.Configuration.Load();
        if (saved.LastTrack?.Id != track.Id || saved.LastTrack.PlaybackCount != count)
            throw new InvalidOperationException("Played track and play count did not persist.");
        _queue.EndPlayback();
        _playbackState.CurrentTrack = null; _playerControls.PlayerVisible.Value = false; _queue.State.Clear();
        _identity.User = owner with { Id = 72 };
        _options.Preferences = saved;
        _playback.RestoreLastPlayerTrack();
        if (_playbackState.CurrentTrack != null) throw new InvalidOperationException("Another account restored the saved player.");
        _identity.User = owner;
        _options.Preferences = saved with { RestoreLastTrack = false };
        _playback.RestoreLastPlayerTrack();
        if (_playbackState.CurrentTrack != null) throw new InvalidOperationException("Disabled restoration opened the player.");
        _options.Preferences = saved;
        var plays = audio.PlayCount;
        _playback.RestoreLastPlayerTrack(); _playback.Poll();
        if (audio.PlayCount != plays || audio.State.Playing || _playbackState.AudioReady || _playbackState.AudioPreparing || !_playbackState.Paused || _playbackState.IsPlaying.Value ||
            !_playerControls.PlayerVisible.Value || _playbackState.CurrentTrack?.Id != track.Id || _playerControls.Title.Value != track.Title || _playerControls.Artist.Value != track.Author ||
            _queue.State.Current?.Track.Id != track.Id || _playerControls.Progress.Value != 0 || _playerControls.TotalTime.Value != TrackText.FormatTime(track.DurationSeconds))
            throw new InvalidOperationException("Restoring must show the last track without preparing or starting audio.");

        _playerControls.Expanded.SetOpen(false);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Host.IsVisible);
        bool QueueShows(string text) => _rowState.CompactTrackRows.Any(row => row.Track?.Id == track.Id &&
            row.EntryId == _queue.State.Current?.EntryId && _queue.QueueList.IsAncestorOf(row.Root) && row.Plays.Text == text);
        _queue.QueueOpen.Value = true;
        await WaitForLikedLayoutAsync(() => QueueShows(TrackText.ShortCount(count)));
        _queue.QueueOpen.Value = false;

        var oldSession = _runtime.Api.Session;
        var oldTransport = _runtime.Api.BrowserTransport;
        var browser = new TrackPageFixtureBrowser([]) { DelayTrack = track.Id };
        try
        {
            _queue.EndPlayback();
            _playbackState.CurrentTrack = null; _playerControls.PlayerVisible.Value = false; _queue.State.Clear();
            _options.Preferences = saved with { LastTrack = saved.LastTrack with { PlaybackCount = null } };
            _runtime.Api.Session = new("fixture", "fixture-token", "Test");
            _runtime.Api.BrowserTransport = browser;
            _playback.RestoreLastPlayerTrack();
            _queue.QueueOpen.Value = true;
            await WaitForLikedLayoutAsync(() => QueueShows("—"));
            browser.Delayed.SetResult(track with { PlaybackCount = 0 });
            await WaitForLikedLayoutAsync(() => QueueShows("0"));
            await _settings.Configuration.FlushAsync();
            if (_settings.Configuration.Load().LastTrack?.PlaybackCount != 0 || _playbackState.CurrentTrack?.PlaybackCount != 0 ||
                audio.PlayCount != plays || !_playbackState.Paused || _playbackState.AudioPreparing || _playbackState.AudioReady)
                throw new InvalidOperationException("Missing play count must be filled and saved without starting audio.");
        }
        finally
        {
            _queue.QueueOpen.Value = false;
            _runtime.Api.Session = oldSession;
            _runtime.Api.BrowserTransport = oldTransport;
        }
        await _playback.ToggleAsync();
        if (audio.PlayCount != plays + 1 || !_playbackState.AudioReady || !_playbackState.IsPlaying.Value || _playbackState.CurrentTrack?.Id != track.Id)
            throw new InvalidOperationException("Play did not start the restored track.");
        Console.WriteLine("PLAYER_RESTORE_OK: persisted selection, queue play counts, legacy settings, account isolation, opt-out, paused startup and explicit play");
    }

    private async Task VerifyMainPlaybackGlassAsync()
    {
        var scale = Window.DpiScale;
        await WaitForLikedLayoutAsync(() => Math.Abs(_playerControls.PlayerPlayButton.ActualWidth - 34) < 1 / scale &&
            _shellControls.PlayerChrome.Opacity == 1 && !_playerControls.Backdrop.Running);
        var bounds = _playerControls.PlayerPlayButton.Bounds;
        var palette = _playerControls.Backdrop.Target;
        var red = await SampleAsync(Color.FromRgb(73, 22, 28));
        var blue = await SampleAsync(Color.FromRgb(22, 33, 73));
        if (red.R - red.B < 20 || blue.B - blue.R < 20 || _playerControls.PlayerPlayButton.Bounds != bounds)
            throw new InvalidOperationException($"Main play glass did not sample the player gradient in place: {red}, {blue}.");
        _playerControls.Backdrop.SetPalette(palette);

        Window.Activate();
        await WaitForLikedLayoutAsync(() => Window.IsActive && _playbackState.IsPlaying.Value);
        RouteWaveformClick(bounds.Center);
        await WaitForLikedLayoutAsync(() => !_playbackState.IsPlaying.Value);
        await VerifyGlyphCenterAsync("play");
        RouteWaveformClick(bounds.Center);
        await WaitForLikedLayoutAsync(() => _playbackState.IsPlaying.Value);
        await VerifyGlyphCenterAsync("pause");
        CaptureUiPreview("player-play-glass");
        Console.WriteLine("PLAYER_PLAY_GLASS_OK: gradient follows the player palette; play/pause still works in place");

        async Task VerifyGlyphCenterAsync(string name)
        {
            await WaitForLoginFrameAsync();
            var pixels = CaptureSectionButton(_playerControls.PlayerPlayButton);
            var width = (int)Math.Ceiling(bounds.Width * scale);
            var height = (int)Math.Ceiling(bounds.Height * scale);
            var count = 0;
            double sumX = 0, sumY = 0;
            // The bright area of a triangle has its center left of its bounding-box midpoint.
            for (var y = height / 6; y < height * 5 / 6; y++)
            for (var x = width / 6; x < width * 5 / 6; x++)
            {
                var offset = (y * width + x) * 4;
                if (pixels[offset] < 200 || pixels[offset + 1] < 200 || pixels[offset + 2] < 200) continue;
                count++;
                sumX += x + .5;
                sumY += y + .5;
            }
            var centerX = sumX / count;
            var centerY = sumY / count;
            if (count == 0 || Math.Abs(centerX - bounds.Width * scale / 2) > 1 ||
                Math.Abs(centerY - bounds.Height * scale / 2) > 1)
                throw new InvalidOperationException($"Player {name} ink is off center: {centerX}, {centerY} in {width}x{height} pixels.");
            Console.WriteLine($"PLAYER_GLYPH_CENTER {name} scale={scale:F2} dx_px={centerX - bounds.Width * scale / 2:F2} dy_px={centerY - bounds.Height * scale / 2:F2}");
        }

        async Task<Color> SampleAsync(Color color)
        {
            _playerControls.Backdrop.SetPalette(new(color, color, color));
            await WaitForLikedLayoutAsync(() => !_playerControls.Backdrop.Running);
            var pixels = CaptureSectionButton(_playerControls.PlayerPlayButton);
            var width = (int)Math.Ceiling(bounds.Width * scale);
            // Read the glass to the left of the centered play/pause glyph.
            var i = ((int)(17 * scale) * width + (int)(6 * scale)) * 4;
            return Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]);
        }
    }

    private Color ReadArtworkLens(Rect bounds, LiquidGlassLens lens)
    {
        using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(48, 48, 1));
        using var context = Window.GraphicsFactory.CreateContext(surface);
        context.BeginFrame(surface);
        context.Clear(Color.Transparent);
        context.Translate(-bounds.X, -bounds.Y);
        _playerControls.Expanded.GlassBackdrop.Draw(context, bounds, new CornerRadius(24), lens: lens);
        context.EndFrame();
        var cpu = (ICpuPixelSurface)surface;
        var pixels = cpu.GetReadOnlyPixelSpan();
        var i = 24 * cpu.StrideBytes + 24 * 4;
        return Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]);
    }

    private async Task VerifyQueueArtworkRevealAsync(SoundCloudTrack playing)
    {
        const string queuedUrl = "https://i1.sndcdn.com/queue-artwork-arriving-large.jpg";
        var queued = playing with { Id = 79005, ArtworkUrl = queuedUrl };
        var thumbnail = ImageSource.FromBytes(ArtworkFixtureBitmap(_artwork.Loader.CompactArtworkSide(CompactTrackRow.CoverSize)));
        var reply = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _artwork.Loader.CompactArtworkRequests[(queuedUrl, _artwork.Loader.CompactArtworkSide(CompactTrackRow.CoverSize))] = reply.Task;
        _queue.State.Enqueue(queued, false);
        _queue.RefreshQueue();
        _playerControls.Expanded.SetOpen(false);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Host.IsVisible);
        _shell.ToggleCompactQueue();
        CompactTrackRow? compact = null;
        await WaitForLikedLayoutAsync(() =>
        {
            compact = _rowState.CompactTrackRows.FirstOrDefault(item => item.Track?.Id == queued.Id && _queue.QueueList.IsAncestorOf(item.Root));
            return compact != null && compact.Cover.ActualWidth > 0 && ArtworkSkeleton(compact.Cover).Running;
        });
        VerifyShimmer(compact!.Cover);
        _playerControls.Expanded.SetOpen(true);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning);
        _playerControls.Expanded.TogglePanel(PlayerPanel.Queue);
        CompactTrackRow? row = null;
        await WaitForLikedLayoutAsync(() =>
        {
            row = _playerControls.Expanded.Queue.Rows.Values.FirstOrDefault(item => item.Track?.Id == queued.Id);
            return !_playerControls.Expanded.PanelAnimation.IsRunning && row != null && ArtworkSkeleton(row.Cover).Running;
        });
        var cover = row!.Cover;
        var skeleton = ArtworkSkeleton(cover);
        VerifyShimmer(cover);
        var blended = false;
        void Sample() => blended |= ReferenceEquals(cover.Source, thumbnail) &&
            skeleton.IsVisible && !skeleton.Running && cover.Opacity is > 0 and < 1 &&
            Math.Abs(cover.Opacity + skeleton.Opacity - 1) < .001;
        Window.FrameRendered += Sample;
        try
        {
            reply.SetResult(thumbnail);
            await WaitForLikedLayoutAsync(() => ReferenceEquals(cover.Source, thumbnail) && !skeleton.IsVisible);
        }
        finally { Window.FrameRendered -= Sample; }
        if (!blended || skeleton.Opacity != 1 || cover.Opacity != 1)
            throw new InvalidOperationException("A delayed queue thumbnail skipped its reveal or left the recycled skeleton translucent.");
        _playerControls.Expanded.TogglePanel(PlayerPanel.Queue);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.PanelAnimation.IsRunning);

        void VerifyShimmer(Image image)
        {
            var pixels = CaptureSectionButton(ArtworkSkeleton(image));
            var alpha = pixels[3];
            if (alpha is 0 or >= 64 || pixels[0] != pixels[1] || pixels[1] != pixels[2] || pixels[0] < alpha - 1)
                throw new InvalidOperationException($"Expected translucent white queue artwork, got BGRA {pixels[0]},{pixels[1]},{pixels[2]},{alpha}.");
        }
    }

    private void VerifyExpandedArtworkPixels()
    {
        // Inspect the actual native resource before a CPU preview can realize its own image.
        var native = typeof(Image).GetField("_cachedImage", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(_playerControls.Expanded.Artwork) as IImage;
        if (native == null || native.PixelWidth < 500 || native.PixelHeight < 500)
            throw new InvalidOperationException($"Fullscreen retained a thumbnail texture: {native?.PixelWidth}x{native?.PixelHeight}.");
    }

    private static byte[] ArtworkFixtureBitmap(int size)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        var stride = (size * 3 + 3) & ~3;
        writer.Write((ushort)0x4d42); writer.Write(54 + stride * size); writer.Write(0); writer.Write(54);
        writer.Write(40); writer.Write(size); writer.Write(size); writer.Write((ushort)1); writer.Write((ushort)24);
        writer.Write(0); writer.Write(stride * size); writer.Write(3780); writer.Write(3780); writer.Write(0); writer.Write(0);
        var row = new byte[stride];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var high = ((x / 3 + y / 3) & 1) == 0;
                row[x * 3] = (byte)(high ? 220 : 20); row[x * 3 + 1] = (byte)(high ? 190 : 30); row[x * 3 + 2] = (byte)(high ? 250 : 50);
            }
            writer.Write(row);
        }
        return stream.ToArray();
    }
}
