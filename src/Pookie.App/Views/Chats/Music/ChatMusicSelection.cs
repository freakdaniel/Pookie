using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Maps the clicked attachment to its first playable entry in message order.</summary>
internal sealed record ChatMusicSelection(SoundCloudTrack[] Tracks, int Index)
{
    internal SoundCloudTrack Selected => Tracks[Index];

    internal static ChatMusicSelection? Create(string url, IEnumerable<(string Url, SoundCloudTrack Track)> entries)
    {
        var tracks = new List<SoundCloudTrack>();
        var index = -1;
        foreach (var entry in entries)
        {
            if (index < 0 && entry.Url == url) index = tracks.Count;
            tracks.Add(entry.Track);
        }

        return index < 0 ? null : new(tracks.ToArray(), index);
    }
}
