using Pookie.SoundCloud;

namespace Pookie.App.Home;

/// <summary>Loads independent Home sections and publishes partial results for the current visit only.</summary>
internal sealed class HomeController(SoundCloudWebClient api, LibraryController library, TimeProvider clock)
{
    private readonly HashSet<string> pending = [], errors = [];
    private DateTimeOffset loadedAt;
    private long generation;

    internal WebSession? Session { get; private set; }
    internal HomeContent? Content { get; private set; }
    internal IReadOnlySet<string> Pending => pending;
    internal IReadOnlySet<string> Errors => errors;
    internal int? LikesCount { get; private set; }
    internal SoundCloudTrack[] LikesPreview { get; private set; } = [];
    internal bool Fresh => Session == api.Session && Content != null && clock.GetUtcNow() - loadedAt < TimeSpan.FromMinutes(10);

    internal void ShowDemo(IEnumerable<SoundCloudTrack> tracks) =>
        Content ??= new(tracks.Take(6).Select(LibraryItem.FromTrack).ToArray(), [], [], []);

    internal void RefreshRecent()
    {
        if (Content != null) Content = HomeRecommendations.RefreshRecent(Content, library.Recent);
    }

    internal void Invalidate() => loadedAt = default;

    internal void Leave()
    {
        ++generation;
        pending.Clear();
    }

    internal void Clear()
    {
        Leave();
        Session = null;
        Content = null;
        LikesCount = null;
        LikesPreview = [];
        errors.Clear();
        Invalidate();
    }

    internal LibraryItem[] Items(string key) => Content == null ? [] : key switch
    {
        "recent" => Content.Recent, "recommendations" => Content.Recommendations,
        "releases" => Content.Releases, "mixes" => Content.Discover?.Mixes ?? [],
        "made-for-you" => Content.Discover?.MadeForYou ?? [], "trends" => Content.Discover?.Trending ?? [],
        "buzzing" => Content.Buzzing ?? [], _ => []
    };

    internal async Task LoadAsync(long userId, TrackPage? cachedLikes, Func<Task<HashSet<long>>> loadLikedIds,
        Action<HashSet<long>> followingLoaded, Action<SoundCloudDiscoverShelves> mixesLoaded,
        Action<bool> render, CancellationToken token)
    {
        if (api.Session is not { } session) { Clear(); return; }
        if (Session != session) Clear();
        Session = session;
        var request = ++generation;
        var historyRevision = library.HistoryRevision;
        var previous = Content;
        bool Current() => request == generation && !token.IsCancellationRequested && api.Session == session;
        pending.UnionWith(["recent", "recommendations", "releases", "mixes", "made-for-you", "trends"]);
        errors.Clear();
        render(false);
        LibraryItem[] recent = [], history = [];
        SoundCloudDiscoverShelves? discover = null;
        SoundCloudTrack[] likes = [], seeds = [], feed = [];
        TrackPage[] related = [];
        HashSet<long> following = [];
        HashSet<long> knownLikes = [];
        void Update(params string[] sections)
        {
            if (!Current()) return;
            pending.ExceptWith(sections);
            var content = HomeRecommendations.Build(library.Recent.Concat(recent).ToArray(), history, likes, seeds, related, feed, following, clock.GetUtcNow(), knownLikes);
            content = content with
            {
                Discover = discover ?? (previous?.Discover is { Trending.Length: > 0 } cached ? new([], [], cached.Trending) : null)
            };
            Content = previous == null ? content : content with
            {
                Recent = pending.Contains("recent") ? previous.Recent : content.Recent,
                Recommendations = pending.Contains("recommendations") ? previous.Recommendations : content.Recommendations,
                Releases = pending.Contains("releases") ? previous.Releases : content.Releases,
                Buzzing = previous.Buzzing,
                Discover = pending.Contains("mixes") ? previous.Discover : content.Discover,
                Seeds = pending.Contains("recommendations") ? previous.Seeds : content.Seeds
            };
            render(discover != null && sections.Contains("trends"));
        }
        async Task<T> Read<T>(string section, Func<Task<T>> fetch, T fallback)
        {
            try { return await fetch(); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (SoundCloudException error) when (error.SessionRejected) { throw; }
            catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or OperationCanceledException or NotSupportedException)
            {
                if (Current()) errors.Add(section);
                Pookie.Logging.AppLog.For("Pookie.Home").Debug("Не удалось загрузить секцию {Section} ({ErrorType})", section, error.GetType().Name);
                return fallback;
            }
        }
        async Task<LibraryPage> ReadForLibraryAsync(string source)
        {
            var result = await api.GetLibraryAsync(source, userId, token);
            if (Current()) library.AcceptHomePage(source, result, historyRevision);
            return result;
        }
        var recentTask = Read("recent", () => ReadForLibraryAsync("recent"), new LibraryPage([], null));
        var historyTask = Read("recommendations", () => ReadForLibraryAsync("history"), new LibraryPage([], null));
        var likesTask = Read("recommendations", () => cachedLikes != null ? Task.FromResult(cachedLikes) : api.GetLikesAsync(userId, token), new TrackPage([], null));
        var knownLikesTask = Read("recommendations", loadLikedIds, new HashSet<long>());
        async Task Recent()
        {
            recent = (await recentTask).Items; history = (await historyTask).Items;
            Update("recent");
        }
        async Task Recommendations()
        {
            likes = (await likesTask).Tracks; history = (await historyTask).Items;
            knownLikes = await knownLikesTask;
            if (!Current()) return;
            LikesCount = errors.Contains("recommendations") ? null : knownLikes.Count;
            LikesPreview = likes;
            seeds = HomeRecommendations.Seeds(likes, history);
            related = await Task.WhenAll(seeds.Select(track => Read("recommendations", () => api.GetRelatedTracksAsync(track.Id, token), new TrackPage([], null))));
            Update("recommendations");
        }
        async Task Releases()
        {
            var feedTask = Read("releases", () => api.GetFeedAsync(token), new TrackPage([], null));
            var homeFollowingTask = Read("releases", async () =>
            {
                var ids = await api.GetFollowingIdsAsync(userId, token);
                if (Current()) followingLoaded(ids);
                return ids;
            }, new HashSet<long>());
            await Task.WhenAll(feedTask, homeFollowingTask);
            feed = (await feedTask).Tracks; following = await homeFollowingTask; Update("releases");
        }
        async Task Discover()
        {
            discover = await Read<SoundCloudDiscoverShelves?>("mixes", async () => await api.GetDiscoverShelvesAsync(userId, token), null);
            if (Current() && discover != null) mixesLoaded(discover);
            Update("mixes", "made-for-you", "trends");
        }
        await Task.WhenAll(Recent(), Recommendations(), Releases(), Discover());
        if (!Current()) return;
        if (Items("recommendations").Length == 0 && Items("releases").Length == 0 &&
            Items("mixes").Length == 0 && Items("made-for-you").Length == 0)
        {
            pending.Add("buzzing");
            Content = Content! with { Buzzing = previous?.Buzzing ?? [] };
            render(false);
            var playlists = await Read("buzzing", () => api.GetBuzzingPlaylistsAsync(token), Content.Buzzing);
            if (!Current()) return;
            Content = Content! with { Buzzing = playlists };
        }
        else Content = Content! with { Buzzing = null };
        loadedAt = errors.Count == 0 && historyRevision == library.HistoryRevision ? clock.GetUtcNow() : default;
        pending.Clear();
        render(false);
    }
}
