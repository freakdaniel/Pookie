using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Platform;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private AnimatedContextMenu trackCoverMenu = null!, collectionCoverMenu = null!;
    private bool HasTrackCoverImage => trackDetails.Cover.Source is ImageSource;
    private Func<SaveFileDialogOptions, CancellationToken, Task<string?>> artworkSaveDialog = FileDialog.SaveFileAsync;

    private Task<byte[]> EncodeArtworkPngAsync(ImageSource source) => Task.Run(() =>
    {
        var width = source.PixelWidth; var height = source.PixelHeight;
        var pixels = new byte[checked(width * height * 4)];
        source.CopyPixels(pixels, width * 4);
        return ImageClipboard.EncodePng(pixels, width, height);
    }, lifetime.Token);

    private async Task SaveArtworkAsAsync(ArtworkMenuImage artwork)
    {
        var name = new string(artwork.Title.Select(c => char.IsControl(c) || "/\\:*?\"<>|".Contains(c) ? '_' : c).Take(120).ToArray()).Trim(' ', '.');
        var destination = await artworkSaveDialog(new SaveFileDialogOptions
        {
            Owner = Window, Title = UiText.Get("files.image.save"), FileName = (name.Length == 0 ? UiText.Get("artwork.label") : name) + ".png",
            DefaultExtension = "png", Filters = [new FileFilter(UiText.Get("files.image.png"), "*.png")]
        }, lifetime.Token);
        if (destination == null || disposed) return;
        var png = await EncodeArtworkPngAsync(artwork.Source);
        await File.WriteAllBytesAsync(destination, png, lifetime.Token);
        if (!disposed) status.Value = UiText.Get("files.image.saved");
    }

    private async Task CopyArtworkAsync(ImageSource source)
    {
        var width = source.PixelWidth; var height = source.PixelHeight;
        if (OperatingSystem.IsLinux() && windowClipboard is { } clipboard)
        {
            var encoding = EncodeArtworkPngAsync(source);
            var copied = clipboard.TrySetPng(encoding);
            await encoding;
            if (!disposed) status.Value = copied ? UiText.Get("clipboard.image.copied") : UiText.Get("clipboard.image.copyFailed");
            return;
        }
        var pixels = await Task.Run(() =>
        {
            var buffer = new byte[checked(width * height * 4)];
            source.CopyPixels(buffer, width * 4); return buffer;
        }, lifetime.Token);
        if (disposed) return;
        status.Value = ImageClipboard.TrySet(pixels, width, height) ? UiText.Get("clipboard.image.copied") : UiText.Get("clipboard.image.copyFailed");
    }
}
