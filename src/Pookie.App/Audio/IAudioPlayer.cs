namespace Pookie.Audio;

/// <summary>Delivery method used to open a playback source</summary>
public enum AudioTransport
{
    /// <summary>Local audio file</summary>
    File,
    /// <summary>Encoded file delivered over HTTP</summary>
    Progressive,
    /// <summary>Audio delivered as a segmented HLS playlist</summary>
    Hls,
    /// <summary>Protected HLS playback through a Widevine session</summary>
    WidevineHls
}

/// <summary>Location and playback settings for a single recording</summary>
/// <param name="Location">File path or media URL appropriate to the transport</param>
/// <param name="Transport">Delivery method for the source</param>
/// <param name="Duration">Recording length in seconds</param>
public sealed record AudioSource(string Location, AudioTransport Transport, double Duration = 0)
{
    /// <summary>Optional authorization used for protected playback. Keep out of diagnostics</summary>
    public string? LicenseAuthToken { get; init; }
    /// <summary>Fixed track correction in decibels applied before user volume</summary>
    public double NormalizationGainDb { get; init; }
    /// <summary>Optional website context for starting browser playback</summary>
    public string? BrowserPage { get; init; }
    /// <summary>Reports the transport without the media location</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => $"Audio source ({Transport}, location redacted)";
}

/// <summary>Snapshot returned by the player on each poll</summary>
/// <param name="Position">Playback offset in seconds</param>
/// <param name="Duration">Recording length in seconds</param>
/// <param name="Playing">Whether playback is advancing</param>
/// <param name="Buffering">Whether playback is waiting for media</param>
/// <param name="Ended">True on the first poll that observes the end of playback</param>
public sealed record AudioState(double Position, double Duration, bool Playing, bool Buffering, bool Ended)
{
    /// <summary>Start of the available interval in track seconds. It can move forward after a seek</summary>
    public double BufferedStart { get; init; }
    /// <summary>End of the available interval in track seconds</summary>
    public double BufferedEnd { get; init; }
    /// <summary>Applied track correction in decibels, or null when unavailable</summary>
    public double? NormalizationGainDb { get; init; }
}

/// <summary>Controls one active source and reports its playback state</summary>
public interface IAudioPlayer : IDisposable, IAsyncDisposable
{
    /// <summary>Prepares the source and starts playback from the beginning, replacing the current track</summary>
    /// <param name="source">Media location, transport and gain for the new track</param>
    /// <param name="cancellationToken">Cancels playback preparation</param>
    /// <returns>A task representing playback startup</returns>
    Task PlayAsync(AudioSource source, CancellationToken cancellationToken = default);
    /// <summary>Moves to a position in seconds. Seeking may discard the current buffer</summary>
    /// <param name="seconds">Absolute track time in seconds</param>
    /// <param name="cancellationToken">Cancels a pending seek</param>
    /// <returns>A task that completes after repositioning</returns>
    Task SeekAsync(double seconds, CancellationToken cancellationToken = default);
    /// <summary>Requests playback to stop and cancels pending preparation</summary>
    void Stop();
    /// <summary>Stops playback and awaits any asynchronous shutdown implemented by the backend</summary>
    /// <returns>A task that completes when playback stops</returns>
    Task StopAsync() { Stop(); return Task.CompletedTask; }
    /// <summary>Pauses when requested, otherwise resumes the current track</summary>
    /// <param name="paused">Whether playback should be suspended</param>
    void Pause(bool paused);
    /// <summary>Sets output volume as a percentage. Values above 100 request amplification</summary>
    /// <param name="percent">Output level as a percentage</param>
    void Volume(double percent);
    /// <summary>Reads the current playback state. The end notification is consumed by the first poll that observes it</summary>
    /// <returns>A snapshot in track seconds, including the available buffer interval</returns>
    /// <exception cref="InvalidOperationException">Playback failed after the source was opened</exception>
    AudioState Poll();
}
