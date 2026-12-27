namespace Pookie.SoundCloud;

/// <summary>Temporary media address and its playback requirements</summary>
/// <param name="Uri">Resolved media address. May expire and contain private parameters</param>
/// <param name="Protocol">Delivery protocol selected for playback</param>
/// <param name="Duration">Recording length in seconds</param>
public sealed record SoundCloudStream(Uri Uri, string Protocol, double Duration)
{
    /// <summary>Optional per-stream authorization for protected playback. Exclude from diagnostics</summary>
    public string? LicenseAuthToken { get; init; }
    /// <summary>True for the supported encrypted HLS protocols</summary>
    public bool Protected => Protocol is "ctr-encrypted-hls" or "cbc-encrypted-hls";
    /// <summary>Reports the stream protocol without the signed URL</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => $"SoundCloud {Protocol} stream (URL redacted)";
}
