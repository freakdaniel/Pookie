using System.Diagnostics;
using System.Net.NetworkInformation;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.App.Messages;
using Pookie.App.Playback;
using Pookie.App.Storage;
using Pookie.Logging;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class CanvasPresentation
{
    internal CanvasClient? CanvasClient;
    private NetworkAddressChangedEventHandler? canvasNetworkChanged;
    private readonly AnimationClock canvasFade = new(TimeSpan.FromMilliseconds(440), Easing.CubicBezier(.22, 0, .15, 1));

    internal double CanvasFrom { get; private set; }
    internal double CanvasTarget { get; private set; }
    internal double CanvasAmount { get; private set; }

    // Two owners (playing track and visible detail page), at most one native
    // decoder. A shared clip includes both the pending request and a cached miss.
    internal sealed class CanvasClip(long id) : IDisposable
    {
        internal long Id => id;
        internal CancellationTokenSource? Request = new();
        internal byte[]? Bytes;

        /// <inheritdoc/>
        public void Dispose()
        {
            if (Request is not { } request) return;
            Request = null;
            _ = CancelAsync(request);

            static async Task CancelAsync(CancellationTokenSource request)
            {
                using (request) await request.CancelAsync().ConfigureAwait(false);
            }
        }
    }

    internal CanvasClip? PlayerCanvas { get; private set; }
    internal CanvasClip? DecodingCanvas { get; private set; }

    internal CancellationTokenSource? CanvasPlayback { get; private set; }

    internal ChatVideoSession? CanvasSession { get; private set; }

    internal Action? WakeCanvas { get; private set; }

    internal Task CanvasCleanup { get; private set; } = Task.CompletedTask;
    internal long CanvasFrame;

    private bool CanvasPlaying => Ui.Runtime.Window.WindowState != WindowState.Minimized &&
        (Ui.PlayerControls.Expanded.IsOpen ? Ui.PlaybackState.IsPlaying.Value && !Ui.PlaybackState.Loading.Value :
            ShowTrackCanvas && (Ui.PlaybackState.CurrentTrack?.Id != TrackCanvas!.Id || Ui.PlaybackState.IsPlaying.Value && !Ui.PlaybackState.Loading.Value));

    internal void InitializeCanvas()
    {
        if (!Ui.Runtime.Demo) CanvasClient = new CanvasClient(Ui.Runtime.Http, Ui.Runtime.RegionalPlayback?.VideoSearch);
        canvasFade.TickCallback = t => SetCanvasAmount(CanvasFrom + (CanvasTarget - CanvasFrom) * t);
        canvasFade.CompletedCallback = () =>
        {
            SetCanvasAmount(CanvasTarget);
            if (CanvasTarget == 0) Ui.PlayerControls.Expanded.Backdrop.Canvas.ReleaseFrame();
        };
        Ui.PlaybackState.IsPlaying.Changed += RefreshCanvas;
        Ui.PlaybackState.Loading.Changed += RefreshCanvas;
    }

    internal void SubscribeCanvasNetwork()
    {
        if (canvasNetworkChanged != null) return;
        var dispatcher = Application.Current.Dispatcher!;
        canvasNetworkChanged = (_, _) =>
        {
            if (CanvasClient?.ResetRegion() != true) return;
            dispatcher.BeginInvoke(() =>
            {
                if (Ui.Runtime.IsDisposed) return;
                // A previous miss should not survive a change of network.
                if (TrackCanvas is { Request: null, Bytes: null }) ReleaseTrackCanvas();
                if (PlayerCanvas is { Request: null, Bytes: null }) PlayerCanvas = null;
                RefreshCanvas();
                if (Ui.Navigation.CurrentPage.Value == Page.Track) RefreshTrackCanvas();
            });
        };
        try { NetworkChange.NetworkAddressChanged += canvasNetworkChanged; }
        catch (Exception error) when (error is NetworkInformationException or PlatformNotSupportedException or System.Net.Sockets.SocketException)
        {
            canvasNetworkChanged = null;
        }
    }

    internal void UnsubscribeCanvasNetwork()
    {
        if (canvasNetworkChanged != null) NetworkChange.NetworkAddressChanged -= canvasNetworkChanged;
        canvasNetworkChanged = null;
    }

    internal void SetCanvasAmount(double amount)
    {
        CanvasAmount = amount;
        // The opaque Canvas texture can cover the bar only after its controls
        // disappear. The same boundary returns the strip to them on collapse.
        var reveal = (Ui.PlayerControls.Expanded.Reveal - ExpandedPlayerController.CompactControlsFadeEnd) / (1 - ExpandedPlayerController.CompactControlsFadeEnd);
        Ui.PlayerControls.Expanded.Backdrop.Canvas.SetAmount(amount * Math.Clamp(reveal, 0, 1));
    }

    private void FadeCanvas(double target)
    {
        canvasFade.Stop();
        CanvasFrom = CanvasAmount;
        CanvasTarget = target;
        if (CanvasFrom == target || Ui.PlayerControls.Expanded.Layout.ReduceMotion || !Ui.PlayerControls.Expanded.Host.IsVisible || Ui.Runtime.IsDisposed)
        {
            SetCanvasAmount(target);
            if (target == 0) Ui.PlayerControls.Expanded.Backdrop.Canvas.ReleaseFrame();
            return;
        }
        canvasFade.Duration = TimeSpan.FromMilliseconds(target == 1 ? 440 : 220);
        canvasFade.Start();
    }

    private static bool IsPublicCanvasTrack(SoundCloudTrack track) =>
        string.Equals(track.Sharing, "public", StringComparison.OrdinalIgnoreCase);

    internal void RefreshCanvas()
    {
        if (Ui.Runtime.IsDisposed || CanvasClient == null) return;
        if (PlayerCanvas != null && (Ui.PlaybackState.CurrentTrack?.Id != PlayerCanvas.Id || !IsPublicCanvasTrack(Ui.PlaybackState.CurrentTrack)))
            StopCanvas();
        if (Ui.PlaybackState.AudioReady && Ui.PlaybackState.CurrentTrack != null && Ui.PlaybackState.IsPlaying.Value && !Ui.PlaybackState.Loading.Value &&
            IsPublicCanvasTrack(Ui.PlaybackState.CurrentTrack) && PlayerCanvas == null)
            PlayerCanvas = TrackCanvas?.Id == Ui.PlaybackState.CurrentTrack.Id ? TrackCanvas : LoadCanvas(Ui.PlaybackState.CurrentTrack);
        RefreshCanvasPlayback();
    }

    private CanvasClip LoadCanvas(SoundCloudTrack track)
    {
        var clip = new CanvasClip(track.Id);
        _ = DownloadCanvasAsync(CanvasClient!, track, clip);
        return clip;
    }

    private async Task DownloadCanvasAsync(CanvasClient client, SoundCloudTrack track, CanvasClip clip)
    {
        var request = clip.Request!;
        var token = request.Token;
        try
        {
            // Publish the owner before even a synchronous cache hit can complete.
            await Task.Yield();
            var started = Stopwatch.GetTimestamp();
            var bytes = await Task.Run(() => client.FindAsync(TrackLyrics.Identify(track), token), token);
            AppLog.For("Pookie.Canvas").Debug("Поиск и загрузка видео: {ElapsedMs} мс, найдено {Found}",
                (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, bytes != null);
            if (Ui.Runtime.IsDisposed || token.IsCancellationRequested || clip != PlayerCanvas && clip != TrackCanvas) return;
            clip.Bytes = bytes;
            if (client.RegionUnavailable) SubscribeCanvasNetwork();
            RefreshCanvasPlayback(prewarm: clip == PlayerCanvas);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) return;
            AppLog.Failure("Pookie.Canvas", "Не удалось загрузить видео трека", error, Serilog.Events.LogEventLevel.Debug);
        }
        finally
        {
            if (clip.Request == request)
            {
                clip.Request = null;
                request.Dispose();
            }
        }
    }

    private void RefreshCanvasPlayback(bool prewarm = false)
    {
        if (Ui.Runtime.IsDisposed) return;
        var target = ShowTrackCanvas ? TrackCanvas : PlayerCanvas;
        if (DecodingCanvas != null && DecodingCanvas != target) StopCanvasPlayback();
        if (target?.Bytes is not { } bytes) return;
        if (CanvasPlayback != null)
        {
            WakeCanvas?.Invoke();
            return;
        }
        if (Ui.Runtime.Window.WindowState == WindowState.Minimized) return;
        var playOrPrepare = (Ui.PlayerControls.Expanded.IsOpen || prewarm) && Ui.PlaybackState.AudioReady && Ui.PlaybackState.IsPlaying.Value && !Ui.PlaybackState.Loading.Value;
        if (!ShowTrackCanvas && !playOrPrepare) return;
        DecodingCanvas = target;
        CanvasPlayback = new CancellationTokenSource();
        _ = StartCanvasAsync(bytes, CanvasPlayback.Token);
    }

    private async Task StartCanvasAsync(byte[] bytes, CancellationToken token)
    {
        try
        {
            // Do not start a second native decoder while the previous one is retiring.
            await CanvasCleanup.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            using var startup = new AsyncResourceStartup<ChatVideoSession>(
                () => ChatVideoSession.StartAsync(bytes, canvas: true), token);
            CanvasCleanup = startup.Completion;
            await startup.Ready;
            if (!startup.TryTake(out var session)) return;
            CanvasSession = session;
            CanvasFrame = 0;
            using var frame = new SemaphoreSlim(0, 1);
            // Only signal readiness. Playback changes and frames are consumed
            // serially so rapid pause/resume cannot reorder native commands.
            int pending = 0;
            void Signal() { if (Interlocked.Exchange(ref pending, 1) == 0) frame.Release(); }
            WakeCanvas = Signal;
            session.FrameReady += Signal;
            try
            {
                var running = true;
                var presented = false;
                while (!token.IsCancellationRequested)
                {
                    var play = CanvasPlaying;
                    if (running != play && (play || session.HasFrame))
                    {
                        running = play;
                        await session.SetPausedAsync(!running);
                        continue;
                    }
                    // CopyFrame is nonblocking. If the decoder was busy the
                    // next frame signal can still prepare the hidden texture.
                    if (ShowTrackCanvas && DecodingCanvas == TrackCanvas)
                    {
                        if (running && play || TrackCanvasLayer.Frame == 0)
                        {
                            if (TrackCanvasLayer.Update(session) is { } pixels) TrackCoverFlip.UpdateFrame(pixels);
                            Ui.GetTrackDetails().Glass?.SetLiveBackground(TrackCanvasLayer.Frame != 0);
                            Ui.GetTrackDetails().Waveform.OnArtwork = TrackCanvasLayer.Frame != 0;
                        }
                    }
                    else if (!running && !Ui.PlayerControls.Expanded.Host.IsVisible && CanvasFrame == 0)
                        Ui.PlayerControls.Expanded.Backdrop.Canvas.UpdateFrame(session, ref CanvasFrame, notify: false);
                    else if (running && play && Ui.PlayerControls.Expanded.IsOpen && DecodingCanvas == PlayerCanvas)
                    {
                        Ui.PlayerControls.Expanded.Backdrop.Canvas.UpdateFrame(session, ref CanvasFrame);
                        if (!presented && CanvasFrame != 0)
                        {
                            presented = true;
                            // During early expansion the existing reveal already
                            // fades in the video. A late arrival needs its own fade.
                            if (Ui.PlayerControls.Expanded.Reveal <= ExpandedPlayerController.CompactControlsFadeEnd)
                            {
                                canvasFade.Stop();
                                SetCanvasAmount(1);
                            }
                            else FadeCanvas(1);
                        }
                    }
                    if (!await frame.WaitAsync(running ? 5000 : Timeout.Infinite, token))
                        throw new InvalidDataException("Canvas decoder stalled.");
                    Interlocked.Exchange(ref pending, 0);
                }
            }
            finally { session.FrameReady -= Signal; }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) return;
            AppLog.Failure("Pookie.Canvas", "Не удалось показать видео трека", error, Serilog.Events.LogEventLevel.Debug);
            if (DecodingCanvas != null)
            {
                DecodingCanvas.Bytes = null;
                if (DecodingCanvas == TrackCanvas) ResetTrackCanvasFrame();
            }
            StopCanvasPlayback();
        }
    }

    internal void StopCanvas(bool reset = false)
    {
        if (PlayerCanvas != TrackCanvas) PlayerCanvas?.Dispose();
        PlayerCanvas = null;
        if (reset || !ShowTrackCanvas || DecodingCanvas != TrackCanvas) StopCanvasPlayback(reset);
    }

    internal void StopCanvasPlayback(bool reset = false)
    {
        CanvasPlayback?.Cancel();
        CanvasPlayback?.Dispose();
        CanvasPlayback = null;
        DecodingCanvas = null;
        WakeCanvas = null;
        CanvasFrame = 0;
        if (CanvasSession is { } session)
        {
            CanvasSession = null;
            CanvasCleanup = session.DisposeAsync().AsTask();
        }
        if (reset)
        {
            canvasFade.Stop();
            SetCanvasAmount(0);
            Ui.PlayerControls.Expanded.Backdrop.Canvas.ReleaseFrame();
        }
        else FadeCanvas(0);
    }
}
