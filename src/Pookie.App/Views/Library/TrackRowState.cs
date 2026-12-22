using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed class TrackRowState
{
    internal double LikedPlaybackPosition;
    internal readonly Dictionary<Grid, LikedTrackRow> LikedRows = [];
    internal readonly HashSet<long> RevealedWaveforms = [];
    internal readonly List<CompactTrackRow> CompactTrackRows = [];
    internal TrackContextMenu Menu { get; set; } = null!;
    internal ListBox TrackList { get; set; } = null!;
}
