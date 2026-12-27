namespace Pookie.Media;

/// <summary>State exposed to platform media controls</summary>
public enum MediaPlayback
{
    /// <summary>No playback is active</summary>
    Stopped,
    /// <summary>Preparing or buffering the current item</summary>
    Loading,
    /// <summary>The playback clock is advancing</summary>
    Playing,
    /// <summary>Playback can resume from the current position</summary>
    Paused
}
/// <summary>Operation initiated by the operating system</summary>
public enum MediaAction
{
    /// <summary>Start or resume playback</summary>
    Play,
    /// <summary>Suspend playback at the current position</summary>
    Pause,
    /// <summary>Switch between playing and paused states</summary>
    Toggle,
    /// <summary>End the current playback</summary>
    Stop,
    /// <summary>Advance to the next item</summary>
    Next,
    /// <summary>Select the previous item</summary>
    Previous,
    /// <summary>Move to an absolute position</summary>
    Seek,
    /// <summary>Move by the requested offset</summary>
    SeekRelative,
    /// <summary>Change the output level</summary>
    Volume,
    /// <summary>Change shuffle mode</summary>
    Shuffle,
    /// <summary>Bring the player window to the foreground</summary>
    Raise
}
/// <summary>Playback action requested through system controls</summary>
/// <param name="Action">Operation requested by the system</param>
/// <param name="Value">Numeric argument interpreted according to the requested action</param>
/// <param name="TrackId">Identifier of the associated track</param>
public sealed record MediaCommand(MediaAction Action, double Value = 0, string? TrackId = null);
/// <summary>Playback and navigation state published to system controls</summary>
/// <param name="TrackId">Identifier of the associated track</param>
/// <param name="Title">Display title</param>
/// <param name="Artist">Artist credit</param>
/// <param name="ArtworkUrl">Optional cover image URL</param>
/// <param name="TrackUrl">Website address of the recording</param>
/// <param name="Position">Playback offset in seconds</param>
/// <param name="Duration">Recording length in seconds</param>
/// <param name="Playback">State to display on the system player</param>
/// <param name="CanSeek">Whether position changes are available</param>
/// <param name="CanNext">Whether the next track action is available</param>
/// <param name="CanPrevious">Whether the previous track action is available</param>
/// <param name="Volume">Output level as a fraction of normal volume</param>
/// <param name="Shuffle">Whether randomized playback is enabled</param>
public sealed record MediaSnapshot(string TrackId, string Title, string Artist, string? ArtworkUrl,
    string? TrackUrl, double Position, double Duration, MediaPlayback Playback,
    bool CanSeek, bool CanNext, bool CanPrevious, double Volume, bool Shuffle);

/// <summary>Publishes metadata and receives commands from operating system controls</summary>
public interface IMediaSession : IDisposable
{
    /// <summary>Raised when the platform requests a playback or window action</summary>
    event Action<MediaCommand>? Command;
    /// <summary>Publishes the latest track, position and available controls to the operating system</summary>
    /// <param name="snapshot">Current track metadata and playback state</param>
    void Update(MediaSnapshot snapshot);
    /// <summary>Removes the current track from system media controls</summary>
    void Clear();
}

/// <summary>Creates the operating system adapter for this process</summary>
public static class MediaSession
{
    /// <summary>Opens the platform media session using the supplied UI dispatcher for callbacks that require it</summary>
    /// <param name="dispatch">Schedules work on the UI thread</param>
    /// <returns>Registered system media session</returns>
    /// <exception cref="PlatformNotSupportedException">The platform has no media session backend</exception>
    public static async Task<IMediaSession> CreateAsync(Action<Action> dispatch)
    {
#if WINDOWS
        if (OperatingSystem.IsWindows()) return new Windows.WindowsMediaSession();
#endif
        if (OperatingSystem.IsLinux()) return await Linux.MprisMediaSession.CreateAsync().ConfigureAwait(false);
        if (OperatingSystem.IsMacOS()) return new MacOS.MacMediaSession(dispatch);
        throw new PlatformNotSupportedException("No media-session backend for this target.");
    }
}
