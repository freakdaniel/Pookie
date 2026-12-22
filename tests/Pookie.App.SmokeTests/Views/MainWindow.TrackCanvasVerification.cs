using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Playback;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private void VerifyLiveTrackGlass()
    {
        // Render without the card. Beneath the icons and text the glass should
        // contain only its translucent tint and rim, never an opaque old frame.
        foreach (var control in new FrameworkElement[] { _track.Details.PlayButton, _track.Details.LikeButton, _track.Details.RepostButton, _track.Details.Comments.Composer })
        {
            var pixels = CaptureSectionButton(control);
            var width = (int)Math.Ceiling(control.ActualWidth * Window.DpiScale);
            var height = (int)Math.Ceiling(control.ActualHeight * Window.DpiScale);
            var translucent = 0;
            for (var y = height / 4; y < 3 * height / 4; y++)
            for (var x = width / 4; x < 3 * width / 4; x++)
                if (pixels[(y * width + x) * 4 + 3] is > 0 and < 128) translucent++;
            if (translucent < width * height / 16)
                throw new InvalidOperationException($"Canvas obscured by {control.GetType().Name} ({translucent} translucent pixels).");
        }
    }

    private async Task VerifyTrackCanvasAsync(SoundCloudTrack[] fixtures, ImageSource art, bool network)
    {
        _playback.PollTimer.Stop();
        using var fixture = new CanvasFixture();
        using var client = new HttpClient(network ? new ShotRequests(null) : fixture);
        _canvas.CanvasClient = new CanvasClient(client);
        _playerControls.Expanded.Layout.ReduceMotion = false;
        _canvas.RefreshTrackCanvas();
        await WaitForLikedLayoutAsync(() => ReferenceEquals(_track.Details.Backdrop.Source, art));
        if (_canvas.TrackCanvas != null || _canvas.TrackCanvasLayer.Frame != 0) throw new InvalidOperationException("Artist art started a canvas.");

        if (!network)
        {
            var state = _track.Details.State!;
            _track.Details.State = state with { Track = fixtures[1] with { Sharing = "private" } };
            _canvas.RefreshTrackCanvas();
            if (_canvas.TrackCanvas != null) throw new InvalidOperationException("Private metadata started a search.");
            _track.Details.State = state with { Track = fixtures[1] };
            _playerControls.Expanded.Layout.ReduceMotion = true;
            _canvas.RefreshTrackCanvas();
            if (_canvas.TrackCanvas != null) throw new InvalidOperationException("Reduced motion started a preview.");
            _playerControls.Expanded.Layout.ReduceMotion = false;
            using var delayed = new CanvasFixture();
            using var delayedClient = new HttpClient(delayed);
            _canvas.CanvasClient = new CanvasClient(delayedClient);
            _canvas.RefreshTrackCanvas();
            await delayed.Downloading.Task.WaitAsync(TimeSpan.FromSeconds(4));
            _track.Details.State = state;
            _canvas.RefreshTrackCanvas();
            await delayed.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(4));
            if (_canvas.TrackCanvas != null || _canvas.TrackCanvasLayer.Frame != 0) throw new InvalidOperationException("Stale download survived.");
            _canvas.CanvasClient = new CanvasClient(client);
        }
        var initial = _playbackState.CurrentTrack?.Id;
        await _track.Details.OpenAsync(fixtures[1]);
        await WaitForLikedLayoutAsync(() => _track.Details.Backdrop.Source is ImageSource && _track.Details.Cover.Source is ImageSource && _canvas.TrackCanvasVisible);
        if (!network) await fixture.Downloading.Task.WaitAsync(TimeSpan.FromSeconds(4));
        var cover = _track.Details.Cover.Source;
        // Initial and full metadata can independently finish the same blur.
        // Compare its pixels even when the second load replaces the instance.
        byte[] FallbackPixels()
        {
            var source = (ImageSource)_track.Details.Backdrop.Source!;
            var buffer = new byte[source.PixelWidth * source.PixelHeight * 4];
            source.CopyPixels(buffer, source.PixelWidth * 4);
            return buffer;
        }
        var fallback = FallbackPixels();
        CaptureUiPreview("track-canvas-before");
        if (!network && _canvas.TrackCoverFlip.Progress != 0) throw new InvalidOperationException("Cover flipped before the first frame.");
        fixture.Release.TrySetResult();
        await WaitForLikedLayoutAsync(() => _canvas.TrackCanvasLayer.Frame > 12, network ? 35000 : 6000);
        if (_playbackState.CurrentTrack?.Id != initial || !ReferenceEquals(cover, _track.Details.Cover.Source) ||
            !fallback.SequenceEqual(FallbackPixels()) || _canvas.TrackCanvasLayer.IsHitTestVisible)
            throw new InvalidOperationException("Card preview changed playback, artwork or hit testing.");
        await WaitForLikedLayoutAsync(() => _canvas.TrackCoverFlip.Progress == 1);
        var coverPixels = CaptureSectionButton(_canvas.TrackCoverFlip);
        var pixels = CaptureSectionButton(_canvas.TrackCanvasLayer);
        var frame = _canvas.TrackCanvasLayer.Frame;
        await WaitForLikedLayoutAsync(() => _canvas.TrackCanvasLayer.Frame > frame + 5);
        if (pixels.SequenceEqual(CaptureSectionButton(_canvas.TrackCanvasLayer)))
            throw new InvalidOperationException("The card canvas did not render changing pixels.");
        if (coverPixels.SequenceEqual(CaptureSectionButton(_canvas.TrackCoverFlip)))
            throw new InvalidOperationException("The reverse side of the cover did not play the video.");
        CaptureUiPreview("track-canvas-playing");
        // The opening seconds of ДИНАСТИЯ are nearly black. Include a later
        // shot so a stale dark tint is visible in the preview as well.
        await WaitForLikedLayoutAsync(() => _canvas.TrackCanvasLayer.Frame > frame + (network ? 130 : 20), 10000);
        CaptureUiPreview("track-canvas-glass");
        VerifyLiveTrackGlass();
        if (!_track.Details.Waveform.OnArtwork) throw new InvalidOperationException("Missing waveform contrast.");
        var session = _canvas.CanvasSession;
        Console.WriteLine($"TRACK_CANVAS_STARTED bytes={_canvas.TrackCanvas?.Bytes?.Length} frame={_canvas.TrackCanvasLayer.Frame}");
        if (!network)
        {
            var point = _track.Details.Cover.Bounds.Center;
            RouteContextRightClick(point);
            await WaitForLikedLayoutAsync(() => _artwork.CoverMenu.Reveal > .999);
            var view = _artwork.CoverMenu.Buttons.Single(button =>
                (button.FindVisualChild<TextBlock>() as TextBlock)?.Text == "Посмотреть обложку");
            RouteWaveformClick(view.Bounds.Center);
            await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Open.Value && _chat.Page.Viewer.Surface.Reveal > .999);
            if (!ReferenceEquals(_chat.Page.Viewer.Image.Source, cover) || _canvas.TrackCoverFlip.Progress != 1)
                throw new InvalidOperationException("The Canvas menu did not open the original cover.");
            RouteShareKey(Key.Escape);
            await _chat.Page.Viewer.Closing;

            RouteWaveformClick(point);
            await WaitForLikedLayoutAsync(() => _canvas.TrackCoverFlip.Progress is > 0 and < 1);
            CaptureUiPreview("track-canvas-turn");
            RouteWaveformClick(point);
            await WaitForLikedLayoutAsync(() => _canvas.TrackCoverFlip.Progress == 1);
            RouteWaveformClick(point);
            await WaitForLikedLayoutAsync(() => _canvas.TrackCoverFlip.Progress == 0);
            frame = _canvas.TrackCanvasLayer.Frame;
            await WaitForLikedLayoutAsync(() => _canvas.TrackCanvasLayer.Frame > frame + 5);
            if (_canvas.TrackCoverFlip.Progress != 0 || _chat.Page.Viewer.Open.Value)
                throw new InvalidOperationException("A later frame overrode the selected artwork side.");
            RouteWaveformClick(point);
            await WaitForLikedLayoutAsync(() => _canvas.TrackCoverFlip.Progress == 1);
        }
        _queue.SetQueue(fixtures[1]);
        await _playback.PlayAsync(fixtures[1]);
        await WaitForLikedLayoutAsync(() => _playbackState.IsPlaying.Value && !_playbackState.Loading.Value && _canvas.PlayerCanvas != null);
        if (_canvas.TrackCanvas != _canvas.PlayerCanvas || _canvas.CanvasSession != session)
            throw new InvalidOperationException("Playing a previewed track restarted the decoder or download.");
        _playback.SetPlaybackPaused(true);
        await WaitForLikedLayoutAsync(() => !session!.Snapshot().Playing);
        frame = _canvas.TrackCanvasLayer.Frame;
        await Task.Delay(250);
        if (frame != _canvas.TrackCanvasLayer.Frame) throw new InvalidOperationException("The paused card kept playing.");
        VerifyLiveTrackGlass();
        _playback.SetPlaybackPaused(false);
        await WaitForLikedLayoutAsync(() => _canvas.TrackCanvasLayer.Frame > frame);
        _playerControls.Expanded.SetOpen(true);
        await WaitForLikedLayoutAsync(() => _canvas.CanvasFrame > 0 && _playerControls.Expanded.Reveal == 1);
        frame = _canvas.TrackCanvasLayer.Frame;
        _playerControls.Expanded.SetOpen(false);
        await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Host.IsVisible && _canvas.TrackCanvasLayer.Frame > frame);
        if (_canvas.CanvasSession != session || !network && fixture.Downloads != 1)
            throw new InvalidOperationException("Expanded player did not share the card session.");
        if (!network)
        {
            _track.Details.State = _track.Details.State! with { Track = fixtures[1] with
                { Description = string.Join("\n", Enumerable.Repeat("Long description", 100)) } };
            _track.Details.RenderTrackDetailHeader();
            await WaitForLikedLayoutAsync(() => SmoothScroll.Maximum(_shellControls.ShellScroll) > 500);
            _shellControls.ShellScroll.SetScrollOffsets(0, SmoothScroll.Maximum(_shellControls.ShellScroll));
            await WaitForLikedLayoutAsync(() => !_canvas.TrackCanvasVisible && !session!.Snapshot().Playing);
            frame = _canvas.TrackCanvasLayer.Frame;
            await Task.Delay(150);
            if (frame != _canvas.TrackCanvasLayer.Frame) throw new InvalidOperationException("Offscreen frame changed.");
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            await WaitForLikedLayoutAsync(() => _canvas.TrackCanvasVisible && _canvas.TrackCanvasLayer.Frame > frame);
        }
        await _track.Details.OpenAsync(fixtures[0] with { Visuals = null });
        await WaitForLikedLayoutAsync(() => ReferenceEquals(_track.Details.Backdrop.Source, art));
        if (_canvas.TrackCanvas != null || _canvas.TrackCanvasLayer.Frame != 0 || _canvas.TrackCoverFlip.Progress != 0)
            throw new InvalidOperationException("A previous canvas covered the artist's background.");
        await WaitForLikedLayoutAsync(() => _track.Details.Glass!.IsCurrent);
        await _navigation.PageCoordinator.MoveAsync(-1);
        await WaitForLikedLayoutAsync(() => _canvas.TrackCanvasLayer.Frame > 0);
        if (_canvas.TrackCanvas != _canvas.PlayerCanvas || !network && fixture.Downloads != 1)
            throw new InvalidOperationException("History lost the player canvas.");
        Console.WriteLine("TRACK_CANVAS_OK: cover flip, artwork preview, artist priority, silent preview, live glass, pause, static glass restoration, shared decoder, navigation and cache reuse");
    }
}
