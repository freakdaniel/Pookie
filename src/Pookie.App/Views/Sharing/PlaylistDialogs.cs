namespace Pookie.App;

internal delegate void InvalidatePlaylistLibraryAction(long playlistId, bool details = true);

internal sealed partial class PlaylistDialogs
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        TrackRowState RowState,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaylistDialogState DialogsView,
        LibraryControls LibraryView,
        ArtworkPresentation Artwork,
        LibraryPresentation Library,
        SocialActions Social,
        TrackRows Rows,
        ProfilePresentation Profiles,
        CollectionPresentation Collection,
        PageNavigation Pages,
        Action<string, Action> OpenExternalUrl,
        Func<Messages.ShareMessageSender> CreateShareSender);

    private readonly Dependencies Ui;

    internal PlaylistDialogs(Dependencies dependencies) => Ui = dependencies;

    internal LibraryDialogContext Initialize()
    {
        var dialogs = new LibraryDialogContext(Ui.Runtime.Api, () => Ui.Identity.User, Ui.Runtime.Demo, () => Ui.Runtime.IsDisposed,
            () => Ui.Runtime.Window!, Ui.Runtime.Run, Ui.Navigation.Status, WindowFeedback.FriendlyError, Ui.Artwork.Loader, Ui.Artwork.Covers, InvalidatePlaylistLibrary, Ui.Runtime.Lifetime.Token);
        Ui.DialogsView.Edits = new(dialogs, new(Ui.LibraryView.State, Ui.Library.Overview, Ui.Navigation.CurrentPage, () => Ui.Navigation.NavigationGeneration,
            Ui.Library.RenderLibrarySection, Ui.Library.RefreshOverviewSections, OnPlaylistDeletedAsync));
        Ui.DialogsView.Editor = new(dialogs, Ui.DialogsView.Edits);
        return dialogs;
    }

    internal void InitializeSharing(LibraryDialogContext dialogs)
    {
        Ui.DialogsView.ShareDialog = CreateShareDialog(dialogs);
    }

    internal void ReleaseDialogs()
    {
        Ui.DialogsView.ShareDialog.Dispose();
        ClosePlaylistPicker();
        Ui.DialogsView.Editor.Dispose();
    }
}
