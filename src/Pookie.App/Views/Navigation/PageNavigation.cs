using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class PageNavigation
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        PageLists Lists,
        SearchPageState SearchState,
        LikedTrackState LikesState,
        TrackRowState RowState,
        WindowSettings Options,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaylistDialogState DialogsView,
        LibraryControls LibraryView,
        CanvasPresentation Canvas,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SettingsPage SettingsView,
        LikesPage Likes,
        SearchPresentation Search,
        HomePresentation Home,
        ProfilePresentation Profiles,
        CollectionPresentation Collection,
        FeedPresentation Feed,
        StudioPage Studio,
        Func<TrackDetailController> GetTrackDetails,
        CloseTopSearchAction CloseTopSearch,
        Action RefreshNavVisuals,
        Func<Task> OpenChatsAsync,
        Func<Task> RefreshChatsAsync);

    private readonly Dependencies Ui;

    internal PageNavigation(Dependencies dependencies) => Ui = dependencies;

    internal StudioPage Studio => Ui.Studio;

    internal CancellationToken BeginLoad()
    {
        if (Ui.Navigation.CurrentPage.Value is Page.Home or Page.Feed) Ui.Navigation.HomeLoadingView.SetLoading(true);
        Ui.Navigation.Status.Value = UiText.Get("common.loading");
        return Ui.Navigation.History.RenewLoad();
    }

    internal void Initialize()
    {
        Ui.Navigation.History = new(new(Page.Home), (left, right) => left.Matches(right), Ui.Runtime.Lifetime.Token);
        Ui.Navigation.PageCoordinator = CreatePageCoordinator();
    }
}
