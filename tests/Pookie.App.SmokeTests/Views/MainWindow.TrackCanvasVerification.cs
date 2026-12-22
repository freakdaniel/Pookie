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
        foreach (var control in new FrameworkElement[] { trackDetails.PlayButton, trackDetails.LikeButton, trackDetails.RepostButton, trackDetails.Comments.Composer })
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
        timer.Stop();
        using var fixture = new CanvasFixture();
        using var client = new HttpClient(network ? new ShotRequests(null) : fixture);
        canvasClient = new CanvasClient(client);
        fullPlayer.Layout.ReduceMotion = false;
        RefreshTrackCanvas();
        await WaitForLikedLayoutAsync(() => ReferenceEquals(trackDetails.Backdrop.Source, art));
        if (trackCanvas != null || trackCanvasLayer.Frame != 0) throw new InvalidOperationException("Artist art started a canvas.");

        if (!network)
        {
            var state = trackDetails.State!;
            trackDetails.State = state with { Track = fixtures[1] with { Sharing = "private" } };
            RefreshTrackCanvas();
            if (trackCanvas != null) throw new InvalidOperationException("Private metadata started a search.");
            trackDetails.State = state with { Track = fixtures[1] };
            fullPlayer.Layout.ReduceMotion = true;
            RefreshTrackCanvas();
            if (trackCanvas != null) throw new InvalidOperationException("Reduced motion started a preview.");
            fullPlayer.Layout.ReduceMotion = false;
            using var delayed = new CanvasFixture();
            using var delayedClient = new HttpClient(delayed);
            canvasClient = new CanvasClient(delayedClient);
            RefreshTrackCanvas();
            await delayed.Downloading.Task.WaitAsync(TimeSpan.FromSeconds(4));
            trackDetails.State = state;
            RefreshTrackCanvas();
            await delayed.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(4));
            if (trackCanvas != null || trackCanvasLayer.Frame != 0) throw new InvalidOperationException("Stale download survived.");
            canvasClient = new CanvasClient(client);
        }
        var initial = current?.Id;
        await trackDetails.OpenAsync(fixtures[1]);
        await WaitForLikedLayoutAsync(() => trackDetails.Backdrop.Source is ImageSource && trackDetails.Cover.Source is ImageSource && trackCanvasVisible);
        if (!network) await fixture.Downloading.Task.WaitAsync(TimeSpan.FromSeconds(4));
        var cover = trackDetails.Cover.Source;
        // Initial and full metadata can independently finish the same blur.
        // Compare its pixels even when the second load replaces the instance.
        byte[] FallbackPixels()
        {
            var source = (ImageSource)trackDetails.Backdrop.Source!;
            var buffer = new byte[source.PixelWidth * source.PixelHeight * 4];
            source.CopyPixels(buffer, source.PixelWidth * 4);
            return buffer;
        }
        var fallback = FallbackPixels();
        CaptureUiPreview("track-canvas-before");
        if (!network && trackCoverFlip.Progress != 0) throw new InvalidOperationException("Cover flipped before the first frame.");
        fixture.Release.TrySetResult();
        await WaitForLikedLayoutAsync(() => trackCanvasLayer.Frame > 12, network ? 35000 : 6000);
        if (current?.Id != initial || !ReferenceEquals(cover, trackDetails.Cover.Source) ||
            !fallback.SequenceEqual(FallbackPixels()) || trackCanvasLayer.IsHitTestVisible)
            throw new InvalidOperationException("Card preview changed playback, artwork or hit testing.");
        await WaitForLikedLayoutAsync(() => trackCoverFlip.Progress == 1);
        var coverPixels = CaptureSectionButton(trackCoverFlip);
        var pixels = CaptureSectionButton(trackCanvasLayer);
        var frame = trackCanvasLayer.Frame;
        await WaitForLikedLayoutAsync(() => trackCanvasLayer.Frame > frame + 5);
        if (pixels.SequenceEqual(CaptureSectionButton(trackCanvasLayer)))
            throw new InvalidOperationException("The card canvas did not render changing pixels.");
        if (coverPixels.SequenceEqual(CaptureSectionButton(trackCoverFlip)))
            throw new InvalidOperationException("The reverse side of the cover did not play the video.");
        CaptureUiPreview("track-canvas-playing");
        // The opening seconds of ДИНАСТИЯ are nearly black. Include a later
        // shot so a stale dark tint is visible in the preview as well.
        await WaitForLikedLayoutAsync(() => trackCanvasLayer.Frame > frame + (network ? 130 : 20), 10000);
        CaptureUiPreview("track-canvas-glass");
        VerifyLiveTrackGlass();
        if (!trackDetails.Waveform.OnArtwork) throw new InvalidOperationException("Missing waveform contrast.");
        var session = canvasSession;
        Console.WriteLine($"TRACK_CANVAS_STARTED bytes={trackCanvas?.Bytes?.Length} frame={trackCanvasLayer.Frame}");
        if (!network)
        {
            var point = trackDetails.Cover.Bounds.Center;
            RouteContextRightClick(point);
            await WaitForLikedLayoutAsync(() => trackCoverMenu.Reveal > .999);
            var view = trackCoverMenu.Buttons.Single(button =>
                (button.FindVisualChild<TextBlock>() as TextBlock)?.Text == "Посмотреть обложку");
            RouteWaveformClick(view.Bounds.Center);
            await WaitForLikedLayoutAsync(() => chats.Viewer.Open.Value && chats.Viewer.Surface.Reveal > .999);
            if (!ReferenceEquals(chats.Viewer.Image.Source, cover) || trackCoverFlip.Progress != 1)
                throw new InvalidOperationException("The Canvas menu did not open the original cover.");
            RouteShareKey(Key.Escape);
            await chats.Viewer.Closing;

            RouteWaveformClick(point);
            await WaitForLikedLayoutAsync(() => trackCoverFlip.Progress is > 0 and < 1);
            CaptureUiPreview("track-canvas-turn");
            RouteWaveformClick(point);
            await WaitForLikedLayoutAsync(() => trackCoverFlip.Progress == 1);
            RouteWaveformClick(point);
            await WaitForLikedLayoutAsync(() => trackCoverFlip.Progress == 0);
            frame = trackCanvasLayer.Frame;
            await WaitForLikedLayoutAsync(() => trackCanvasLayer.Frame > frame + 5);
            if (trackCoverFlip.Progress != 0 || chats.Viewer.Open.Value)
                throw new InvalidOperationException("A later frame overrode the selected artwork side.");
            RouteWaveformClick(point);
            await WaitForLikedLayoutAsync(() => trackCoverFlip.Progress == 1);
        }
        SetQueue(fixtures[1]);
        await PlayAsync(fixtures[1]);
        await WaitForLikedLayoutAsync(() => isPlaying.Value && !playbackLoading.Value && playerCanvas != null);
        if (trackCanvas != playerCanvas || canvasSession != session)
            throw new InvalidOperationException("Playing a previewed track restarted the decoder or download.");
        SetPlaybackPaused(true);
        await WaitForLikedLayoutAsync(() => !session!.Snapshot().Playing);
        frame = trackCanvasLayer.Frame;
        await Task.Delay(250);
        if (frame != trackCanvasLayer.Frame) throw new InvalidOperationException("The paused card kept playing.");
        VerifyLiveTrackGlass();
        SetPlaybackPaused(false);
        await WaitForLikedLayoutAsync(() => trackCanvasLayer.Frame > frame);
        fullPlayer.SetOpen(true);
        await WaitForLikedLayoutAsync(() => canvasFrame > 0 && fullPlayer.Reveal == 1);
        frame = trackCanvasLayer.Frame;
        fullPlayer.SetOpen(false);
        await WaitForLikedLayoutAsync(() => !fullPlayer.Host.IsVisible && trackCanvasLayer.Frame > frame);
        if (canvasSession != session || !network && fixture.Downloads != 1)
            throw new InvalidOperationException("Expanded player did not share the card session.");
        if (!network)
        {
            trackDetails.State = trackDetails.State! with { Track = fixtures[1] with
                { Description = string.Join("\n", Enumerable.Repeat("Long description", 100)) } };
            trackDetails.RenderTrackDetailHeader();
            await WaitForLikedLayoutAsync(() => SmoothScroll.Maximum(shellScroll) > 500);
            shellScroll.SetScrollOffsets(0, SmoothScroll.Maximum(shellScroll));
            await WaitForLikedLayoutAsync(() => !trackCanvasVisible && !session!.Snapshot().Playing);
            frame = trackCanvasLayer.Frame;
            await Task.Delay(150);
            if (frame != trackCanvasLayer.Frame) throw new InvalidOperationException("Offscreen frame changed.");
            shellScroll.SetScrollOffsets(0, 0);
            await WaitForLikedLayoutAsync(() => trackCanvasVisible && trackCanvasLayer.Frame > frame);
        }
        await trackDetails.OpenAsync(fixtures[0] with { Visuals = null });
        await WaitForLikedLayoutAsync(() => ReferenceEquals(trackDetails.Backdrop.Source, art));
        if (trackCanvas != null || trackCanvasLayer.Frame != 0 || trackCoverFlip.Progress != 0)
            throw new InvalidOperationException("A previous canvas covered the artist's background.");
        await WaitForLikedLayoutAsync(() => trackDetails.Glass!.IsCurrent);
        await pageCoordinator.MoveAsync(-1);
        await WaitForLikedLayoutAsync(() => trackCanvasLayer.Frame > 0);
        if (trackCanvas != playerCanvas || !network && fixture.Downloads != 1)
            throw new InvalidOperationException("History lost the player canvas.");
        Console.WriteLine("TRACK_CANVAS_OK: cover flip, artwork preview, artist priority, silent preview, live glass, pause, static glass restoration, shared decoder, navigation and cache reuse");
    }
}
