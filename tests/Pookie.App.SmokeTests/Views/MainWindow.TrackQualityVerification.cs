using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyTrackQualityUiAsync(TrackPageFixtureBrowser browser)
    {
        await WaitForLikedLayoutAsync(() => _track.Details.Hd.IsVisible && !_track.Details.Hd.IsArrangeDirty &&
            _track.Details.MetadataLine.MetadataOpacity == 1 && !_track.Details.MetadataLine.IsMetadataRevealing);
        if (_track.Details.Author.FontSize != 14 || _track.Details.Meta.FontSize != _track.Details.Author.FontSize ||
            Math.Abs(_track.Details.Author.Bounds.Y - _track.Details.Meta.Bounds.Y) > .5)
            throw new InvalidOperationException("Track author, genre and age have different font sizes or baselines.");
        var separator = _track.Details.HdGroup.Children.OfType<TextBlock>().Single();
        if (separator.Text != "·" || separator.FontSize != _track.Details.Meta.FontSize ||
            !_track.Details.HdGroup.IsVisible || separator.Bounds.X < _track.Details.Meta.Bounds.Right || separator.Bounds.Right >= _track.Details.Hd.Bounds.X)
            throw new InvalidOperationException("HD is missing its aligned metadata separator.");
        var hint = TooltipHints.TextFor(_track.Details.Hd);
        if (hint == null || !hint.Contains("без потерь") || !hint.Contains("PCM 24 бит") || !hint.Contains("44,1 кГц") || !hint.Contains("стерео"))
            throw new InvalidOperationException("HD tooltip omitted original-upload metadata.");
        Window.Activate(); MoveActionPointer(_track.Details.Hd.Bounds.Center);
        await WaitForLikedLayoutAsync(() => _shellControls.TooltipLayer.IsOpen && _shellControls.TooltipLayer.Reveal > .99);
        CaptureUiPreview("track-hd-tooltip", _shellControls.TooltipLayer);
        MoveActionPointer(new(2, 2));
        await WaitForLikedLayoutAsync(() => !_shellControls.TooltipLayer.IsVisible);

        var original = _track.Details.State!;
        try
        {
            await VerifyTrackMetadataPublicationAsync(browser, original);
            foreach (var upload in new TrackUpload?[] { null, new("mp3", "mp3", 320000, 44100, 2), new("aac", "m4a", 256000, 44100, 2) })
            {
                _track.Details.State = original with { Upload = upload };
                _track.Details.RenderTrackDetailQuality();
                await WaitForLoginFrameAsync();
                if (_track.Details.Hd.IsVisible || _track.Details.HdGroup.IsVisible || TooltipHints.TextFor(_track.Details.Hd) != null)
                    throw new InvalidOperationException("Lossy or unknown upload was labeled lossless HD.");
            }
            _track.Details.State = original;
            _track.Details.RenderTrackDetailQuality();
            var author = _track.Details.Author.Text; var meta = _track.Details.Meta.Text;
            try
            {
                _track.Details.Author.Text = new string('W', 200);
                _track.Details.Meta.Text = "· " + new string('M', 200);
                await WaitForLoginFrameAsync();
                if (_track.Details.Hd.Bounds.Left < _track.Details.Meta.Bounds.Right - .5 ||
                    _track.Details.Hd.Bounds.Right > _track.Details.MetadataLine.Bounds.Right + .5 ||
                    _track.Details.Author.Bounds.Right > _track.Details.Meta.Bounds.Left)
                    throw new InvalidOperationException("Long metadata overlapped or clipped the HD icon.");
            }
            finally { _track.Details.Author.Text = author; _track.Details.Meta.Text = meta; }

            browser.DelayedQuality = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var pending = _track.Details.LoadTrackDetailMetadataAsync(original.Track.Id, _navigation.NavigationGeneration, _runtime.Lifetime.Token);
            _track.Details.State = original with { Track = original.Track with { Id = original.Track.Id + 1 }, Upload = null, MetadataLoading = true };
            _track.Details.RenderTrackDetailHeader();
            browser.DelayedQuality.SetResult(); await pending;
            if (_track.Details.State.Upload != null || _track.Details.Hd.IsVisible || _track.Details.MetadataLine.MetadataOpacity != 0 ||
                _track.Details.MetadataLine.IsMetadataRevealing || _track.Details.Author.Opacity != 1)
                throw new InvalidOperationException("Late original-upload metadata labeled another track HD.");
        }
        finally
        {
            browser.DelayedQuality = null; browser.DelayTrack = 0; browser.FailQuality = false;
            _track.Details.State = original; _track.Details.RenderTrackDetailHeader();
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
            if (!_track.Details.MetadataLine.IsVisible || !_track.Details.Author.IsVisible || _track.Details.Author.Opacity != 1) authorHidden = true;
            var opacity = _track.Details.MetadataLine.MetadataOpacity;
            if (opacity > 0 &&
                (_track.Details.State!.MetadataLoading || !_track.Details.HdGroup.IsVisible || !_track.Details.Hd.IsVisible)) partialFrame = true;
            if (opacity is > 0 and < 1)
            {
                intermediateFrames++;
                mismatchedOpacity |= _track.Details.HdGroup.Opacity != opacity;
                if (refreshDuringFade && opacity is > .15 and < .9)
                {
                    refreshDuringFade = false;
                    _track.Details.RenderTrackDetailHeader();
                    restarted |= _track.Details.MetadataLine.MetadataOpacity != opacity;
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
                _track.Details.State = original with { MetadataLoading = true, Upload = null };
                _track.Details.RenderTrackDetailHeader();
                var pending = _track.Details.LoadTrackDetailMetadataAsync(original.Track.Id, _navigation.NavigationGeneration, _runtime.Lifetime.Token);
                await WaitForLoginFrameAsync();
                if (pending.IsCompleted || !_track.Details.State.MetadataLoading || !_track.Details.MetadataLine.IsVisible ||
                    _track.Details.Author.Opacity != 1 || _track.Details.MetadataLine.MetadataOpacity != 0 || _track.Details.Hd.IsVisible)
                    throw new InvalidOperationException("Loading hid the known author or exposed incomplete metadata.");
                CaptureUiPreview("track-metadata-author-only");
                if (qualityLast) browser.DelayedQuality!.SetResult(); else browser.Delayed.SetResult(original.Track);
                await pending; await WaitForLoginFrameAsync();
                await WaitForLikedLayoutAsync(() => _track.Details.MetadataLine.MetadataOpacity == 1 && !_track.Details.MetadataLine.IsMetadataRevealing);
                if (!_track.Details.MetadataLine.IsVisible || !_track.Details.HdGroup.IsVisible || !_track.Details.Hd.IsVisible || _track.Details.State.MetadataLoading ||
                    partialFrame || authorHidden || mismatchedOpacity || restarted || intermediateFrames < 2 || refreshDuringFade)
                    throw new InvalidOperationException("The first visible metadata frame omitted the HD separator/icon.");
            }
        }
        finally { Window.FrameRendered -= AuditFrame; browser.DelayedQuality = null; browser.DelayTrack = 0; }

        browser.FailQuality = true;
        try
        {
            _track.Details.State = original with { MetadataLoading = true, Upload = null };
            _track.Details.RenderTrackDetailHeader();
            await _track.Details.LoadTrackDetailMetadataAsync(original.Track.Id, _navigation.NavigationGeneration, _runtime.Lifetime.Token);
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => _track.Details.MetadataLine.MetadataOpacity == 1);
            if (!_track.Details.MetadataLine.IsVisible || _track.Details.State.MetadataLoading || _track.Details.HdGroup.IsVisible)
                throw new InvalidOperationException("A failed quality request hid metadata or left an orphaned separator.");
        }
        finally
        {
            browser.FailQuality = false;
            _track.Details.State = original; _track.Details.RenderTrackDetailHeader();
        }
    }
}
