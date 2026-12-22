using Aprillz.MewUI.Animation;

namespace Pookie.App;

internal sealed partial class PlaybackCoordinator
{
    internal readonly AnimationClock VideoMusicFade = new(TimeSpan.FromMilliseconds(300), Easing.CubicBezier(.4, 0, .2, 1));

    internal TaskCompletionSource? VideoMusicFadeCompletion { get; private set; }

    internal double VideoMusicGain = 1;
    internal long? VideoMusicGeneration;

    internal bool VideoMusicPaused;

    // Keep the user's volume separate from the temporary viewer gain.
    internal void ApplyMusicVolume() => Ui.PlaybackState.AudioPlayer?.Volume(Ui.PlayerControls.Volume.Value * VideoMusicGain);

    private Task FadeVideoMusic(double target, Action? completed = null)
    {
        VideoMusicFade.Stop(); VideoMusicFadeCompletion?.TrySetResult();
        var completion = VideoMusicFadeCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var from = VideoMusicGain;
        void Finish()
        {
            VideoMusicGain = target; Ui.Runtime.RunSync(ApplyMusicVolume);
            if (completed != null) Ui.Runtime.RunSync(completed);
            completion.TrySetResult();
        }
        if (Math.Abs(from - target) < .001) { Finish(); return completion.Task; }
        VideoMusicFade.TickCallback = t => { VideoMusicGain = from + (target - from) * t; Ui.Runtime.RunSync(ApplyMusicVolume); };
        VideoMusicFade.CompletedCallback = Finish;
        VideoMusicFade.Start();
        return completion.Task;
    }

    internal Task SuspendMusicForChatVideo()
    {
        if (Ui.PlaybackState.IsPlaying.Value && (Ui.PlaybackState.AudioReady || Ui.PlaybackState.AudioPreparing)) VideoMusicGeneration = Ui.PlaybackState.PlayGeneration;
        return FadeVideoMusic(0, () =>
        {
            if (!Ui.Runtime.IsDisposed && (Ui.ViewerOpen() || Ui.VoiceActive()) && VideoMusicGeneration == Ui.PlaybackState.PlayGeneration && !Ui.PlaybackState.Paused)
            { VideoMusicPaused = true; SetPlaybackPaused(true); }
        });
    }

    internal void RestoreMusicAfterChatVideo()
    {
        if (Ui.Runtime.IsDisposed || Ui.ChatsClosing())
        {
            VideoMusicFade.Stop(); VideoMusicFadeCompletion?.TrySetResult();
            VideoMusicGeneration = null; VideoMusicPaused = false; return;
        }
        var resume = VideoMusicPaused && VideoMusicGeneration == Ui.PlaybackState.PlayGeneration && Ui.PlaybackState.Paused && (Ui.PlaybackState.AudioReady || Ui.PlaybackState.AudioPreparing);
        VideoMusicGeneration = null; VideoMusicPaused = false;
        if (resume) Ui.Runtime.RunSync(() => SetPlaybackPaused(false));
        _ = FadeVideoMusic(1);
    }
}
