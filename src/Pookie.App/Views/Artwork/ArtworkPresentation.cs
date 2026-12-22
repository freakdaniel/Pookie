using Aprillz.MewUI.Controls;
using Aprillz.MewUI;

namespace Pookie.App;

internal sealed partial class ArtworkPresentation
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        LikedTrackState LikesState,
        TrackRowState RowState,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        CollectionViewState CollectionView,
        PlaylistDialogState DialogsView,
        LibraryControls LibraryView,
        CanvasPresentation Canvas,
        Action<string> CopyText,
        Func<HomeMixView> GetHomeMix,
        Func<TrackDetailController> GetTrackDetails,
        Func<bool> TrackScrollInMotion,
        Func<ChatMediaViewer> GetViewer);

    private readonly Dependencies Ui;

    internal ArtworkPresentation(Dependencies dependencies) => Ui = dependencies;

    internal ArtworkLoader Loader { get; private set; } = null!;
    internal ArtworkPresenter Covers { get; private set; } = null!;
    internal ArtworkContextMenu ArtworkMenu { get; private set; } = null!;
    internal Image ProfileAvatar { get; private set; } = null!;
    internal readonly Image ProfileMenuAvatar = new Image().Width(44).Height(44).StretchMode(Stretch.UniformToFill);

    internal void Initialize()
    {
        Loader = new(Ui.Runtime.Http, Ui.Runtime.ImageDiskCache, Ui.Runtime.Lifetime.Token, () => Ui.Runtime.Window!.DpiScale, () => Ui.Runtime.IsDisposed);
        Covers = new(Loader, () => Ui.CollectionView.PlaybackViewportMoving);
    }

    internal void InitializeMenu()
    {
        ArtworkMenu = new(() => Ui.Runtime.Window!, (image, owner) => Ui.GetViewer()!.OpenArtwork(image.Source, image.Title, owner, image.Link),
            source => Ui.Runtime.Run(() => CopyArtworkAsync(source)), Ui.CopyText, image => Ui.Runtime.Run(() => SaveArtworkAsAsync(image)));
    }

    internal void InitializeAvatar()
    {
        ProfileAvatar = new Image().Width(30).Height(30).StretchMode(Stretch.UniformToFill);
    }

    internal void DisposeBackdrops(UserProfileHeader header)
    {
        CollectionGlass?.Dispose();
        if (UserHeaderGlass == null) return;
        header.BackgroundChanged -= UserHeaderGlass.Invalidate;
        UserHeaderGlass.Dispose();
    }
}
