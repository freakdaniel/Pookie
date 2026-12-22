using Pookie.App.Storage;

namespace Pookie.App;

internal sealed partial class PlaybackCoordinator
{
    internal void ApplyPlaybackPreferences(AppConfiguration before)
    {
        if (before.RestoreLastTrack != Ui.Options.Preferences.RestoreLastTrack)
        {
            if (!Ui.Options.Preferences.RestoreLastTrack) Ui.Options.Preferences = Ui.Options.Preferences with { LastTrack = null };
            else if (Ui.PlaybackState.AudioReady && Ui.PlaybackState.CurrentTrack != null) RememberPlayerTrack(Ui.PlaybackState.CurrentTrack);
        }
        if (before.MaximumVolume != Ui.Options.Preferences.MaximumVolume)
        {
            Ui.PlayerControls.PreviousVolume = Math.Min(Ui.PlayerControls.PreviousVolume, Ui.Options.Preferences.MaximumVolume);
            Ui.PlayerControls.Volume.Value = Math.Min(Ui.PlayerControls.Volume.Value, Ui.Options.Preferences.MaximumVolume);
            if (Ui.PlayerControls.VolumeSlider != null) Ui.PlayerControls.VolumeSlider.Maximum = Ui.Options.Preferences.MaximumVolume;
            if (Ui.PlayerControls.Expanded?.VolumeSlider != null) Ui.PlayerControls.Expanded.VolumeSlider.Maximum = Ui.Options.Preferences.MaximumVolume;
            ApplyMusicVolume(); UpdateSystemMedia();
        }
        if (before.AutoContinue != Ui.Options.Preferences.AutoContinue)
        {
            Ui.Queue.State.SetAutoContinue(Ui.Options.Preferences.AutoContinue);
            Ui.Queue.QueueLoader.PolicyChanged();
            Ui.Queue.RefreshQueue();
            if (Ui.Options.Preferences.AutoContinue) Ui.Runtime.Run(() => Ui.Queue.QueueLoader.EnsureAheadAsync());
        }
        Ui.PlayerControls.Lyrics.ApplyPreferences(before);
        // Turning history off also seals this occurrence. Re-enabling starts
        // writing with the next track, never retroactively submits a hidden play.
        if (!Ui.Options.Preferences.SendPlaybackHistory) PlaybackHistory.Disable();
        if (before.SystemMediaEnabled != Ui.Options.Preferences.SystemMediaEnabled)
        {
            if (Ui.Options.Preferences.SystemMediaEnabled) Ui.Runtime.Run(InitializeSystemMediaAsync);
            else DisposeSystemMedia();
        }
    }
}
