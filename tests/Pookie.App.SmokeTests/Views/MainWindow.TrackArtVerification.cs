using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private static ImageSource TrackArtFixture()
    {
        const int width = 1240, height = 400;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            pixels[i] = (byte)(x % 160 < 80 ? 40 : 200);
            pixels[i + 1] = (byte)(y % 100 < 50 ? 50 : 170);
            pixels[i + 2] = (byte)(x % 160 < 80 ? 235 : 60); pixels[i + 3] = 255;
        }
        return ImageSource.FromBgraPixels(width, height, pixels, hasAlpha: false);
    }

    private async Task VerifyTrackArtRowAsync(LikedTrackRow row, SoundCloudTrack track, ImageSource source)
    {
        await WaitForLikedLayoutAsync(() => ReferenceEquals(row.TrackArt.Source, source) && row.Waveform.HasSamples && row.TrackArt.ActualWidth > 100);
        await VerifyWaveformCoverHoverAsync(row);
        var cover = row.Cover.Source; var height = row.Root.ActualHeight;
        var actions = FindLikeAction(row.Root);
        // Nested grids round tracks and child edges separately at fractional DPI.
        // Bound that accumulated rounding in physical pixels, independent of desktop scale.
        var edgeTolerance = 1.5 / Window.DpiScale;
        if (!row.Waveform.OnArtwork || row.TrackArt.Bounds.X <= row.Cover.Bounds.Right ||
            Math.Abs(row.TrackArt.Bounds.Y - row.Cover.Bounds.Y) > .5 || Math.Abs(row.TrackArt.Bounds.Bottom - row.Cover.Bounds.Bottom) > .5)
            throw new InvalidOperationException("Track Art does not align with the cover's top and bottom.");
        if (Math.Abs(row.PlayButton.Bounds.Y - row.TrackArt.Bounds.Y - TrackRowLayout.VerticalInset) > edgeTolerance ||
            Math.Abs(row.TrackArt.Bounds.Bottom - actions.Bounds.Bottom - TrackRowLayout.VerticalInset) > edgeTolerance ||
            Math.Abs(row.Waveform.Bounds.X - row.TrackArt.Bounds.X - TrackRowLayout.ContentInset) > edgeTolerance ||
            Math.Abs(row.TrackArt.Bounds.Right - row.Waveform.Bounds.Right - TrackRowLayout.ContentInset) > edgeTolerance ||
            Math.Abs(row.Waveform.Bounds.Y + row.Waveform.ActualHeight / 2 - row.Cover.Bounds.Y - row.Cover.ActualHeight / 2) > edgeTolerance)
            throw new InvalidOperationException($"Track controls did not stay centered inside the cover-height background: play={row.PlayButton.Bounds}, art={row.TrackArt.Bounds}, actions={actions.Bounds}, wave={row.Waveform.Bounds}, cover={row.Cover.Bounds}, dpi={Window.DpiScale}.");
        var point = new Point(row.Waveform.Bounds.X + 40, row.Waveform.Bounds.Y + 20);
        if (((UIElement)Window.Content!).HitTest(point) != row.Waveform)
            throw new InvalidOperationException("Track Art intercepted waveform input.");
        await VerifyCardGlassSourceAsync(row.TrackArtGlass, row.Cover, row.TrackArt, actions);
        await VerifyRecycledTrackArtBuffersAsync(row, source);
        CaptureUiPreview("track-art-list");
        const string lateUrl = "https://i1.sndcdn.com/track-art-late-row.jpg";
        var late = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _artwork.Loader.TrackArtRequests[lateUrl] = late.Task;
        var delayedTrack = track with { Visuals = new(true, [new(lateUrl)]) };
        row.Bind(delayedTrack); var pending = _artwork.LoadLikedTrackArtAsync(row, delayedTrack);
        row.Bind(track with { Visuals = null });
        late.SetResult(source); await pending;
        if (row.TrackArt.Source != null || row.Waveform.OnArtwork)
            throw new InvalidOperationException("A recycled row kept the previous track's custom background.");
        _rows.BindLibraryTrackRow(row, track);
        await WaitForLikedLayoutAsync(() => ReferenceEquals(row.TrackArt.Source, source) && !row.Root.IsArrangeDirty);
        if (Math.Abs(height - row.Root.ActualHeight) > .1 || !ReferenceEquals(row.Cover.Source, cover))
            throw new InvalidOperationException($"Adding Track Art changed the row height or square cover: height={height}->{row.Root.ActualHeight}, sameCover={ReferenceEquals(row.Cover.Source, cover)}, bounds={row.Root.Bounds}, dpi={Window.DpiScale}.");
        if (!ReferenceEquals(_artwork.Loader.GetTrackArtAsync(track), _artwork.Loader.GetTrackArtAsync(track)))
            throw new InvalidOperationException("Custom background requests were not shared.");
        Console.WriteLine("TRACK_ART_ROWS_OK: sharp separate image, unchanged layout, unobstructed waveform, shared loading and recycled-row protection");
    }

    private async Task VerifyRecycledTrackArtBuffersAsync(LikedTrackRow row, ImageSource source)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var storage = typeof(CoverGlassBackdrop).GetField("blurred", flags)!;
        var glass = row.TrackArtGlass;
        await WaitForLikedLayoutAsync(() => { glass.Prepare(); return glass.IsCurrent; });
        var before = storage.GetValue(glass);
        row.SetTrackArt(null);
        if (glass.HasBlurredArtwork || glass.IsCurrent)
            throw new InvalidOperationException("Recycling exposed the previous track's prepared glass.");
        row.SetTrackArt(ImageSource.FromBgraPixels(1, 1, [0, 0, 255, 255], hasAlpha: false));
        // Replace the track while its blur worker still owns the reusable arrays.
        glass.Prepare();
        row.SetTrackArt(source);
        if (glass.HasBlurredArtwork)
            throw new InvalidOperationException("An unfinished recycled capture became visible for another track.");
        await WaitForLikedLayoutAsync(() => { glass.Prepare(); return glass.IsCurrent; });
        if (!ReferenceEquals(before, storage.GetValue(glass)))
            throw new InvalidOperationException("A same-size recycled row rebuilt its backdrop buffers.");
        Console.WriteLine("TRACK_ART_BUFFER_REUSE_OK: retained storage, hidden outgoing sample and stale worker publication rejected");
    }

    private async Task VerifyWaveformCoverHoverAsync(LikedTrackRow row)
    {
        var zoom = (TransformDecorator)row.Root.FindVisualChild<ArtworkHoverZoom>()!.FindVisualChild<TransformDecorator>()!;
        foreach (var point in new[] { row.Title.Bounds.Center, row.Waveform.Bounds.Center, row.PlayButton.Bounds.Center })
        {
            RouteWaveformPointer(point);
            await Task.Delay(250, _runtime.Lifetime.Token);
            if (!zoom.Transform.IsIdentity)
                throw new InvalidOperationException("Hovering waveform-card text, waveform or play zoomed its cover.");
        }
        RouteWaveformPointer(row.Cover.Bounds.Center);
        await WaitForLikedLayoutAsync(() => zoom.Transform.M11 > 1.03f);
        RouteWaveformPointer(row.Waveform.Bounds.Center);
        await WaitForLikedLayoutAsync(() => zoom.Transform.IsIdentity);
        RouteWaveformPointer(new Point(2, 2));
        Console.WriteLine("WAVEFORM_COVER_HOVER_OK: only the cover zooms; text, waveform and controls leave it unchanged");
    }

    private async Task VerifyTrackArtHeroAsync(ImageSource source)
    {
        await WaitForLikedLayoutAsync(() => ReferenceEquals(_track.Details.Backdrop.Source, source));
        var state = _track.Details.State!; var cover = _track.Details.Cover.Source;
        if (!_track.Details.Waveform.OnArtwork) throw new InvalidOperationException("Custom hero did not improve waveform contrast.");
        CaptureUiPreview("track-art-hero");
        try
        {
            const string lateUrl = "https://i1.sndcdn.com/track-art-late-hero.jpg";
            var late = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _artwork.Loader.TrackArtRequests[lateUrl] = late.Task;
            var delayedTrack = state.Track with { Visuals = new(true, [new(lateUrl)]) };
            _track.Details.State = state with { Track = delayedTrack };
            var pending = _track.Details.LoadTrackDetailArtworkAsync(delayedTrack, _navigation.NavigationGeneration);
            var ordinary = state.Track with { Visuals = null };
            _track.Details.State = state with { Track = ordinary };
            await _track.Details.LoadTrackDetailArtworkAsync(ordinary, _navigation.NavigationGeneration);
            var fallback = _track.Details.Backdrop.Source;
            if (fallback == null || ReferenceEquals(fallback, source) || _track.Details.Waveform.OnArtwork)
                throw new InvalidOperationException("Track without custom artwork lost its normal blurred-cover fallback.");
            late.SetResult(source); await pending;
            if (!ReferenceEquals(_track.Details.Backdrop.Source, fallback))
                throw new InvalidOperationException("Stale track metadata replaced the current hero background.");
            const string failedUrl = "https://i1.sndcdn.com/track-art-missing.jpg";
            _artwork.Loader.TrackArtRequests[failedUrl] = Task.FromResult<ImageSource?>(null);
            var unavailable = state.Track with { Visuals = new(true, [new(failedUrl)]) };
            _track.Details.State = state with { Track = unavailable };
            await _track.Details.LoadTrackDetailArtworkAsync(unavailable, _navigation.NavigationGeneration);
            if (_track.Details.Backdrop.Source == null || ReferenceEquals(_track.Details.Backdrop.Source, source) ||
                !ReferenceEquals(_track.Details.Cover.Source, cover) || _track.Details.Waveform.OnArtwork)
                throw new InvalidOperationException("Unavailable Track Art did not retain the cover and normal fallback.");
        }
        finally
        {
            _track.Details.State = state;
            await _track.Details.LoadTrackDetailArtworkAsync(state.Track, _navigation.NavigationGeneration);
        }
        Console.WriteLine("TRACK_ART_HERO_OK: original image without blur, normal/failed fallback, independent cover, increased waveform contrast and stale metadata protection");
    }
}
