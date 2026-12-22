using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class TrackDetailController
{
    internal CoverGlassBackdrop? Glass;

    private bool IsTrackDetailArtworkCurrent(SoundCloudTrack track, long generation) => IsCurrent(track.Id, generation) &&
        State!.Track.TrackArtUrl == track.TrackArtUrl && State.Track.ArtworkUrl == track.ArtworkUrl;

    private async Task LoadTrackDetailBackdropAsync(SoundCloudTrack track, long generation, Task<ImageSource?> cover)
    {
        var art = app.Artwork.GetTrackArtAsync(track);
        var source = await cover;
        if (!IsTrackDetailArtworkCurrent(track, generation)) return;
        // Show the normal background while a custom image is still downloading.
        // Metadata can acquire Track Art after the initial sparse track response.
        var availableArt = art.IsCompletedSuccessfully ? art.Result : null;
        var backdrop = availableArt ?? (source == null ? null :
            await Task.Run(() => ArtworkBackdrop.Create(source), app.Lifetime));
        if (!IsTrackDetailArtworkCurrent(track, generation)) return;
        SetTrackDetailBackdrop(backdrop, availableArt != null);
        var custom = await art;
        if (custom != null && IsTrackDetailArtworkCurrent(track, generation)) SetTrackDetailBackdrop(custom, customArt: true);
    }

    internal void SetTrackDetailBackdrop(ImageSource? source, bool customArt)
    {
        Backdrop.Source = source;
        var scrim = customArt ? ArtworkBackdrop.TrackArtScrim : ArtworkBackdrop.CardScrim;
        if (Scrim.Background != scrim)
        {
            Scrim.Background = scrim;
            Glass?.Invalidate();
        }
        Waveform.OnArtwork = customArt || audio.Canvas.Frame != 0;
        Glass?.RefreshArtwork(keepCurrent: true);
    }
}
