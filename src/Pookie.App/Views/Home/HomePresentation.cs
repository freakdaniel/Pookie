using Pookie.App.Home;
using Pookie.SoundCloud;

namespace Pookie.App;

internal delegate void SetChartQueueAction(CollectionDetail chart, SoundCloudTrack track, string? filter = null);
internal delegate CollectionCardView CreateHomeShelfCardAction(LibraryItem item, bool responsive = false);

internal sealed partial class HomePresentation
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        SearchPageState SearchState,
        LikedTrackState LikesState,
        TrackRowState RowState,
        WindowSettings Options,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        LibraryControls LibraryView,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SocialActions Social,
        PlaybackCoordinator Playback,
        LikesPage Likes,
        TrackRows Rows,
        SearchPresentation Search,
        Func<long> GetFeedFollowingRevision);

    private readonly Dependencies Ui;

    internal HomePresentation(Dependencies dependencies) => Ui = dependencies;

    internal void Initialize()
    {
        HomeController = new(Ui.Runtime.Api, Ui.Library.Catalog, TimeProvider.System);
    }

    internal void StopHome()
    {
        CancelHomeChartRequest();
        HomeMix?.Carousel.SetMotionActive(false);
    }

    internal void ReflowRecommendations()
    {
        if (HomeSections.FirstOrDefault(section => section.Key == "recommendations") is { } discovery)
            BindHomeSectionItems(discovery);
    }

    internal void InvalidateHome() => HomeController.Invalidate();
}
