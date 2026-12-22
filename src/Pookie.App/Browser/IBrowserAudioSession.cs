using Pookie.SoundCloud;

namespace Pookie.App.Browser;

internal interface IBrowserAudioSession
{
    event Action<BrowserRequestEvent>? Changed;
    /// <summary>Sends one browser playback command and waits for its completion.</summary>
    Task<BrowserRequestEvent> SendAudioAsync(BrowserAudioCommand command, CancellationToken token = default);
}
