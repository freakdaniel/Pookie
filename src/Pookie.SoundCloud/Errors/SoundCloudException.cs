namespace Pookie.SoundCloud;

/// <summary>Describes a service failure and any supported recovery action.</summary>
/// <param name="message">Displayable explanation of the failure.</param>
/// <param name="statusCode">HTTP status, or zero without a response.</param>
/// <param name="requiresBrowserVerification">Whether a website check is required.</param>
/// <param name="trackUnavailable">Whether fresh metadata confirms the recording is unavailable.</param>
public sealed class SoundCloudException(string message, int statusCode = 0, bool requiresBrowserVerification = false, bool trackUnavailable = false) : Exception(message)
{
    /// <summary>Kind of browser verification reported by the service, when recognized.</summary>
    public SoundCloudChallengeKind? ChallengeKind { get; init; }
    /// <summary>Earliest suggested retry time in UTC, if supplied.</summary>
    public DateTimeOffset? RetryAfterUtc { get; init; }
    /// <summary>HTTP status, or zero when no HTTP response is associated with the failure.</summary>
    public int StatusCode { get; } = statusCode;
    /// <summary>True when completing a website check may allow this request to proceed.</summary>
    public bool RequiresBrowserVerification { get; } = requiresBrowserVerification;
    /// <summary>True when account verification rejects the current session.</summary>
    public bool SessionRejected { get; init; }
    /// <summary>Indicates that fresh track metadata confirms unavailability. An expired stream URL alone is insufficient.</summary>
    public bool TrackUnavailable { get; } = trackUnavailable;
}

/// <summary>Website verification category observed by the transport.</summary>
public enum SoundCloudChallengeKind
{
    /// <summary>No recognized category was supplied.</summary>
    Unknown,
    /// <summary>Interactive verification is required.</summary>
    Captcha,
    /// <summary>Access was denied without a recoverable check.</summary>
    HardBlock,
    /// <summary>The website is checking the device.</summary>
    DeviceCheck,
    /// <summary>Device verification runs without visible controls.</summary>
    InvisibleDeviceCheck,
    /// <summary>The website redirects to a verification page.</summary>
    Redirect
}
