namespace Pookie.App;

internal sealed class PlaylistDialogState
{
    internal ShareDialog ShareDialog { get; set; } = null!;
    internal bool TrackDialogVisible => ShareDialog.Dialog.IsVisible || PlaylistDialog.IsVisible;
    internal ModalDialog PlaylistDialog { get; set; } = null!;
    internal PlaylistEditor Editor { get; set; } = null!;
    internal PlaylistEdits Edits { get; set; } = null!;
}
