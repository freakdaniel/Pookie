using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task LoadLikedTrackArtAsync(LikedTrackRow row, SoundCloudTrack track)
    {
        var source = await artworkLoader.GetTrackArtAsync(track);
        if (!disposed && ReferenceEquals(row.Track, track)) row.SetTrackArt(source);
    }
}
