using Pookie.App;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class PlaylistDraftRequestTests
{
    private static readonly SoundCloudPlaylist Playlist = new()
    {
        Id = 42, TrackPagesComplete = true, TrackCount = 3,
        Tracks = [new() { Id = 5 }, new() { Id = 6 }, new() { Id = 5 }]
    };

    [Fact]
    public void MetadataOnlyEditDoesNotReplaceTracks()
    {
        var request = PlaylistDraftRequest.Create(7, Playlist, "  New  ", "text", true, Playlist.Tracks, new(Genre: ""));
        Assert.True(request.IsValid());
        Assert.Equal("New", request.Title);
        Assert.Equal("private", request.Sharing);
        Assert.Equal("", request.Metadata?.Genre);
        Assert.Null(request.TrackIds);
        Assert.Null(request.ExpectedTrackIds);
    }

    [Fact]
    public void TrackEditKeepsDuplicatesAndOriginalOrderForConflictDetection()
    {
        var request = PlaylistDraftRequest.Create(7, Playlist, "List", "", false,
            [Playlist.Tracks[0], Playlist.Tracks[2]], new());
        Assert.Equal([5, 5], Assert.IsType<long[]>(request.TrackIds));
        Assert.Equal([5, 6, 5], Assert.IsType<long[]>(request.ExpectedTrackIds));
        Assert.Null(request.Metadata);
    }

    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, 3)]
    public void PartialPlaylistNeverSendsAReplacementOrder(bool loaded, int count)
    {
        var partial = Playlist with { TrackPagesComplete = loaded, TrackCount = count };
        var request = PlaylistDraftRequest.Create(7, partial, "List", "", false, [], new());
        Assert.Null(request.TrackIds);
        Assert.Null(request.ExpectedTrackIds);
    }

    [Fact]
    public void EmptyingACompletePlaylistIsAnExplicitEdit()
    {
        var request = PlaylistDraftRequest.Create(7, Playlist, "List", "", false, [], new());
        Assert.Empty(Assert.IsType<long[]>(request.TrackIds));
        Assert.Equal([5, 6, 5], Assert.IsType<long[]>(request.ExpectedTrackIds));
    }
}
