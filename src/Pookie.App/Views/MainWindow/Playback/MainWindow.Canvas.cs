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
    private CancellationTokenSource? canvasDownload, canvasPlayback;
    private ChatVideoSession? canvasSession;
    private Action? wakeCanvas;
    private Task canvasCleanup = Task.CompletedTask;
    private byte[]? canvasBytes;
    private long? canvasCachedTrack;
    private long canvasFrame;
    private bool CanvasPlaying => expandedOpen && isPlaying.Value && !playbackLoading.Value && Window.WindowState != WindowState.Minimized;

    private void InitializeCanvas()
    {
        if (!demo) canvasClient = new CanvasClient(http, regionalPlayback?.VideoSearch);
        canvasFade.TickCallback = t => SetCanvasAmount(canvasFrom + (canvasTarget - canvasFrom) * t);
        canvasFade.CompletedCallback = () =>
        {
            SetCanvasAmount(canvasTarget);
            if (canvasTarget == 0) expandedBackdrop.Canvas.ReleaseFrame();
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
                if (disposed || canvasCachedTrack == null || current?.Id != canvasCachedTrack ||
                    canvasBytes != null || canvasSession != null) return;
                // A previous miss should not survive a change of network.
                StopCanvas(reset: true);
                RefreshCanvas();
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
        var reveal = (expandedReveal - CompactControlsFadeEnd) / (1 - CompactControlsFadeEnd);
        expandedBackdrop.Canvas.SetAmount(amount * Math.Clamp(reveal, 0, 1));
    }

    private void FadeCanvas(double target)
    {
        canvasFade.Stop();
        canvasFrom = canvasAmount;
        canvasTarget = target;
        if (canvasFrom == target || expandedLayout.ReduceMotion || !expandedHost.IsVisible || disposed)
        {
            SetCanvasAmount(target);
            if (target == 0) expandedBackdrop.Canvas.ReleaseFrame();
            return;
        }
        canvasFade.Duration = TimeSpan.FromMilliseconds(target == 1 ? 440 : 220);
        canvasFade.Start();
    }

    private void RefreshCanvas()
    {
        if (disposed || canvasClient == null || !audioReady || current == null) return;
        if (canvasSession != null)
        {
            wakeCanvas?.Invoke();
            return;
        }
        if (!isPlaying.Value || playbackLoading.Value ||
            !string.Equals(current.Sharing, "public", StringComparison.OrdinalIgnoreCase)) return;

        // The download belongs to the playing track, not to the expanded view.
        // A completed miss also stays cached until the selection changes.
        if (canvasCachedTrack != current.Id)
        {
            if (canvasDownload == null)
            {
                canvasDownload = new CancellationTokenSource();
                _ = DownloadCanvasAsync(canvasClient, current, canvasDownload);
            }
            return;
        }
        if (CanvasPlaying && canvasBytes != null) StartCanvas(canvasBytes);
    }

    private void StartCanvas(byte[] bytes)
    {
        if (canvasPlayback != null) return;
        canvasPlayback = new CancellationTokenSource();
        _ = StartCanvasAsync(bytes, canvasPlayback.Token);
    }

    private async Task DownloadCanvasAsync(CanvasClient client, SoundCloudTrack track, CancellationTokenSource request)
    {
        var token = request.Token;
        try
        {
            var bytes = await Task.Run(() => client.FindAsync(IdentifyLyrics(track), token), token);
            // Compare the request itself as well as the ID for rapid A -> B -> A.
            if (disposed || canvasDownload != request || current?.Id != track.Id ||
                !string.Equals(current.Sharing, "public", StringComparison.OrdinalIgnoreCase)) return;
            canvasCachedTrack = track.Id;
            canvasBytes = bytes;
            if (client.RegionUnavailable) SubscribeCanvasNetwork();
            if (bytes != null && isPlaying.Value && audioReady && Window.WindowState != WindowState.Minimized)
                StartCanvas(bytes);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (canvasDownload != request) return;
            AppLog.Failure("Pookie.Canvas", "Не удалось загрузить видео трека", error, Serilog.Events.LogEventLevel.Debug);
        }
        finally
        {
            if (canvasDownload == request)
            {
                canvasDownload = null;
                request.Dispose();
            }
        }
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
                    if (!running && !expandedHost.IsVisible && canvasFrame == 0)
                        expandedBackdrop.Canvas.UpdateFrame(session, ref canvasFrame, notify: false);
                    else if (running && play)
                    {
                        expandedBackdrop.Canvas.UpdateFrame(session, ref canvasFrame);
                        if (!presented && canvasFrame != 0)
                        {
                            presented = true;
                            // During early expansion the existing reveal already
                            // fades in the video. A late arrival needs its own fade.
                            if (expandedReveal <= CompactControlsFadeEnd)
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
            StopCanvasPlayback();
        }
    }

    private void StopCanvas(bool reset = false)
    {
        if (canvasDownload is { } download)
        {
            canvasDownload = null;
            _ = CancelDownloadAsync(download);
        }
        canvasCachedTrack = null;
        canvasBytes = null;
        StopCanvasPlayback(reset);

        // HTTP cancellation can close several proxy connections. Do not run
        // their callbacks on the thread handling the Next button.
        static async Task CancelDownloadAsync(CancellationTokenSource download)
        {
            using (download) await download.CancelAsync().ConfigureAwait(false);
        }
    }

    private void StopCanvasPlayback(bool reset = false)
    {
        canvasPlayback?.Cancel();
        canvasPlayback?.Dispose();
        canvasPlayback = null;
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
            expandedBackdrop.Canvas.ReleaseFrame();
        }
        else FadeCanvas(0);
    }
}
