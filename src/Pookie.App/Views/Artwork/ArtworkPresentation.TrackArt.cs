using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ArtworkPresentation
{
    internal async Task LoadLikedTrackArtAsync(LikedTrackRow row, SoundCloudTrack track)
    {
        var source = await Loader.GetTrackArtAsync(track);
        if (!Ui.Runtime.IsDisposed && ReferenceEquals(row.Track, track)) row.SetTrackArt(source);
    }
}
