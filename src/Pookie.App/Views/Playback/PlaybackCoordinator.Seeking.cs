using Aprillz.MewUI;
using Pookie.Audio;

namespace Pookie.App;

internal sealed partial class PlaybackCoordinator
{
    internal DispatcherTimer SeekTimer { get; private set; } = null!;

    internal bool SeekDragging { get; private set; }

    internal bool Seeking { get; private set; }

    internal double? PendingSeek { get; private set; }

    private CancellationTokenSource? seekRequest;

    internal void BeginSeekDrag()
    {
        if (!Ui.PlaybackState.AudioReady || Ui.PlaybackState.CurrentTrack == null) return;
        Ui.PlayerControls.Timeline.Stop();
        SeekDragging = true;
        SeekTimer.Stop();
    }

    internal void QueueSeek(double position)
    {
        if (Ui.PlayerControls.Timeline.Updating || !Ui.PlaybackState.AudioReady || Ui.PlaybackState.CurrentTrack == null || !double.IsFinite(position)) return;
        Ui.PlayerControls.Timeline.Stop();
        PendingSeek = Math.Clamp(position, 0, Ui.PlayerControls.Progress.Maximum);
        Ui.PlayerControls.CurrentTime.Value = TrackText.FormatTime(PendingSeek.Value);
        // A scrub updates the timeline without refreshing track actions or collection cards.
        Ui.RefreshPlaybackPosition(PendingSeek.Value);
        Ui.PlayerControls.Lyrics.Tick(PendingSeek.Value);
        if (!SeekDragging)
        {
            SeekTimer.Stop();
            SeekTimer.Start();
        }
    }

    internal void EndSeekDrag()
    {
        if (!SeekDragging) return;
        SeekDragging = false;
        FlushSeek();
    }

    internal void FlushSeek()
    {
        SeekTimer.Stop();
        if (SeekDragging || Seeking || PendingSeek is not { } target || Ui.PlaybackState.AudioPlayer == null || Ui.Runtime.IsDisposed) return;
        PendingSeek = null;
        Seeking = true;
        var request = CancellationTokenSource.CreateLinkedTokenSource(Ui.Runtime.Lifetime.Token);
        seekRequest = request;
        var audio = Ui.PlaybackState.AudioPlayer;
        Ui.Runtime.Run(async () =>
        {
            try { await audio.SeekAsync(target, request.Token); }
            catch (AudioDecodeException error)
            {
                if (seekRequest == request && !SeekDragging && PendingSeek == null)
                    await ContinueAfterAudioFailureAsync(error);
            }
            finally
            {
                if (seekRequest == request)
                {
                    seekRequest = null;
                    Seeking = false;
                    // If input changed while audio was opening, keep only its latest value.
                    if (!SeekDragging && PendingSeek != null) FlushSeek();
                }
                request.Dispose();
            }
        });
    }

    internal void CancelSeek()
    {
        Ui.PlayerControls.Timeline.Stop();
        SeekTimer.Stop();
        PendingSeek = null;
        SeekDragging = false;
        Seeking = false;
        var request = seekRequest;
        seekRequest = null;
        request?.Cancel();
    }
}
