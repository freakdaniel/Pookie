using Pookie.App.Storage;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private void ApplyPlaybackPreferences(AppConfiguration before)
    {
        if (before.RestoreLastTrack != preferences.RestoreLastTrack)
        {
            if (!preferences.RestoreLastTrack) preferences = preferences with { LastTrack = null };
            else if (audioReady && current != null) RememberPlayerTrack(current);
        }
        if (before.MaximumVolume != preferences.MaximumVolume)
        {
            previousVolume = Math.Min(previousVolume, preferences.MaximumVolume);
            volume.Value = Math.Min(volume.Value, preferences.MaximumVolume);
            if (volumeSlider != null) volumeSlider.Maximum = preferences.MaximumVolume;
            if (fullPlayer?.VolumeSlider != null) fullPlayer.VolumeSlider.Maximum = preferences.MaximumVolume;
            ApplyMusicVolume(); UpdateSystemMedia();
        }
        if (before.AutoContinue != preferences.AutoContinue)
        {
            playbackQueue.SetAutoContinue(preferences.AutoContinue);
            queueLoader.PolicyChanged();
            RefreshQueue();
            if (preferences.AutoContinue) Run(() => queueLoader.EnsureAheadAsync());
        }
        lyricPanel.ApplyPreferences(before);
        // Turning history off also seals this occurrence. Re-enabling starts
        // writing with the next track, never retroactively submits a hidden play.
        if (!preferences.SendPlaybackHistory) playbackHistory.Disable();
        if (before.SystemMediaEnabled != preferences.SystemMediaEnabled)
        {
            if (preferences.SystemMediaEnabled) Run(InitializeSystemMediaAsync);
            else DisposeSystemMedia();
        }
    }
}
