using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class LikesPage : IDisposable
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        PageLists Lists,
        SearchPageState SearchState,
        LikedTrackState LikesState,
        TrackRowState RowState,
        WindowNavigation Navigation,
        PlaybackSessionState PlaybackState,
        LibraryControls LibraryView,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SocialActions Social,
        PlaybackCoordinator Playback,
        BindCompactTrackRowAction BindCompactTrackRow,
        CreateCompactTrackRowAction CreateCompactTrackRow,
        Func<ItemsControl> CreateLikedList,
        RefreshLikedRowsAction RefreshLikedRows,
        Action ReflowRecommendations,
        Action RefreshHomeMixPlayback,
        Action<UIElement, Func<SoundCloudUser?>> AttachUserLink,
        Action RefreshUserProfilePlayback,
        Func<bool> GetLibraryPointerPaused,
        Func<CancellationToken> BeginLoad,
        Action CheckPageEnd,
        Action<bool> RefreshPaginationSkeletons,
        Action<double> RestoreNavigationScroll,
        Action<TextBlock, Func<SoundCloudTrack?>> AttachTrackTitle,
        Func<SoundCloudTrack, Task> OpenTrackAsync,
        Action RefreshNavVisuals);

    private readonly Dependencies Ui;

    internal LikesPage(Dependencies dependencies) => Ui = dependencies;

    internal Task LikesAsync(bool showAll = false) => Ui.Navigation.PageCoordinator.LoadAsync(new(showAll ? Page.LibraryTracks : Page.Library), async _ =>
    {
        Ui.Navigation.Eyebrow.Value = UiText.Get("library.eyebrow"); Ui.Navigation.Heading.Value = UiText.Get("library.myLikes");
        if (Ui.Runtime.Demo) { Ui.Library.RefreshLibraryCards(); Ui.Navigation.Status.Value = UiText.Get("demo.library.description"); return; }
        if (Ui.Identity.User == null) { Ui.BeginLoad(); ReplaceTracks(new([], null)); Ui.Library.RefreshLibraryCards(); Ui.Navigation.Status.Value = UiText.Get("auth.required.libraryProfileHint"); return; }
        var token = Ui.BeginLoad();
        Ui.Library.SetLikesLoading(Ui.LibraryView.State.Likes == null);
        if (!showAll) Ui.Runtime.Run(Ui.Library.Overview.RefreshAsync);
        if (Ui.LibraryView.State.Likes != null) ReplaceTracks(Ui.LibraryView.State.Likes);
        else ReplaceTracks(new([], null));
        Ui.Library.RefreshLibraryCards();
        var userId = Ui.Identity.User.Id;
        long revision;
        TrackPage result;
        do
        {
            revision = Ui.Social.ConfirmedLikeRevision;
            result = await Ui.Runtime.Api.GetLikesAsync(userId, token);
            await Ui.Artwork.PrepareTrackArtworkAsync(result.Tracks, token, preview: !showAll, mode: showAll ? Ui.LibraryView.State.LikesMode.Value : TrackViewMode.Cards);
            token.ThrowIfCancellationRequested();
        } while (revision != Ui.Social.ConfirmedLikeRevision);
        Ui.LibraryView.State.Likes = result;
        ReplaceTracks(result);
        Ui.Social.LikedIds.UnionWith(result.Tracks.Select(t => t.Id));
        Ui.Social.UpdateLikeState();
        Ui.Library.RefreshLibraryCards();
        Ui.Navigation.Status.Value = UiText.Get("likes.library.description");
        Ui.Library.RefreshOverviewSections();
    });

    internal async Task MoreAsync()
    {
        if (!Ui.Identity.CanUseWorkspace) return;
        if (Ui.LikesState.NextHref == null) return;
        Ui.LibraryView.State.LikesError.Value = "";
        var target = Ui.LikesState.NextHref;
        var generation = Ui.Navigation.NavigationGeneration;
        var session = Ui.Runtime.Api.Session;
        var token = Ui.Navigation.History.Token;
        TrackPage result;
        long revision;
        do
        {
            revision = Ui.Social.ConfirmedLikeRevision;
            result = await Ui.Runtime.Api.GetNextPageAsync(target, token);
            token.ThrowIfCancellationRequested();
            if (Ui.Runtime.IsDisposed || generation != Ui.Navigation.NavigationGeneration || Ui.Runtime.Api.Session != session || Ui.LikesState.NextHref != target) return;
        } while (revision != Ui.Social.ConfirmedLikeRevision && Ui.Navigation.CurrentPage.Value == Page.LibraryTracks);
        var ids = Ui.LikesState.Tracks.Select(t => t.Id).ToHashSet();
        Ui.LikesState.Tracks.AddRange(result.Tracks.Where(t => ids.Add(t.Id)));
        Ui.LikesState.NextHref = result.NextHref;
        RefreshList();
    }

    internal void ReplaceTracks(TrackPage page) { Ui.LikesState.Tracks.Clear(); Ui.LikesState.Tracks.AddRange(page.Tracks); Ui.LikesState.NextHref = page.NextHref; RefreshList(); }

    private void RefreshList()
    {
        Ui.Lists.SetPageItems(Ui.RowState.TrackList, Ui.LikesState.Tracks, LoadingRowStyle.Compact);
        if (!Ui.LibraryView.State.LikesLoading && Ui.Navigation.CurrentPage.Value is (Page.Library or Page.LibraryTracks)) Ui.LibraryView.State.Likes = new(Ui.LikesState.Tracks.ToArray(), Ui.LikesState.NextHref);
        RefreshLikedViews();
    }

    private static TextBlock LikedSectionTitle() => new TextBlock().Text(LibraryPageState.SectionTitle(Page.LibraryTracks)).FontSize(22).Bold().CenterVertical();

    internal void ShowLibraryTracks()
    {
        if (!Ui.Runtime.Demo && Ui.Identity.User != null && Ui.LibraryView.State.Likes == null) { Ui.Runtime.Run(() => LikesAsync(true)); return; }
        Ui.LibraryView.State.LikesError.Value = "";
        Ui.Navigation.PageCoordinator.Begin(new(Page.LibraryTracks));
        if (Ui.LibraryView.State.Likes != null) ReplaceTracks(Ui.LibraryView.State.Likes);
        Ui.RefreshNavVisuals();
        Ui.Navigation.Eyebrow.Value = UiText.Get("library.collection.eyebrow");
        Ui.Navigation.Heading.Value = LibraryPageState.SectionTitle(Page.LibraryTracks);
        RefreshLikedViews();
        Ui.RestoreNavigationScroll(0);
    }

    internal void SelectLibraryTrack(SoundCloudTrack track)
    {
        Ui.LibraryView.State.LikesError.Value = "";
        if (IsCurrentTrack(track)) { Ui.Runtime.Run(Ui.Playback.ToggleAsync); return; }
        Ui.Queue.SetQueue(track);
        Ui.Runtime.Run(() => Ui.Playback.PlayAsync(track));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        LikedFilterDebounce.Dispose();
    }
}
