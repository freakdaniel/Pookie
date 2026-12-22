namespace Pookie.SoundCloud;

/// <summary>Properties of the original upload before playback transcoding.</summary>
/// <param name="Codec">Original audio encoding.</param>
/// <param name="Container">File container of the uploaded audio.</param>
/// <param name="BitRate">Encoded bit rate in bits per second when reported.</param>
/// <param name="SampleRate">Sample rate in hertz.</param>
/// <param name="Channels">Number of audio channels.</param>
public sealed record TrackUpload(string? Codec, string? Container, long? BitRate, long? SampleRate, long? Channels)
{
    /// <summary>Indicates whether the reported upload codec matches a recognized lossless format.</summary>
    public bool IsLossless => Codec?.Trim().ToLowerInvariant() is { } codec &&
        (codec is "aif" or "aiff" or "flac" or "alac" or "wav" or "m4a" or "caf" ||
         codec.StartsWith("pcm", StringComparison.Ordinal));
}
