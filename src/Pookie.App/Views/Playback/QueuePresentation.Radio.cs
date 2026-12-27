using Pookie.App.Home;
using Pookie.App.Playback;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class QueuePresentation
{
    internal bool CanStartTrackRadio(SoundCloudTrack track) => !Ui.Runtime.Demo && Ui.Identity.User != null && State.CanPlay(track) && HomeRecommendations.Playable(track);

    internal async Task StartTrackRadioAsync(SoundCloudTrack track)
    {
        if (!CanStartTrackRadio(track)) return;
        var key = $"radio:{track.Id}";
        if (State.Context?.Key == key && Ui.PlaybackState.AudioReady)
        {
            if (Ui.PlaybackState.Paused) await Ui.ToggleAsync();
            return;
        }
        var keepPlaying = Ui.PlaybackState.CurrentTrack?.Id == track.Id && Ui.PlaybackState.AudioReady && !Ui.PlaybackState.AudioPreparing;
        if (State.Repeat != RepeatMode.Off)
        {
            State.SetRepeat(RepeatMode.Off); RefreshRepeatState();
            Ui.Options.ConfigurationTimer.Stop(); Ui.Options.ConfigurationTimer.Start();
        }
        StartQueueContext(new(key, UiText.Compose($"{UiText.Get("radio.stationPrefix")}{track.Title}"), UiText.Get("track.related.soundcloud"),
            Kind: PlaybackContextKind.Radio), [track], track, preserveManual: true);
        if (keepPlaying)
        {
            State.SetPreparation(State.Current!.EntryId, PlaybackPreparation.Ready, Ui.PlaybackState.CurrentTrack);
            RefreshQueue();
            Ui.Runtime.Run(() => QueueLoader.EnsureAheadAsync());
            if (Ui.PlaybackState.Paused) await Ui.ToggleAsync();
        }
        else await Ui.PlayAsync(track);
    }
}
