using Aprillz.MewUI.Controls;
using Aprillz.MewUI;

namespace Pookie.App;

internal sealed partial class PlaylistDialogs
{
    internal Button PlayerShareButton = null!;
    internal Button ExpandedShareButton = null!;

    private ShareDialog CreateShareDialog(LibraryDialogContext context)
    {
        var delivery = Ui.CreateShareSender();
        return new(context, delivery, new(
            UpdatePageCache: UpdatePageCacheForOverlay, ResetDismissal: form => Ui.ShellControls.TooltipLayer.ResetDismissal(form),
            Palettes: Ui.Artwork.PlayerPalettes, OpenExternal: Ui.OpenExternalUrl, IsSystemCollection: LibraryItemRules.IsSystemCollection));
    }

    private void UpdatePageCacheForOverlay()
    {
        // Reuse the page and its header glass sample while a foreground layer moves.
        // A change to the underlying page invalidates the bitmap normally.
        if (!Ui.Runtime.IsDisposed && Ui.Identity.Workspace.IsVisible) Ui.Collection.RefreshLibraryPointerRows();
        var previous = Ui.ShellControls.ContentSurface.CacheMode;
        if (Ui.Identity.Workspace.IsVisible && Ui.DialogsView.TrackDialogVisible)
            Ui.ShellControls.ContentSurface.CacheMode ??= new BitmapCache();
        else
            Ui.ShellControls.ContentSurface.CacheMode = null;
        if (ReferenceEquals(previous, Ui.ShellControls.ContentSurface.CacheMode)) return;
        Ui.ShellControls.StartupHeader.InvalidateBackdrop();
        if (!Ui.Runtime.IsDisposed && !Ui.DialogsView.TrackDialogVisible) Ui.Rows.RefreshPlaybackPosition(Ui.RowState.LikedPlaybackPosition);
    }
}
