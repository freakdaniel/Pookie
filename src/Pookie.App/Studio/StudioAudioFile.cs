using Pookie.SoundCloud;
using SoundFlow.Metadata;
using SoundFlow.Metadata.Models;

namespace Pookie.App;

// Keep local file details out of profile data, navigation snapshots and logs.
internal sealed class StudioAudioFile
{
    internal static readonly string[] Extensions = [".aac", ".aif", ".aiff", ".flac", ".m4a", ".mp3", ".ogg", ".wav"];
    internal required string Path { get; init; }
    internal required long Bytes { get; init; }
    internal required string Title { get; init; }
    internal string? Album { get; init; }
    internal string? Artist { get; init; }
    internal string? Genre { get; init; }
    internal TimeSpan? Duration { get; init; }

    internal static bool ValidSize(long bytes) => bytes is > 0 and < 4L * 1024 * 1024 * 1024;

    internal static StudioAudioFile Read(string path)
    {
        var file = new FileInfo(path);
        if (!Extensions.Contains(file.Extension, StringComparer.OrdinalIgnoreCase) || !ValidSize(file.Length))
            throw new InvalidDataException();

        var result = SoundMetadataReader.Read(file.FullName, new ReadOptions
        {
            ReadTags = true, ReadAlbumArt = false, ReadCueSheet = false, DurationAccuracy = DurationAccuracy.FastEstimate
        });
        if (!result.IsSuccess || result.Value is not { SampleRate: > 0, ChannelCount: > 0 } info)
            throw new InvalidDataException();

        return new()
        {
            Path = file.FullName,
            Bytes = file.Length,
            Duration = info.Duration > TimeSpan.Zero ? info.Duration : null,
            Title = Clean(info.Tags?.Title) ?? System.IO.Path.GetFileNameWithoutExtension(file.Name),
            Album = Clean(info.Tags?.Album),
            Artist = Clean(info.Tags?.Artist),
            Genre = Clean(info.Tags?.Genre)
        };
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal string? Warning(UploadQuota? quota)
    {
        if (Duration?.TotalHours > 24) return "studio.tooLong";
        if (quota is { UnlimitedDuration: false, UploadSecondsLeft: int left } && (left <= 0 || Duration?.TotalSeconds > left))
            return "studio.exceedsQuota";
        if (Duration == null) return "studio.unknownDuration";
        if (quota is not { UnlimitedDuration: true } && quota?.UploadSecondsLeft == null) return "studio.unknownQuota";
        return null;
    }
}
