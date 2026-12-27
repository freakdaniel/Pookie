namespace Pookie.SoundCloud;

/// <summary>Session identity and the latest verified website context</summary>
/// <param name="ClientId">Public client identifier for API calls</param>
/// <param name="AccessToken">Account credential. Exclude from logs and display text</param>
/// <param name="UserAgent">Browser identification associated with the session</param>
public sealed record WebSession(string ClientId, string AccessToken, string UserAgent)
{
    private string? dataDomeClientId;
    /// <summary>Latest protection value shared by in-flight session clients</summary>
    public string? DataDomeClientId { get => Volatile.Read(ref dataDomeClientId); init => dataDomeClientId = value; }
    /// <summary>Web application version reported during sign-in, when available</summary>
    public string? AppVersion { get; init; }
    /// <summary>Web application locale used for API requests</summary>
    public string? AppLocale { get; init; }
    /// <summary>Stable session identity across access token refreshes when available</summary>
    public string? SessionId { get; init; }
    /// <summary>Numeric identity confirmed by the profile endpoint, or null until verified</summary>
    public long? VerifiedUserId { get; init; }

    /// <summary>Publishes a verified protection value and supersedes outstanding responses</summary>
    /// <param name="value">Verified replacement client identifier</param>
    public void UpdateDataDomeClientId(string value)
    {
        // A completed verification supersedes in-flight responses even when the
        // provider retains the CID. A fresh reference marks that state boundary.
        if (IsDataDomeClientId(value)) Volatile.Write(ref dataDomeClientId, new string(value.AsSpan()));
    }

    /// <summary>Replaces a rotated value only if the expected snapshot is still current</summary>
    /// <param name="value">New protection value from the response</param>
    /// <param name="expected">Exact reference observed when the request started</param>
    /// <returns>True only when the new value replaced the expected snapshot</returns>
    public bool TryUpdateDataDomeClientId(string value, string? expected) =>
        IsDataDomeClientId(value) && value != expected &&
        ReferenceEquals(Interlocked.CompareExchange(ref dataDomeClientId, value, expected), expected);


    internal static bool IsDataDomeClientId(string? value) => value is { Length: > 0 and <= 4096 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '~' or '+' or '/' or '=' or '%');

    /// <summary>Compares stable session identity while ignoring rotating protection data</summary>
    /// <param name="other">Value to compare with this instance</param>
    /// <returns>True if the stable session identities match</returns>
    public bool Equals(WebSession? other) => ReferenceEquals(this, other) || other != null &&
        ClientId == other.ClientId && (SessionId == null ? other.SessionId == null && AccessToken == other.AccessToken : SessionId == other.SessionId) && UserAgent == other.UserAgent &&
        AppVersion == other.AppVersion && AppLocale == other.AppLocale;
    /// <summary>Computes a hash that remains stable across protection updates</summary>
    /// <returns>Hash code based on stable session identity</returns>
    public override int GetHashCode() => HashCode.Combine(ClientId, SessionId ?? AccessToken, UserAgent, AppVersion, AppLocale);

    /// <summary>Checks the shape and bounds of the session fields without making a network request</summary>
    /// <returns>True if all required fields meet the protocol constraints</returns>
    public bool IsValid() => ClientId is { Length: > 0 and <= 256 } && ClientId.All(char.IsAsciiLetterOrDigit) &&
        AccessToken is { Length: > 0 and <= 4096 } && AccessToken.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') &&
        UserAgent is { Length: > 0 and <= 1024 } && !UserAgent.Any(c => c < 32 || c == 127) &&
        !UserAgent.StartsWith("SoundCloud/", StringComparison.OrdinalIgnoreCase) &&
        (DataDomeClientId == null || IsDataDomeClientId(DataDomeClientId)) &&
        (AppVersion == null || AppVersion is { Length: > 0 and <= 128 } && AppVersion.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '!' or '-' or '_')) &&
        (AppLocale == null || AppLocale is { Length: > 0 and <= 35 } && AppLocale.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) &&
        (SessionId == null || Guid.TryParseExact(SessionId, "N", out _)) &&
        (VerifiedUserId == null || VerifiedUserId is > 0 and <= 9007199254740991);

    /// <summary>Identifies a web session without logging credentials</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => "SoundCloud web session (credentials redacted)";

    /// <summary>Copies the session without the browser-managed protection value</summary>
    /// <returns>Session data for the browser worker</returns>
    public WebSession BrowserSnapshot() => this with
        { DataDomeClientId = null };
}
