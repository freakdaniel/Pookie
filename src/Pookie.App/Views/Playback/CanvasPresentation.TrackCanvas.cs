using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class CanvasPresentation
{
    internal readonly TrackCanvasLayer TrackCanvasLayer = new();
    internal TrackCoverFlip TrackCoverFlip = null!;

    internal CanvasClip? TrackCanvas { get; private set; }

    internal bool TrackCanvasVisible { get; private set; }

    private bool ShowTrackCanvas => !Ui.PlayerControls.Expanded.IsOpen && TrackCanvasVisible && TrackCanvas?.Bytes != null;

    internal void ObserveTrackCanvasViewport()
    {
        var visible = Ui.Identity.Workspace.IsVisible && !Ui.PlayerControls.Expanded.IsOpen && Ui.Runtime.Window.WindowState != WindowState.Minimized &&
            Ui.GetTrackDetails().Backdrop.Bounds.IntersectsWith(Ui.GetTrackDetails().Scroll.Bounds.Intersect(Ui.ShellControls.ShellScroll.Bounds));
        if (visible == TrackCanvasVisible) return;
        TrackCanvasVisible = visible;
        RefreshTrackCanvas();
    }

    internal void RefreshTrackCanvas()
    {
        // A sparse list entry may not contain the artist's Track Art yet.
        // Wait for page metadata, and never replace a declared (even slow) image.
        if (Ui.Runtime.IsDisposed || CanvasClient == null || Ui.Navigation.CurrentPage.Value != Page.Track ||
            Ui.GetTrackDetails().State is not { MetadataLoading: false, Track: var track } ||
            !string.IsNullOrWhiteSpace(track.TrackArtUrl) || !IsPublicCanvasTrack(track) || Ui.PlayerControls.Expanded.Layout.ReduceMotion)
        {
            ReleaseTrackCanvas();
            return;
        }
        if (TrackCanvas?.Id != track.Id) ReleaseTrackCanvas();
        if (TrackCanvasVisible && TrackCanvas == null)
            TrackCanvas = PlayerCanvas?.Id == track.Id ? PlayerCanvas : LoadCanvas(track);
        RefreshCanvasPlayback();
    }

    internal void ClearTrackCanvas()
    {
        TrackCanvasVisible = false;
        ReleaseTrackCanvas();
    }

    private void ReleaseTrackCanvas()
    {
        if (TrackCanvas == null) return;
        var previous = TrackCanvas;
        TrackCanvas = null;
        ResetTrackCanvasFrame();
        if (previous != PlayerCanvas) previous.Dispose();
        RefreshCanvasPlayback();
    }

    private void ResetTrackCanvasFrame()
    {
        TrackCoverFlip.Reset();
        TrackCanvasLayer.Reset();
        Ui.GetTrackDetails().Waveform.OnArtwork = false;
        Ui.GetTrackDetails().Glass?.SetLiveBackground(false);
    }
}
