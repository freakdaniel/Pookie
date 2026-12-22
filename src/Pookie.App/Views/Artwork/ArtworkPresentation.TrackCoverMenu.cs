using Aprillz.MewUI;
using Pookie.App.Platform;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class ArtworkPresentation
{
    internal AnimatedContextMenu CoverMenu = null!;
    internal AnimatedContextMenu CollectionCoverMenu = null!;
    internal bool HasTrackCoverImage => Ui.GetTrackDetails().Cover.Source is ImageSource;

    internal Func<SaveFileDialogOptions, CancellationToken, Task<string?>> ArtworkSaveDialog = FileDialog.SaveFileAsync;

    private Task<byte[]> EncodeArtworkPngAsync(ImageSource source) => Task.Run(() =>
    {
        var width = source.PixelWidth; var height = source.PixelHeight;
        var pixels = new byte[checked(width * height * 4)];
        source.CopyPixels(pixels, width * 4);
        return ImageClipboard.EncodePng(pixels, width, height);
    }, Ui.Runtime.Lifetime.Token);

    private async Task SaveArtworkAsAsync(ArtworkMenuImage artwork)
    {
        var name = new string(artwork.Title.Select(c => char.IsControl(c) || "/\\:*?\"<>|".Contains(c) ? '_' : c).Take(120).ToArray()).Trim(' ', '.');
        var destination = await ArtworkSaveDialog(new SaveFileDialogOptions
        {
            Owner = Ui.Runtime.Window, Title = UiText.Get("files.image.save"), FileName = (name.Length == 0 ? UiText.Get("artwork.label") : name) + ".png",
            DefaultExtension = "png", Filters = [new FileFilter(UiText.Get("files.image.png"), "*.png")]
        }, Ui.Runtime.Lifetime.Token);
        if (destination == null || Ui.Runtime.IsDisposed) return;
        var png = await EncodeArtworkPngAsync(artwork.Source);
        await File.WriteAllBytesAsync(destination, png, Ui.Runtime.Lifetime.Token);
        if (!Ui.Runtime.IsDisposed) Ui.Navigation.Status.Value = UiText.Get("files.image.saved");
    }

    private async Task CopyArtworkAsync(ImageSource source)
    {
        var width = source.PixelWidth; var height = source.PixelHeight;
        if (OperatingSystem.IsLinux() && Ui.ShellControls.WindowClipboard is { } clipboard)
        {
            var encoding = EncodeArtworkPngAsync(source);
            var copied = clipboard.TrySetPng(encoding);
            await encoding;
            if (!Ui.Runtime.IsDisposed) Ui.Navigation.Status.Value = copied ? UiText.Get("clipboard.image.copied") : UiText.Get("clipboard.image.copyFailed");
            return;
        }
        var pixels = await Task.Run(() =>
        {
            var buffer = new byte[checked(width * height * 4)];
            source.CopyPixels(buffer, width * 4); return buffer;
        }, Ui.Runtime.Lifetime.Token);
        if (Ui.Runtime.IsDisposed) return;
        Ui.Navigation.Status.Value = ImageClipboard.TrySet(pixels, width, height) ? UiText.Get("clipboard.image.copied") : UiText.Get("clipboard.image.copyFailed");
    }
}
