using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed class LikedTrackState
{
    internal int LibraryColumns { get; set; } = 6;
    internal double LikedArtworkSize { get; set; } = 176;
    internal string? NextHref { get; set; }
    internal readonly List<SoundCloudTrack> Tracks = [];
}
