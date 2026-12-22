using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly ShareDialog sharing;
    private Button playerShareButton = null!, expandedShareButton = null!;

    private ShareDialog CreateShareDialog(LibraryDialogContext context)
    {
        var delivery = chats.CreateShareSender();
        return new(context, delivery, new(
            UpdatePageCache: UpdatePageCacheForOverlay, ResetDismissal: form => tooltipLayer.ResetDismissal(form),
            Palettes: playerPalettes, OpenExternal: OpenExternalUrl, IsSystemCollection: IsSystemCollection));
    }

    private bool TrackDialogVisible => sharing.Dialog.IsVisible || playlistDialog.IsVisible;

    private void UpdatePageCacheForOverlay()
    {
        // Reuse the page and its header glass sample while a foreground layer moves.
        // A change to the underlying page invalidates the bitmap normally.
        if (!disposed && workspace.IsVisible) RefreshLibraryPointerRows();
        var previous = contentSurface.CacheMode;
        if (workspace.IsVisible && TrackDialogVisible)
            contentSurface.CacheMode ??= new BitmapCache();
        else
            contentSurface.CacheMode = null;
        if (ReferenceEquals(previous, contentSurface.CacheMode)) return;
        startupHeader.InvalidateBackdrop();
        if (!disposed && !TrackDialogVisible) RefreshPlaybackPosition(likedPlaybackPosition);
    }
}
