using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class LibraryPresentation
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        PageLists Lists,
        LikedTrackState LikesState,
        TrackRowState RowState,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        PlaybackSessionState PlaybackState,
        PlaylistDialogState DialogsView,
        LibraryControls LibraryView,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        Func<Task> LoadFollowingAsync,
        Action ResetCollectionActions,
        PlayHandler PlayAsync,
        Func<Task> ToggleAsync,
        Func<Dictionary<Button, LikedTrackTile>, ItemsControl> CreateLikedGrid,
        Func<SoundCloudTrack?, bool> IsCurrentTrack,
        Action RefreshLikedViews,
        Action ShowLibraryTracks,
        Action<double> UpdateLikedGridSize,
        Action<string> CopyText,
        Action ClearHome,
        CreateHomeShelfCardAction CreateHomeShelfCard,
        Func<SoundCloudTrack, Button, Task> PlayHomeTrackAsync,
        Action<UIElement, Func<SoundCloudUser?>> AttachUserLink,
        OpenUserProfileHandler OpenUserProfileAsync,
        Func<SoundCloudTrack, Task> PlayUserTrackAsync,
        Action ResetProfile,
        Action ClearCollectionTrackViews,
        Func<FrameworkElement> PlaylistCollectionPage,
        Action RefreshCollectionTracks,
        Action<LibraryItem?> SetCollectionPresentation,
        Func<CancellationToken> BeginLoad,
        Action<TextBlock, Func<SoundCloudTrack?>> AttachTrackTitle,
        Func<SoundCloudTrack, Task> OpenTrackAsync,
        Action<string?> OpenSoundCloudPage);

    private readonly Dependencies Ui;

    internal LibraryPresentation(Dependencies dependencies) => Ui = dependencies;

    internal readonly Dictionary<Button, LikedTrackTile> LibraryTiles = [];
    internal ItemsControl LibraryGrid { get; private set; } = null!;

    internal FrameworkElement LibraryOverview()
    {
        LibraryGrid = Ui.CreateLikedGrid(LibraryTiles);
        LibraryGrid.Height = Ui.LikesState.LikedArtworkSize + 90;
        OverviewLikesLoadingView = CreateLibraryLoadingView(LibraryGrid, preview: true);
        var overview = new StackPanel().Vertical().Spacing(32).Padding(0, 14).Children(
            OverviewSection(UiText.Get("history.recentlyPlayed"), "recent", Page.LibraryHistory),
            LibraryMixOverview(),
            new StackPanel().Vertical().Spacing(18).Children(
                SectionHeader(LibraryPageState.SectionTitle(Page.LibraryTracks), Ui.ShowLibraryTracks), OverviewLikesLoadingView.Root,
                overviewLikesEmpty = new TextBlock().Text(UiText.Get("library.empty"))
                    .Foreground(ShellAppearance.Muted).FontSize(13).TextWrapping(TextWrapping.Wrap).BindIsVisible(Ui.LibraryView.State.HasTracks, value => !value && !Ui.LibraryView.State.LikesLoading)),
            OverviewSection(LibraryPageState.SectionTitle(Page.LibraryPlaylists), "playlists", Page.LibraryPlaylists),
            OverviewSection(LibraryPageState.SectionTitle(Page.LibraryAlbums), "albums", Page.LibraryAlbums),
            OverviewSection(LibraryPageState.SectionTitle(Page.LibraryStations), "stations", Page.LibraryStations),
            OverviewSection(LibraryPageState.SectionTitle(Page.LibraryFollowing), "following", Page.LibraryFollowing));
        return OverviewScroll = new ScrollViewer().Content(overview).Background(Color.Transparent).BorderThickness(0).Padding(0);
    }

    internal void RefreshLibraryCards()
    {
        Ui.LibraryView.State.HasTracks.Value = Ui.LikesState.Tracks.Count > 0;
        Ui.Lists.SetPageItems(LibraryGrid, Ui.LikesState.Tracks.Take(6), LoadingRowStyle.Card);
        LibraryGrid.Height = Math.Max(1, Math.Ceiling(Math.Min(6, Ui.LikesState.Tracks.Count) / (double)Ui.LikesState.LibraryColumns)) * (Ui.LikesState.LikedArtworkSize + 90);
    }

    internal void UpdateLibraryCardSize(double clientWidth)
    {
        // The track page has its own responsive layout. Reflow the hidden
        // library grids at the current width when their page is shown again.
        if (Ui.Navigation.CurrentPage.Value != Page.Track) Ui.UpdateLikedGridSize(Math.Min(clientWidth, 1440) - 72);
    }
    internal ScrollViewer OverviewScroll { get; private set; } = null!;

    internal void Initialize()
    {
        Catalog = new(Ui.Runtime.Api, Ui.Runtime.Demo, TimeProvider.System, Ui.Runtime.Lifetime.Token);
        Overview = new(Catalog, Ui.Runtime.Api, Ui.Runtime.Demo, () => Ui.Identity.User?.Id,
            items => Ui.Artwork.PrepareCollectionArtworkAsync(items, Ui.Runtime.Lifetime.Token, preview: true), RefreshOverviewSections,
            (key, message) => { if (OverviewSections.TryGetValue(key, out var section)) section.Empty.Text = message; },
            WindowFeedback.FriendlyError, Ui.Runtime.Lifetime.Token);
    }

    internal void DisposeLoadingViews()
    {
        foreach (var view in LibraryLoadingViews) view.Dispose();
    }
}
