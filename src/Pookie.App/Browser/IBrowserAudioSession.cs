using Pookie.SoundCloud;

namespace Pookie.App.Browser;

internal interface IBrowserAudioSession
{
    /// <summary>Raised when the browser reports a playback event</summary>
    event Action<BrowserRequestEvent>? Changed;
    /// <summary>Sends one browser playback command and waits for its completion</summary>
    /// <param name="command">Browser request to process</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Browser event corresponding to the audio command</returns>
    Task<BrowserRequestEvent> SendAudioAsync(BrowserAudioCommand command, CancellationToken token = default);
}
