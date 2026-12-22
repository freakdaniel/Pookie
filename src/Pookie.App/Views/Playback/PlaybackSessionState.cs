using Aprillz.MewUI;
using Pookie.App.Playback;
using Pookie.Audio;
using Pookie.Discord;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed class PlaybackSessionState
{
    internal readonly Dictionary<long, DateTimeOffset> UnavailableRecommendations = [];
    internal IAudioPlayer? AudioPlayer;
    internal bool AudioPreparing => Controller.Status.Preparing;
    internal bool AudioReady => Controller.Status.Ready;
    internal readonly ObservableValue<string> AudioStatus = new("");
    internal PlaybackController Controller { get; set; } = null!;
    internal SoundCloudTrack? CurrentTrack;
    internal readonly ObservableValue<bool> DiscordEnabled = new(true);
    internal readonly ObservableValue<bool> IsPlaying = new(false);
    internal readonly ObservableValue<bool> Loading = new(false);
    internal bool Paused => Controller.Status.Paused;
    internal long PlayGeneration => Controller.Generation;
    internal PresenceService? Presence { get; set; }
}
