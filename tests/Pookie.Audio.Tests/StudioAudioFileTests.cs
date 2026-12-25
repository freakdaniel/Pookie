using Pookie.App;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class StudioAudioFileTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(4294967295, true)]
    [InlineData(4294967296, false)]
    public void ChecksSizeBeforeReadingMetadata(long bytes, bool expected) =>
        Assert.Equal(expected, StudioAudioFile.ValidSize(bytes));

    private static StudioAudioFile Audio(double? seconds) => new()
    {
        Path = "track.wav", Title = "track", Bytes = 100,
        Duration = seconds is double duration ? TimeSpan.FromSeconds(duration) : null
    };

    [Fact]
    public void DistinguishesUnknownAllowanceAndDurationFromExhaustedQuota()
    {
        Assert.Equal("studio.unknownQuota", Audio(12).Warning(null));
        Assert.Equal("studio.unknownDuration", Audio(null).Warning(new(40)));
        Assert.Equal("studio.exceedsQuota", Audio(null).Warning(new(0)));
        Assert.Equal("studio.exceedsQuota", Audio(12.1).Warning(new(12)));
        Assert.Null(Audio(12).Warning(new(12)));
        Assert.Null(Audio(12).Warning(new(0, UnlimitedUploadDurationQuota: true)));
        Assert.Null(Audio(86400).Warning(new(UnlimitedUploadQuota: true)));
        Assert.Equal("studio.tooLong", Audio(86401).Warning(new(UnlimitedUploadQuota: true)));
    }

    [Fact]
    public void RejectsUnsupportedOrInvalidAudio()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            foreach (var name in new[] { "текст.txt", "empty.wav", "fake.MP3" })
            {
                var path = Path.Combine(folder.FullName, name);
                File.WriteAllText(path, name == "empty.wav" ? "" : "invalid audio data");
                Assert.Throws<InvalidDataException>(() => StudioAudioFile.Read(path));
            }
        }
        finally { folder.Delete(true); }
    }
}
