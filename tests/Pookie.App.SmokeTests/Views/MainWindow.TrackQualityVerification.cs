using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyTrackQualityUiAsync(TrackPageFixtureBrowser browser)
    {
        await WaitForLikedLayoutAsync(() => trackDetails.Hd.IsVisible && !trackDetails.Hd.IsArrangeDirty &&
            trackDetails.MetadataLine.MetadataOpacity == 1 && !trackDetails.MetadataLine.IsMetadataRevealing);
        if (trackDetails.Author.FontSize != 14 || trackDetails.Meta.FontSize != trackDetails.Author.FontSize ||
            Math.Abs(trackDetails.Author.Bounds.Y - trackDetails.Meta.Bounds.Y) > .5)
            throw new InvalidOperationException("Track author, genre and age have different font sizes or baselines.");
        var separator = trackDetails.HdGroup.Children.OfType<TextBlock>().Single();
        if (separator.Text != "·" || separator.FontSize != trackDetails.Meta.FontSize ||
            !trackDetails.HdGroup.IsVisible || separator.Bounds.X < trackDetails.Meta.Bounds.Right || separator.Bounds.Right >= trackDetails.Hd.Bounds.X)
            throw new InvalidOperationException("HD is missing its aligned metadata separator.");
        var hint = TooltipHints.TextFor(trackDetails.Hd);
        if (hint == null || !hint.Contains("без потерь") || !hint.Contains("PCM 24 бит") || !hint.Contains("44,1 кГц") || !hint.Contains("стерео"))
            throw new InvalidOperationException("HD tooltip omitted original-upload metadata.");
        Window.Activate(); MoveActionPointer(trackDetails.Hd.Bounds.Center);
        await WaitForLikedLayoutAsync(() => tooltipLayer.IsOpen && tooltipLayer.Reveal > .99);
        CaptureUiPreview("track-hd-tooltip", tooltipLayer);
        MoveActionPointer(new(2, 2));
        await WaitForLikedLayoutAsync(() => !tooltipLayer.IsVisible);

        var original = trackDetails.State!;
        try
        {
            await VerifyTrackMetadataPublicationAsync(browser, original);
            foreach (var upload in new TrackUpload?[] { null, new("mp3", "mp3", 320000, 44100, 2), new("aac", "m4a", 256000, 44100, 2) })
            {
                trackDetails.State = original with { Upload = upload };
                trackDetails.RenderTrackDetailQuality();
                await WaitForLoginFrameAsync();
                if (trackDetails.Hd.IsVisible || trackDetails.HdGroup.IsVisible || TooltipHints.TextFor(trackDetails.Hd) != null)
                    throw new InvalidOperationException("Lossy or unknown upload was labeled lossless HD.");
            }
            trackDetails.State = original;
            trackDetails.RenderTrackDetailQuality();
            var author = trackDetails.Author.Text; var meta = trackDetails.Meta.Text;
            try
            {
                trackDetails.Author.Text = new string('W', 200);
                trackDetails.Meta.Text = "· " + new string('M', 200);
                await WaitForLoginFrameAsync();
                if (trackDetails.Hd.Bounds.Left < trackDetails.Meta.Bounds.Right - .5 ||
                    trackDetails.Hd.Bounds.Right > trackDetails.MetadataLine.Bounds.Right + .5 ||
                    trackDetails.Author.Bounds.Right > trackDetails.Meta.Bounds.Left)
                    throw new InvalidOperationException("Long metadata overlapped or clipped the HD icon.");
            }
            finally { trackDetails.Author.Text = author; trackDetails.Meta.Text = meta; }

            browser.DelayedQuality = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var pending = trackDetails.LoadTrackDetailMetadataAsync(original.Track.Id, navigationGeneration, lifetime.Token);
            trackDetails.State = original with { Track = original.Track with { Id = original.Track.Id + 1 }, Upload = null, MetadataLoading = true };
            trackDetails.RenderTrackDetailHeader();
            browser.DelayedQuality.SetResult(); await pending;
            if (trackDetails.State.Upload != null || trackDetails.Hd.IsVisible || trackDetails.MetadataLine.MetadataOpacity != 0 ||
                trackDetails.MetadataLine.IsMetadataRevealing || trackDetails.Author.Opacity != 1)
                throw new InvalidOperationException("Late original-upload metadata labeled another track HD.");
        }
        finally
        {
            browser.DelayedQuality = null; browser.DelayTrack = 0; browser.FailQuality = false;
            trackDetails.State = original; trackDetails.RenderTrackDetailHeader();
        }
        Console.WriteLine("TRACK_QUALITY_UI_OK: uniform 14px metadata, HD separator/tooltip, immediate author, synchronized metadata fade in either response order, no restart, quality failure fallback, unknown/lossy hidden, long-text ellipsis and stale response protection");
    }

    private async Task VerifyTrackMetadataPublicationAsync(TrackPageFixtureBrowser browser, TrackDetailState original)
    {
        var partialFrame = false;
        var authorHidden = false; var mismatchedOpacity = false; var restarted = false;
        var intermediateFrames = 0; var refreshDuringFade = true; var capturedFade = false;
        void AuditFrame()
        {
            if (!trackDetails.MetadataLine.IsVisible || !trackDetails.Author.IsVisible || trackDetails.Author.Opacity != 1) authorHidden = true;
            var opacity = trackDetails.MetadataLine.MetadataOpacity;
            if (opacity > 0 &&
                (trackDetails.State!.MetadataLoading || !trackDetails.HdGroup.IsVisible || !trackDetails.Hd.IsVisible)) partialFrame = true;
            if (opacity is > 0 and < 1)
            {
                intermediateFrames++;
                mismatchedOpacity |= trackDetails.HdGroup.Opacity != opacity;
                if (refreshDuringFade && opacity is > .15 and < .9)
                {
                    refreshDuringFade = false;
                    trackDetails.RenderTrackDetailHeader();
                    restarted |= trackDetails.MetadataLine.MetadataOpacity != opacity;
                }
                if (!capturedFade && opacity is > .15 and < .85)
                { capturedFade = true; CaptureUiPreview("track-metadata-fading"); }
            }
        }
        Window.FrameRendered += AuditFrame;
        try
        {
            foreach (var qualityLast in new[] { true, false })
            {
                browser.DelayedQuality = qualityLast ? new(TaskCreationOptions.RunContinuationsAsynchronously) : null;
                browser.DelayTrack = qualityLast ? 0 : original.Track.Id;
                intermediateFrames = 0; refreshDuringFade = true;
                trackDetails.State = original with { MetadataLoading = true, Upload = null };
                trackDetails.RenderTrackDetailHeader();
                var pending = trackDetails.LoadTrackDetailMetadataAsync(original.Track.Id, navigationGeneration, lifetime.Token);
                await WaitForLoginFrameAsync();
                if (pending.IsCompleted || !trackDetails.State.MetadataLoading || !trackDetails.MetadataLine.IsVisible ||
                    trackDetails.Author.Opacity != 1 || trackDetails.MetadataLine.MetadataOpacity != 0 || trackDetails.Hd.IsVisible)
                    throw new InvalidOperationException("Loading hid the known author or exposed incomplete metadata.");
                CaptureUiPreview("track-metadata-author-only");
                if (qualityLast) browser.DelayedQuality!.SetResult(); else browser.Delayed.SetResult(original.Track);
                await pending; await WaitForLoginFrameAsync();
                await WaitForLikedLayoutAsync(() => trackDetails.MetadataLine.MetadataOpacity == 1 && !trackDetails.MetadataLine.IsMetadataRevealing);
                if (!trackDetails.MetadataLine.IsVisible || !trackDetails.HdGroup.IsVisible || !trackDetails.Hd.IsVisible || trackDetails.State.MetadataLoading ||
                    partialFrame || authorHidden || mismatchedOpacity || restarted || intermediateFrames < 2 || refreshDuringFade)
                    throw new InvalidOperationException("The first visible metadata frame omitted the HD separator/icon.");
            }
        }
        finally { Window.FrameRendered -= AuditFrame; browser.DelayedQuality = null; browser.DelayTrack = 0; }

        browser.FailQuality = true;
        try
        {
            trackDetails.State = original with { MetadataLoading = true, Upload = null };
            trackDetails.RenderTrackDetailHeader();
            await trackDetails.LoadTrackDetailMetadataAsync(original.Track.Id, navigationGeneration, lifetime.Token);
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => trackDetails.MetadataLine.MetadataOpacity == 1);
            if (!trackDetails.MetadataLine.IsVisible || trackDetails.State.MetadataLoading || trackDetails.HdGroup.IsVisible)
                throw new InvalidOperationException("A failed quality request hid metadata or left an orphaned separator.");
        }
        finally
        {
            browser.FailQuality = false;
            trackDetails.State = original; trackDetails.RenderTrackDetailHeader();
        }
    }
}
