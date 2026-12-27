using Pookie.Localization;
namespace Pookie.SoundCloud;

public sealed partial class SoundCloudWebClient
{
    /// <summary>Records a qualifying listen, optionally attributing it to a playlist or user context</summary>
    /// <param name="trackId">Identifier of the target track</param>
    /// <param name="contextUrn">Optional playback context for attribution</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>A task representing submission of the listen</returns>
    /// <exception cref="ArgumentException">The playback context is invalid</exception>
    /// <exception cref="SoundCloudException">An authenticated browser session is unavailable</exception>
    /// <exception cref="ArgumentOutOfRangeException">The track identifier is outside the range 1 to 9,007,199,254,740,991</exception>
    public Task RecordPlaybackAsync(long trackId, string? contextUrn = null, CancellationToken token = default)
    {
        ValidateDetailTrackId(trackId);
        if (!BrowserRequestCommand.IsHistoryContextUrn(contextUrn)) throw new ArgumentException(UiText.Get("history.invalidContext"), nameof(contextUrn));
        if (Session?.IsValid() != true) throw new SoundCloudException(UiText.Get("auth.required.history"));
        if (BrowserTransport is not { } browser) throw new SoundCloudException(UiText.Get("soundcloud.browser.disconnected"));
        return browser.RecordPlaybackAsync(trackId, contextUrn, token);
    }
}
