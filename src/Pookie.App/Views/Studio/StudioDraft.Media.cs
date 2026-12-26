using Aprillz.MewUI;
using Pookie.App.Storage;
using SoundFlow.Metadata;
using SoundFlow.Metadata.Models;

namespace Pookie.App;

internal sealed partial class StudioDraft
{
    private CancellationTokenSource? decoding;
    private int artworkVersion;
    private ImageSource? staged;
    private bool choosing;

    private void CancelWaveform()
    {
        decoding?.Cancel();
        decoding?.Dispose();
        decoding = null;
    }

    private void LoadWaveform(StudioTrack track, TrackWaveform wave)
    {
        CancelWaveform();
        var file = track.File;
        wave.SetSamples([]);
        decoding = CancellationTokenSource.CreateLinkedTokenSource(runtime.Lifetime.Token);
        var token = decoding.Token;
        runtime.Run(async () =>
        {
            float[] values;
            try { values = await Task.Run(() => StudioPreview.ReadWaveform(file, token), token); }
            catch (Exception) { return; } // A missing waveform must not prevent metadata editing.
            if (!token.IsCancellationRequested && !disposed) wave.SetSamples(values);
        });
    }

    private void LoadEmbeddedArtwork()
    {
        var version = ++artworkVersion;
        var path = Release.Tracks[0].File.Path;
        runtime.Run(async () =>
        {
            try
            {
                var image = await Task.Run(() =>
                {
                    var tags = SoundMetadataReader.Read(path, new ReadOptions
                    {
                        ReadTags = true, ReadAlbumArt = true, ReadCueSheet = false, DurationAccuracy = DurationAccuracy.FastEstimate
                    }).Value?.Tags;
                    return tags?.AlbumArt is { Length: > 0 and <= 10485760 } bytes ? ArtworkImage.Prepare(bytes, 420) : null;
                }, runtime.Lifetime.Token);
                if (image != null) SetArtwork(image, version);
            }
            catch (Exception) { } // Embedded artwork is optional.
        });
    }

    private async Task PickArtworkAsync()
    {
        if (choosing || Uploading) return;
        choosing = true;
        try
        {
            var files = await FileDialog.OpenFilesAsync(new OpenFileDialogOptions
            {
                Owner = runtime.Window, Title = T("artwork.label"), Multiselect = false,
                Filters = [new FileFilter(T("artwork.label"), "*.jpg", "*.jpeg", "*.png")]
            }, runtime.Lifetime.Token);
            if (disposed || files is not { Length: > 0 }) return;
            var version = ++artworkVersion;
            var image = await Task.Run(() =>
            {
                var file = new FileInfo(files[0]);
                if (file.Length is <= 0 or > 10485760) throw new InvalidDataException();
                return ArtworkImage.Prepare(File.ReadAllBytes(file.FullName), 420);
            }, runtime.Lifetime.Token);
            SetArtwork(image, version);
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (!disposed) Error("media.image.openFailed"); }
        finally { choosing = false; }
    }

    private void SetArtwork(ImageSource source, int version)
    {
        if (disposed || runtime.IsDisposed || Uploading || version != artworkVersion) { source.Dispose(); return; }
        artwork.Source = source;
        staged?.Dispose();
        staged = source;
        removeArtwork.IsVisible = true;
    }

    private void RemoveArtwork()
    {
        artworkVersion++;
        artwork.Source = null;
        staged?.Dispose();
        staged = null;
        removeArtwork.IsVisible = false;
    }
}
