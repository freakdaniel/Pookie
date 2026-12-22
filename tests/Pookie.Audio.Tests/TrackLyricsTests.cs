using Pookie.App;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class TrackLyricsTests
{
    [Fact]
    public void PreviewUsesFullLengthAndPublisherCreditsWithoutSynchronizedTiming()
    {
        var track = new SoundCloudTrack
        {
            Id = 42, Title = "Song", Duration = 30000, FullDuration = 150500,
            User = new() { Username = "Uploader" },
            PublisherMetadata = new() { Artist = "Artist", AlbumTitle = "Album", Isrc = "us-abc-24-12345" }
        };

        var id = TrackLyrics.Identify(track);

        Assert.Equal(150.5, id.Duration);
        Assert.Equal("Artist", id.Artist);
        Assert.Equal("Album", id.Album);
        Assert.Equal("USABC2412345", id.Isrc);
        Assert.False(id.TimingAvailable);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TimingNeedsAtLeastOneFullStreamWhenEncodingsAreKnown(bool secondSnipped, bool expected)
    {
        var id = TrackLyrics.Identify(new SoundCloudTrack
        {
            Duration = 60000, FullDuration = 62000, User = new() { Username = "Uploader" },
            PublisherMetadata = new() { Artist = " " },
            Media = new() { Transcodings = [new() { Snipped = true }, new() { Snipped = secondSnipped }] }
        });
        Assert.Equal("Uploader", id.Artist);
        Assert.Equal(expected, id.TimingAvailable);
    }
}
