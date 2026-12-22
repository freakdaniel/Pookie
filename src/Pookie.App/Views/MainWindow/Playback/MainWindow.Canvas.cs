using System.Diagnostics;
using System.Net.NetworkInformation;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.App.Playback;
using Pookie.App.Storage;
using Pookie.Logging;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private CanvasClient? canvasClient;
    private NetworkAddressChangedEventHandler? canvasNetworkChanged;
    private readonly AnimationClock canvasFade = new(TimeSpan.FromMilliseconds(440), Easing.CubicBezier(.22, 0, .15, 1));
    private double canvasFrom, canvasTarget, canvasAmount;
    // Two owners (playing track and visible detail page), at most one native
    // decoder. A shared clip includes both the pending request and a cached miss.
    private sealed class CanvasClip(long id)
    {
        internal long Id => id;
        internal CancellationTokenSource? Request = new();
        internal byte[]? Bytes;

        internal void Cancel()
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

    private CanvasClip? playerCanvas, decodingCanvas;
    private CancellationTokenSource? canvasPlayback;
    private ChatVideoSession? canvasSession;
    private Action? wakeCanvas;
    private Task canvasCleanup = Task.CompletedTask;
    private long canvasFrame;
    private bool CanvasPlaying => Window.WindowState != WindowState.Minimized &&
        (fullPlayer.IsOpen ? isPlaying.Value && !playbackLoading.Value :
            ShowTrackCanvas && (current?.Id != trackCanvas!.Id || isPlaying.Value && !playbackLoading.Value));

    private void InitializeCanvas()
    {
        if (!demo) canvasClient = new CanvasClient(http, regionalPlayback?.VideoSearch);
        canvasFade.TickCallback = t => SetCanvasAmount(canvasFrom + (canvasTarget - canvasFrom) * t);
        canvasFade.CompletedCallback = () =>
        {
            SetCanvasAmount(canvasTarget);
            if (canvasTarget == 0) fullPlayer.Backdrop.Canvas.ReleaseFrame();
        };
        isPlaying.Changed += RefreshCanvas;
        playbackLoading.Changed += RefreshCanvas;
    }

    private void SubscribeCanvasNetwork()
    {
        if (canvasNetworkChanged != null) return;
        var dispatcher = Application.Current.Dispatcher!;
        canvasNetworkChanged = (_, _) =>
        {
            if (canvasClient?.ResetRegion() != true) return;
            dispatcher.BeginInvoke(() =>
            {
                if (disposed) return;
                // A previous miss should not survive a change of network.
                if (trackCanvas is { Request: null, Bytes: null }) ReleaseTrackCanvas();
                if (playerCanvas is { Request: null, Bytes: null }) playerCanvas = null;
                RefreshCanvas();
                if (page.Value == Page.Track) RefreshTrackCanvas();
            });
        };
        try { NetworkChange.NetworkAddressChanged += canvasNetworkChanged; }
        catch (Exception error) when (error is NetworkInformationException or PlatformNotSupportedException or System.Net.Sockets.SocketException)
        {
            canvasNetworkChanged = null;
        }
    }

    private void UnsubscribeCanvasNetwork()
    {
        if (canvasNetworkChanged != null) NetworkChange.NetworkAddressChanged -= canvasNetworkChanged;
        canvasNetworkChanged = null;
    }

    private void SetCanvasAmount(double amount)
    {
        canvasAmount = amount;
        // The opaque Canvas texture can cover the bar only after its controls
        // disappear. The same boundary returns the strip to them on collapse.
        var reveal = (fullPlayer.Reveal - ExpandedPlayerController.CompactControlsFadeEnd) / (1 - ExpandedPlayerController.CompactControlsFadeEnd);
        fullPlayer.Backdrop.Canvas.SetAmount(amount * Math.Clamp(reveal, 0, 1));
    }

    private void FadeCanvas(double target)
    {
        canvasFade.Stop();
        canvasFrom = canvasAmount;
        canvasTarget = target;
        if (canvasFrom == target || fullPlayer.Layout.ReduceMotion || !fullPlayer.Host.IsVisible || disposed)
        {
            SetCanvasAmount(target);
            if (target == 0) fullPlayer.Backdrop.Canvas.ReleaseFrame();
            return;
        }
        canvasFade.Duration = TimeSpan.FromMilliseconds(target == 1 ? 440 : 220);
        canvasFade.Start();
    }

    private static bool IsPublicCanvasTrack(SoundCloudTrack track) =>
        string.Equals(track.Sharing, "public", StringComparison.OrdinalIgnoreCase);

    private void RefreshCanvas()
    {
        if (disposed || canvasClient == null) return;
        if (playerCanvas != null && (current?.Id != playerCanvas.Id || !IsPublicCanvasTrack(current)))
            StopCanvas();
        if (audioReady && current != null && isPlaying.Value && !playbackLoading.Value &&
            IsPublicCanvasTrack(current) && playerCanvas == null)
            playerCanvas = trackCanvas?.Id == current.Id ? trackCanvas : LoadCanvas(current);
        RefreshCanvasPlayback();
    }

    private CanvasClip LoadCanvas(SoundCloudTrack track)
    {
        var clip = new CanvasClip(track.Id);
        _ = DownloadCanvasAsync(canvasClient!, track, clip);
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
            if (disposed || token.IsCancellationRequested || clip != playerCanvas && clip != trackCanvas) return;
            clip.Bytes = bytes;
            if (client.RegionUnavailable) SubscribeCanvasNetwork();
            RefreshCanvasPlayback(prewarm: clip == playerCanvas);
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
        if (disposed) return;
        var target = ShowTrackCanvas ? trackCanvas : playerCanvas;
        if (decodingCanvas != null && decodingCanvas != target) StopCanvasPlayback();
        if (target?.Bytes is not { } bytes) return;
        if (canvasPlayback != null)
        {
            wakeCanvas?.Invoke();
            return;
        }
        if (Window.WindowState == WindowState.Minimized) return;
        var playOrPrepare = (fullPlayer.IsOpen || prewarm) && audioReady && isPlaying.Value && !playbackLoading.Value;
        if (!ShowTrackCanvas && !playOrPrepare) return;
        decodingCanvas = target;
        canvasPlayback = new CancellationTokenSource();
        _ = StartCanvasAsync(bytes, canvasPlayback.Token);
    }

    private async Task StartCanvasAsync(byte[] bytes, CancellationToken token)
    {
        try
        {
            // Do not start a second native decoder while the previous one is retiring.
            await canvasCleanup.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            using var startup = new AsyncResourceStartup<ChatVideoSession>(
                () => ChatVideoSession.StartAsync(bytes, canvas: true), token);
            canvasCleanup = startup.Completion;
            await startup.Ready;
            if (!startup.TryTake(out var session)) return;
            canvasSession = session;
            canvasFrame = 0;
            using var frame = new SemaphoreSlim(0, 1);
            // Only signal readiness. Playback changes and frames are consumed
            // serially so rapid pause/resume cannot reorder native commands.
            int pending = 0;
            void Signal() { if (Interlocked.Exchange(ref pending, 1) == 0) frame.Release(); }
            wakeCanvas = Signal;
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
                    if (ShowTrackCanvas && decodingCanvas == trackCanvas)
                    {
                        if (running && play || trackCanvasLayer.Frame == 0)
                        {
                            if (trackCanvasLayer.Update(session) is { } pixels) trackCoverFlip.UpdateFrame(pixels);
                            trackDetails.Glass?.SetLiveBackground(trackCanvasLayer.Frame != 0);
                            trackDetails.Waveform.OnArtwork = trackCanvasLayer.Frame != 0;
                        }
                    }
                    else if (!running && !fullPlayer.Host.IsVisible && canvasFrame == 0)
                        fullPlayer.Backdrop.Canvas.UpdateFrame(session, ref canvasFrame, notify: false);
                    else if (running && play && fullPlayer.IsOpen && decodingCanvas == playerCanvas)
                    {
                        fullPlayer.Backdrop.Canvas.UpdateFrame(session, ref canvasFrame);
                        if (!presented && canvasFrame != 0)
                        {
                            presented = true;
                            // During early expansion the existing reveal already
                            // fades in the video. A late arrival needs its own fade.
                            if (fullPlayer.Reveal <= ExpandedPlayerController.CompactControlsFadeEnd)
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
            if (decodingCanvas != null)
            {
                decodingCanvas.Bytes = null;
                if (decodingCanvas == trackCanvas) ResetTrackCanvasFrame();
            }
            StopCanvasPlayback();
        }
    }

    private void StopCanvas(bool reset = false)
    {
        if (playerCanvas != trackCanvas) playerCanvas?.Cancel();
        playerCanvas = null;
        if (reset || !ShowTrackCanvas || decodingCanvas != trackCanvas) StopCanvasPlayback(reset);
    }

    private void StopCanvasPlayback(bool reset = false)
    {
        canvasPlayback?.Cancel();
        canvasPlayback?.Dispose();
        canvasPlayback = null;
        decodingCanvas = null;
        wakeCanvas = null;
        canvasFrame = 0;
        if (canvasSession is { } session)
        {
            canvasSession = null;
            canvasCleanup = session.DisposeAsync().AsTask();
        }
        if (reset)
        {
            canvasFade.Stop();
            SetCanvasAmount(0);
            fullPlayer.Backdrop.Canvas.ReleaseFrame();
        }
        else FadeCanvas(0);
    }
}
