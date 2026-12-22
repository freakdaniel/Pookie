using Aprillz.MewUI.Controls;
using Aprillz.MewUI;

namespace Pookie.App;

internal delegate void CloseTopSearchAction(bool clear);

internal sealed partial class ShellLayout
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        SearchPageState SearchState,
        WindowSettings Options,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        PlaylistDialogState DialogsView,
        LibraryControls LibraryView,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SettingsPage SettingsView,
        SocialActions Social,
        PlaybackCoordinator Playback,
        LikesPage Likes,
        SearchPresentation Search,
        HomePresentation Home,
        ProfilePresentation Profiles,
        CollectionPresentation Collection,
        FeedPresentation Feed,
        PageNavigation Pages,
        PlaylistDialogs Dialogs,
        AccountSession Account,
        TrackPageHost Track,
        PlayerPresentation Player,
        StartupPresentation Splash,
        Func<ChatPageController> GetChatPage);

    private readonly Dependencies Ui;

    internal ShellLayout(Dependencies dependencies) => Ui = dependencies;

    internal Button ProfileButton { get; private set; } = null!;
    internal Button SettingsButton { get; private set; } = null!;

    internal void CreateMenus()
    {
        Ui.ShellControls.Menus = new(() => Ui.Runtime.Window!, Ui.Queue.QueueOpen, () => Ui.GetChatPage()!.Composer.CloseAttachMenu());
    }

    internal void BuildWindow()
    {
        Ui.Runtime.Window = new Window().Title("Pookie")
            .Icon(IconSource.FromResource(typeof(ShellLayout).Assembly, "Pookie.App.Assets.Branding.app-icon.ico"))
            .Resizable(ShellAppearance.DefaultWindowWidth, 840, minWidth: 1000, minHeight: 680).StartCenterScreen()
            .Padding(0).Background(ShellAppearance.Surface).StyleSheet(PopupAppearance.CreateStyles())
            .Content(Layout());
    }

    internal void InitializeTooltips()
    {
        Ui.ShellControls.TooltipLayer = new MaterialTooltipLayer(Ui.Runtime.Window);
        Ui.ShellControls.TooltipLayer.PreparePresentation = Ui.DialogsView.ShareDialog.PrepareTooltipAsync;
        Ui.ShellControls.TooltipLayer.PresentationEnded = () =>
        {
            if (!Ui.ShellControls.TooltipLayer.IsVisible && !Ui.ShellControls.TooltipLayer.Preparing) Ui.DialogsView.ShareDialog.ResumeFromTooltip();
        };
    }

    internal void ReleaseInput()
    {
        SearchInput?.Dispose();
        Ui.ShellControls.WindowClipboard?.Dispose();
        ClipboardTimer?.Dispose();
    }
}
