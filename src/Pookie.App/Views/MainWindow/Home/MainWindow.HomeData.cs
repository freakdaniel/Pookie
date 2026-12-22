using Pookie.Localization;
using Pookie.App.Home;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private Task NavigateHomeAsync(bool force = false) => NavigateRouteAsync(new(Page.Home), _ => LoadHomeAsync(force));

    private async Task LoadHomeAsync(bool force = false)
    {
        heading.Value = UiText.Get("header.home"); eyebrow.Value = ""; status.Value = "";
        if (demo)
        {
            homeContent ??= new(tracks.Take(6).Select(LibraryItem.FromTrack).ToArray(), [], [], []);
            RenderHome(); return;
        }
        if (api.Session is not { } session || me is not { } user) { ClearHome(); return; }
        if (homeSession != session) ClearHome();
        homeSession = session;
        if (!force && homeContent != null && DateTimeOffset.UtcNow - homeLoadedAt < TimeSpan.FromMinutes(10)) { RefreshCachedHome(); return; }
        var token = loading!.Token; var generation = navigationGeneration;
        var historyRevision = playbackHistoryRevision;
        var previous = homeContent;
        bool Current() => !disposed && !token.IsCancellationRequested && generation == navigationGeneration && api.Session == session && page.Value == Page.Home;
        homePending.UnionWith(["recent", "recommendations", "releases", "mixes", "made-for-you", "trends"]); homeErrors.Clear(); RenderHome();
        LibraryItem[] recent = [], history = [];
        SoundCloudDiscoverShelves? discover = null;
        SoundCloudTrack[] likes = [], seeds = [], feed = [];
        TrackPage[] related = [];
        HashSet<long> following = [];
        HashSet<long> knownLikes = [];
        void Update(params string[] sections)
        {
            if (!Current()) return;
            homePending.ExceptWith(sections);
            var content = HomeRecommendations.Build(localRecent.Concat(recent).ToArray(), history, likes, seeds, related, feed, following, DateTimeOffset.UtcNow, knownLikes);
            content = content with
            {
                Discover = discover ?? (previous?.Discover is { Trending.Length: > 0 } cached ? new([], [], cached.Trending) : null)
            };
            homeContent = previous == null ? content : content with
            {
                Recent = homePending.Contains("recent") ? previous.Recent : content.Recent,
                Recommendations = homePending.Contains("recommendations") ? previous.Recommendations : content.Recommendations,
                Releases = homePending.Contains("releases") ? previous.Releases : content.Releases,
                Buzzing = previous.Buzzing,
                Discover = homePending.Contains("mixes") ? previous.Discover : content.Discover,
                Seeds = homePending.Contains("recommendations") ? previous.Seeds : content.Seeds
            };
            RenderHome(refreshChart: discover != null && sections.Contains("trends"));
        }
        async Task<T> Read<T>(string section, Func<Task<T>> fetch, T fallback)
        {
            try { return await fetch(); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (SoundCloudException error) when (error.SessionRejected) { throw; }
            catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or OperationCanceledException or NotSupportedException)
            {
                if (Current()) homeErrors.Add(section);
                Pookie.Logging.AppLog.For("Pookie.Home").Debug("Не удалось загрузить секцию {Section} ({ErrorType})", section, error.GetType().Name);
                return fallback;
            }
        }
        async Task<LibraryPage> ReadForLibraryAsync(string source)
        {
            var result = await api.GetLibraryAsync(source, user.Id, token);
            // Share only a fresh first page. Never replace an expanded or invalidated library window.
            if (Current() && historyRevision == playbackHistoryRevision && !staleLibrarySources.Contains(source) && !libraryLoads.ContainsKey(source) &&
                libraryPageDepth.GetValueOrDefault(source, 1) == 1)
            {
                libraryPages[source] = result;
                libraryLoadedAt[source] = DateTimeOffset.UtcNow;
            }
            return result;
        }
        var recentTask = Read("recent", () => ReadForLibraryAsync("recent"), new LibraryPage([], null));
        var historyTask = Read("recommendations", () => ReadForLibraryAsync("history"), new LibraryPage([], null));
        var likesTask = Read("recommendations", () => libraryLikes != null && !force ? Task.FromResult(libraryLikes) : api.GetLikesAsync(user.Id, token), new TrackPage([], null));
        async Task<HashSet<long>> KnownLikes()
        {
            if (force) likedIdsReady = false;
            await LoadLikedIdsAsync().WaitAsync(token);
            return new(likedIds);
        }
        var knownLikesTask = Read("recommendations", KnownLikes, new HashSet<long>());
        async Task Recent()
        {
            recent = (await recentTask).Items; history = (await historyTask).Items;
            Update("recent");
        }
        async Task Recommendations()
        {
            likes = (await likesTask).Tracks; history = (await historyTask).Items;
            knownLikes = await knownLikesTask;
            if (Current()) { homeLikesCount = homeErrors.Contains("recommendations") ? null : knownLikes.Count; homeLikesPreview = likes; }
            seeds = HomeRecommendations.Seeds(likes, history);
            related = await Task.WhenAll(seeds.Select(track => Read("recommendations", () => api.GetRelatedTracksAsync(track.Id, token), new TrackPage([], null))));
            Update("recommendations");
        }
        async Task Releases()
        {
            var feedTask = Read("releases", () => api.GetFeedAsync(token), new TrackPage([], null));
            var revision = feedFollowingRevision;
            var homeFollowingTask = Read("releases", async () =>
            {
                var ids = await api.GetFollowingIdsAsync(user.Id, token);
                if (Current() && revision == feedFollowingRevision && followingTask is not { IsCompleted: false })
                    ApplyFollowingIds(session, ids);
                return ids;
            }, new HashSet<long>());
            await Task.WhenAll(feedTask, homeFollowingTask);
            feed = (await feedTask).Tracks; following = await homeFollowingTask; Update("releases");
        }
        async Task Discover()
        {
            discover = await Read<SoundCloudDiscoverShelves?>("mixes", async () => await api.GetDiscoverShelvesAsync(user.Id, token), null);
            if (Current() && discover != null) CachePersonalMixes(discover);
            Update("mixes", "made-for-you", "trends");
        }
        await Task.WhenAll(Recent(), Recommendations(), Releases(), Discover());
        if (!Current()) return;
        if (HomeItems("recommendations").Length == 0 && HomeItems("releases").Length == 0 &&
            HomeItems("mixes").Length == 0 && HomeItems("made-for-you").Length == 0)
        {
            homePending.Add("buzzing");
            homeContent = homeContent! with { Buzzing = previous?.Buzzing ?? [] };
            RenderHome();
            var playlists = await Read("buzzing", () => api.GetBuzzingPlaylistsAsync(token), homeContent.Buzzing);
            if (!Current()) return;
            homeContent = homeContent! with { Buzzing = playlists };
        }
        else homeContent = homeContent! with { Buzzing = null };
        homeLoadedAt = homeErrors.Count == 0 && historyRevision == playbackHistoryRevision ? DateTimeOffset.UtcNow : default;
        homePending.Clear(); RenderHome();
    }
}
