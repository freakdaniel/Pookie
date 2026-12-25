using Pookie.App;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class PageCoordinatorTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock clock = new();
    private readonly NavigationController<NavigationRoute, NavigationSnapshot> history =
        new(new(Page.Home), (a, b) => a.Matches(b), default);
    private readonly List<string> events = [];
    private readonly PageCoordinator pages;
    private double offset;
    private bool enabled = true;

    public PageCoordinatorTests()
    {
        Task Record(string value)
        {
            events.Add(value);
            return Task.CompletedTask;
        }

        PageDestinations destinations = new(
            () => Record("home"), () => Record("feed"), () => Record("chats"), () => SettingsSection.General,
            section => Record(section.ToString()), all => Record($"likes {all}"), () => events.Add("tracks"),
            section => Record(section.ToString()), item => Record(item.Key),
            (text, section) => Record($"search {text} {section}"),
            (track, section, chart) => Record($"track {track.Id} {section} {chart?.Filter}"),
            (user, section) => Record($"user {user.Id} {section}"), () => Record("studio"));
        pages = new(history, destinations, () => enabled, () => false,
            () => new(new([], null), "", "", "", new(null, "", "", "", false, "", ""), offset, null, null, null, false),
            (page, _) => events.Add($"activate {page}"), value => events.Add($"scroll {value}"),
            (page, _) => events.Add($"failed {page}"), page => events.Add($"finish {page}"),
            (route, _) => events.Add($"restore {route.Page}"),
            (route, _) => Record($"refresh {route.Page}"), clock);
    }

    [Fact]
    public async Task StudioHasItsOwnDestinationAndRestoresHistory()
    {
        await pages.OpenAsync(Page.Studio);
        Assert.Contains("studio", events);
        await pages.LoadAsync(new(Page.Studio), _ => Task.CompletedTask);
        await pages.LoadAsync(new(Page.Library), _ => Task.CompletedTask);
        await pages.MoveAsync(-1);
        Assert.Contains("restore Studio", events);
        Assert.False(NavigationRoute.IsCollectionPage(Page.Studio));
    }

    [Fact]
    public async Task SupersededLoadCannotReportAnErrorOrDismissCurrentSpinner()
    {
        var old = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var latest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = pages.LoadAsync(new(Page.Search, Search: "a"), _ => old.Task);
        var token = history.Token;
        var second = pages.LoadAsync(new(Page.Search, Search: "b"), _ => latest.Task);
        Assert.True(token.IsCancellationRequested);
        old.SetException(new IOException("old response"));
        await first;
        Assert.True(history.Current.Pending);
        Assert.Equal(new[] { "activate Search", "scroll 0", "activate Search", "scroll 0" }, events);
        latest.SetResult();
        await second;
        Assert.Equal("finish Search", events.Last());
        Assert.False(history.Current.Pending);
    }

    [Fact]
    public async Task CurrentFailureReportsAndClearsPendingBeforeRethrow()
    {
        await Assert.ThrowsAsync<IOException>(() => pages.LoadAsync(new(Page.LibraryAlbums),
            _ => Task.FromException(new IOException("unavailable"))));
        Assert.False(history.Current.Pending);
        Assert.Equal(new[] { "activate LibraryAlbums", "scroll 0", "failed LibraryAlbums", "finish LibraryAlbums" }, events);
    }

    [Fact]
    public async Task BackRestoresContentBeforeScrollAndReloadsOnlyInterruptedSearch()
    {
        offset = 182;
        pages.Begin(new(Page.Search, Search: "query", Section: SearchSection.People), pending: true);
        events.Clear();
        await pages.MoveAsync(-1);
        Assert.Equal(new[] { "activate Home", "restore Home", "scroll 182", "refresh Home" }, events);
        events.Clear();
        await pages.MoveAsync(1);
        Assert.Equal(new[] { "activate Search", "search query People" }, events);
        Assert.Equal(2, history.History.Count);
    }

    [Fact]
    public async Task BlockedWorkspaceIgnoresNewRoutesAndHistoryCommands()
    {
        pages.Begin(new(Page.Settings));
        enabled = false;
        events.Clear();
        await pages.OpenAsync(Page.Feed);
        await pages.MoveAsync(-1);
        await pages.LoadAsync(new(Page.Chats), _ => throw new InvalidOperationException());
        Assert.Empty(events);
        Assert.Equal(Page.Settings, history.Current.Route.Page);
    }

    [Fact]
    public async Task ReloadKeepsOriginalSettingsSectionAndTrackOrigin()
    {
        var track = new SoundCloudTrack { Id = 91, Title = "track" };
        var chart = new CollectionDetail(LibraryItem.FromTrack(track), new([track], null));
        var route = new NavigationRoute(Page.Track, Track: track, TrackSection: TrackSection.Related)
            { OriginChart = new(chart, "dance") };
        Assert.False(route.Matches(route with { OriginChart = new(chart, "rock") }));
        pages.Begin(new(Page.Settings, SettingsSection: SettingsSection.Chats), pending: true);
        pages.Begin(route, pending: true);
        events.Clear();
        await pages.MoveAsync(-1);
        await pages.MoveAsync(1);
        Assert.Equal(new[] { "activate Settings", "Chats", "activate Track", "track 91 Related dance" }, events);
    }

    [Fact]
    public void FeedRefreshKeepsFreshnessAndRetryWindowsSeparate()
    {
        var checkedAt = clock.Now;
        clock.Now = checkedAt.AddSeconds(119);
        Assert.False(pages.TryRefreshFeed(checkedAt));
        clock.Now = checkedAt.AddMinutes(2);
        Assert.True(pages.TryRefreshFeed(checkedAt));
        clock.Now = clock.Now.AddSeconds(29);
        Assert.False(pages.TryRefreshFeed(checkedAt));
        clock.Now = clock.Now.AddSeconds(1);
        Assert.True(pages.TryRefreshFeed(checkedAt));
    }

    public void Dispose() => history.Dispose();
}
