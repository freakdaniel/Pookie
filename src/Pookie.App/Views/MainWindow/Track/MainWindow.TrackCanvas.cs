using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly TrackCanvasLayer trackCanvasLayer = new();
    private TrackCoverFlip trackCoverFlip = null!;
    private CanvasClip? trackCanvas;
    private bool trackCanvasVisible;
    private bool ShowTrackCanvas => !fullPlayer.IsOpen && trackCanvasVisible && trackCanvas?.Bytes != null;

    private void ObserveTrackCanvasViewport()
    {
        var visible = workspace.IsVisible && !fullPlayer.IsOpen && Window.WindowState != WindowState.Minimized &&
            trackDetails.Backdrop.Bounds.IntersectsWith(trackDetails.Scroll.Bounds.Intersect(shellScroll.Bounds));
        if (visible == trackCanvasVisible) return;
        trackCanvasVisible = visible;
        RefreshTrackCanvas();
    }

    private void RefreshTrackCanvas()
    {
        // A sparse list entry may not contain the artist's Track Art yet.
        // Wait for page metadata, and never replace a declared (even slow) image.
        if (disposed || canvasClient == null || page.Value != Page.Track ||
            trackDetails.State is not { MetadataLoading: false, Track: var track } ||
            !string.IsNullOrWhiteSpace(track.TrackArtUrl) || !IsPublicCanvasTrack(track) || fullPlayer.Layout.ReduceMotion)
        {
            ReleaseTrackCanvas();
            return;
        }
        if (trackCanvas?.Id != track.Id) ReleaseTrackCanvas();
        if (trackCanvasVisible && trackCanvas == null)
            trackCanvas = playerCanvas?.Id == track.Id ? playerCanvas : LoadCanvas(track);
        RefreshCanvasPlayback();
    }

    private void ClearTrackCanvas()
    {
        trackCanvasVisible = false;
        ReleaseTrackCanvas();
    }

    private void ReleaseTrackCanvas()
    {
        if (trackCanvas == null) return;
        var previous = trackCanvas;
        trackCanvas = null;
        ResetTrackCanvasFrame();
        if (previous != playerCanvas) previous.Cancel();
        RefreshCanvasPlayback();
    }

    private void ResetTrackCanvasFrame()
    {
        trackCoverFlip.Reset();
        trackCanvasLayer.Reset();
        trackDetails.Waveform.OnArtwork = false;
        trackDetails.Glass?.SetLiveBackground(false);
    }
}
