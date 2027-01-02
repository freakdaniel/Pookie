using Pookie.App;
using Pookie.SoundCloud;
using Pookie.Localization;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class LibraryPageStateTests
{
    private static readonly SoundCloudTrack First = new() { Id = 1, Title = "First" };
    private static readonly SoundCloudTrack Second = new() { Id = 2, Title = "Second" };
    private static readonly LibraryItem Playlist = new("playlist", "Title", "", null);

    [Fact]
    public void LibraryHeadingsDescribeTheCollectionInsteadOfRepeatingTabNames()
    {
        foreach (var (page, tab) in new[]
        {
            (Page.LibraryTracks, "library.likes"), (Page.LibraryPlaylists, "library.playlists"),
            (Page.LibraryMixes, "library.mixes"), (Page.LibraryAlbums, "library.albums"),
            (Page.LibraryFollowing, "library.following"), (Page.LibraryStations, "library.stations"),
            (Page.LibraryHistory, "header.history")
        })
        {
            var heading = LibraryPageState.SectionTitle(page);
            Assert.NotEqual(UiText.Get(tab), heading);
            Assert.NotEqual(UiText.Get("header.library"), heading);
        }
    }

    [Fact]
    public void FilterKeepsSourcePositionsIncludingDuplicateTracks()
    {
        var state = new LibraryPageState
        {
            Collection = new([LibraryItem.FromTrack(First), LibraryItem.FromTrack(Second), LibraryItem.FromTrack(First)], null),
            CollectionFilter = " firST ",
            LikesFilter = "second"
        };

        Assert.Equal(new[] { 0, 2 }, state.FilteredCollection().Select(row => row.Position));
        Assert.Same(Second, Assert.Single(state.FilteredLikes([First, Second])));
    }

    [Fact]
    public void MetadataRefreshPreservesFilterButAnotherPlaylistResetsIt()
    {
        var state = new LibraryPageState();
        state.Present(Page.LibraryCollection, Playlist);
        state.DescriptionExpanded = true;
        state.CollectionFilter = "first";
        state.Present(Page.LibraryCollection, Playlist with { Title = "Edited" });
        Assert.True(state.DescriptionExpanded);
        Assert.Equal("first", state.CollectionFilter);
        state.Present(Page.LibraryCollection, Playlist with { Key = "other" });
        Assert.False(state.DescriptionExpanded);
        Assert.Empty(state.CollectionFilter);
    }

    [Fact]
    public void HistoryKeepsInputBeforeDebounceAndDoesNotMutateOnPagination()
    {
        var state = new LibraryPageState();
        var initial = new LibraryPage([LibraryItem.FromTrack(First)], "next");
        state.Open(Page.LibraryHistory, new Dictionary<string, LibraryPage> { ["history"] = initial });
        state.Status.Value = "offline";
        state.Retry.Value = true;
        var saved = state.Capture("likes input", "playlist input");

        state.Append(new([LibraryItem.FromTrack(First), LibraryItem.FromTrack(Second)], null));
        Assert.Equal(2, state.Collection!.Items.Length);
        Assert.Null(state.Collection.NextHref);
        state.Open(Page.LibraryAlbums, new Dictionary<string, LibraryPage>());
        state.Restore(saved);
        state.Status.Value = "";
        state.Retry.Value = false;
        state.RestoreStatus(saved);

        Assert.Same(initial, state.Collection);
        Assert.Equal("history", state.Source);
        Assert.Equal("offline", state.Status.Value);
        Assert.True(state.Retry.Value);
        Assert.Equal("likes input", saved.LikesFilter);
        Assert.Equal("playlist input", saved.CollectionFilter);
    }

    [Fact]
    public void OnlyCompletePlaylistCanReplaceRestoredCollection()
    {
        var state = new LibraryPageState { Collection = new([LibraryItem.FromTrack(First)], null) };
        var route = new NavigationRoute(Page.LibraryCollection, Item: Playlist);
        state.Details[Playlist.Key] = new(Playlist, new([Second], "more"));
        state.ApplyLatest(route);
        Assert.Same(First, Assert.Single(state.Collection!.Items).Track);
        state.Details[Playlist.Key] = new(Playlist, new([Second], null));
        state.ApplyLatest(route);
        Assert.Same(Second, Assert.Single(state.Collection.Items).Track);
    }

    [Fact]
    public async Task ClearingOverviewDuringPreparationDoesNotPublishStaleShelves()
    {
        using var http = new HttpClient();
        var api = new SoundCloudWebClient(http);
        var library = new LibraryController(api, true, TimeProvider.System, default);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshes = 0;
        var overview = new LibraryOverview(library, api, true, () => null, _ => gate.Task,
            () => refreshes++, (_, _) => { }, error => error.Message, default);
        var loading = overview.RefreshAsync();
        Assert.Contains("mixes", overview.Pending);
        overview.Clear();
        gate.SetResult();
        await loading;
        Assert.Empty(overview.Pending);
        Assert.Empty(overview.Ready);
        Assert.Equal(1, refreshes);
    }
}
