using System.Text.Json;
using Pookie.App;
using Pookie.App.Auth;
using Pookie.App.Browser;
using Pookie.App.Home;
using Pookie.App.Messages;
using Pookie.App.Playback;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

// These scenarios deliberately run without MainWindow, dispatcher timers or a website.
public sealed class ControllerTests
{
    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(ticks);
        internal void Advance(double seconds) => ticks += TimeSpan.FromSeconds(seconds).Ticks;
    }

    private static WebSession Account(long user = 42) =>
        new("fixture", "fixture-token-" + user, "Fixture/1") { VerifiedUserId = user };

    private sealed class Transport : ISoundCloudTransport
    {
        internal readonly List<(long Track, string? Context)> Plays = [];
        internal int Reads;
        internal TaskCompletionSource? Hold;
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken token) =>
            throw new NotSupportedException();

        public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken token)
        {
            Interlocked.Increment(ref Reads);
            if (Hold != null) await Hold.Task;
            return JsonDocument.Parse("""{"collection":[]}""");
        }

        public async Task RecordPlaybackAsync(long trackId, string? contextUrn, CancellationToken token)
        {
            Plays.Add((trackId, contextUrn));
            if (Hold != null) await Hold.Task;
        }
    }

    [Fact]
    public void PollingSharesOneDeadlineAndRenewsCancelledReads()
    {
        var clock = new Clock();
        using var poll = new ChatPollingService(clock);
        Assert.True(poll.Due);
        Assert.False(ChatPollingService.Allowed(false, false));
        Assert.True(ChatPollingService.Allowed(false, true));
        Assert.True(ChatPollingService.Allowed(true, false));
        poll.Started(false);
        clock.Advance(14);
        Assert.False(poll.Due);
        clock.Advance(1);
        Assert.True(poll.Due);
        poll.Started(true);
        clock.Advance(2);
        Assert.True(poll.Due);
        poll.Failed(new SoundCloudException("rate limited", 429));
        clock.Advance(59);
        Assert.False(poll.Due);
        clock.Advance(1);
        Assert.True(poll.Due);
        var previous = poll.Token(default);
        poll.Cancel();
        Assert.True(previous.IsCancellationRequested);
        Assert.False(poll.Token(default).IsCancellationRequested);
    }

    [Fact]
    public async Task PlaybackCountsAudibleTimeOnceAndIgnoresSeekAndLateAccountResponse()
    {
        using var http = new HttpClient();
        var transport = new Transport { Hold = new() };
        var api = new SoundCloudWebClient(http) { Session = Account(), Transport = transport };
        var clock = new Clock();
        var history = new PlaybackHistoryService(api, clock);
        history.Begin(true, "soundcloud:playlists:7");
        Assert.Null(history.Poll(9, 0, true, default));
        clock.Advance(1);
        Assert.Null(history.Poll(9, 90, true, default));
        clock.Advance(2);
        Assert.Null(history.Poll(9, 92, false, default));
        clock.Advance(1);
        Assert.Null(history.Poll(9, 93, true, default));
        clock.Advance(1);
        var pending = history.Poll(9, 94, true, default);
        Assert.NotNull(pending);
        Assert.Null(history.Poll(9, 95, true, default));
        api.Session = Account(43);
        transport.Hold.SetResult();
        Assert.Equal(PlaybackHistoryService.Outcome.Ignored, await pending);
        Assert.Equal((9L, "soundcloud:playlists:7"), Assert.Single(transport.Plays));
        history.Begin(true, null);
        history.Disable();
        Assert.False(history.IsPending);
        Assert.Null(history.Poll(9, 96, true, default));
    }

    [Fact]
    public async Task LibraryCoalescesReadsAndRejectsLateHomeAndAccountResults()
    {
        using var http = new HttpClient();
        var transport = new Transport { Hold = new() };
        var api = new SoundCloudWebClient(http) { Session = Account(), Transport = transport };
        var clock = new Clock();
        var library = new LibraryController(api, false, clock, default);
        var first = library.LoadAsync("history", 42);
        var second = library.LoadAsync("history", 42);
        Assert.Equal(1, transport.Reads);
        transport.Hold.SetResult();
        await Task.WhenAll(first, second);
        clock.Advance(14);
        await library.LoadAsync("history", 42);
        Assert.Equal(1, transport.Reads);
        clock.Advance(1);
        await library.LoadAsync("history", 42);
        Assert.Equal(2, transport.Reads);
        var oldRevision = library.HistoryRevision;
        library.HistoryRecorded();
        library.AcceptHomePage("history", new([], null), oldRevision);
        await library.LoadAsync("history", 42);
        Assert.Equal(3, transport.Reads);
        var expanded = new LibraryPage([], "next");
        library.Expanded("history", expanded);
        library.AcceptHomePage("history", new([], null), library.HistoryRevision);
        Assert.Same(expanded, library.Pages["history"]);
        transport.Hold = new();
        var late = library.LoadAsync("recent", 42);
        library.Clear();
        api.Session = Account(43);
        transport.Hold.SetResult();
        await late;
        Assert.Empty(library.Pages);
    }

    [Fact]
    public async Task ConcurrentLibraryReadersShareOneLoadAndCacheCommitPerSource()
    {
        using var http = new HttpClient();
        var transport = new Transport { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var api = new SoundCloudWebClient(http) { Session = Account(), Transport = transport };
        var library = new LibraryController(api, false, new Clock(), default);
        string[] sources = ["history", "recent", "collections", "stations", "following"];
        var reads = new Task<LibraryPage>[sources.Length * 16];
        Parallel.For(0, reads.Length, i => reads[i] = library.LoadAsync(sources[i % sources.Length], 42));
        transport.Hold.SetResult();
        await Task.WhenAll(reads);

        Assert.Equal(sources.Length, transport.Reads);
        var pages = library.Pages;
        for (var i = 0; i < reads.Length; i++)
        {
            var index = i % sources.Length;
            Assert.Same(reads[index], reads[i]);
            Assert.Same(await reads[i], pages[sources[index]]);
        }
    }

    [Fact]
    public async Task InvalidatedLibraryLoadJoinsReplacementWithoutRemovingIt()
    {
        using var http = new HttpClient();
        var old = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new Transport { Hold = old };
        var api = new SoundCloudWebClient(http) { Session = Account(), Transport = transport };
        var library = new LibraryController(api, false, new Clock(), default);
        var first = library.LoadAsync("history", 42);
        library.Invalidate("history");
        transport.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var replacement = library.LoadAsync("history", 42);
        old.SetResult();
        transport.Hold.SetResult();
        var page = await replacement;
        Assert.Same(page, await first);
        Assert.Same(page, library.Pages["history"]);
        Assert.Equal(2, transport.Reads);
        Assert.Empty(library.StaleSources);
    }

    [Fact]
    public async Task FailedLibraryLoadReleasesOnlyItsOwnSlot()
    {
        using var http = new HttpClient();
        var old = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new Transport { Hold = old };
        var api = new SoundCloudWebClient(http) { Session = Account(), Transport = transport };
        var library = new LibraryController(api, false, new Clock(), default);
        var first = library.LoadAsync("history", 42);
        library.HistoryRecorded();
        transport.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var replacement = library.LoadAsync("history", 42);

        old.SetCanceled();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Same(replacement, library.LoadAsync("history", 42));
        transport.Hold.SetException(new HttpRequestException());
        await Assert.ThrowsAsync<HttpRequestException>(() => replacement);
        Assert.Empty(library.Pages);

        transport.Hold = null;
        var page = await library.LoadAsync("history", 42);
        Assert.Same(page, library.Pages["history"]);
        Assert.Equal(3, transport.Reads);
    }

    private static ChatConversation Dialog(string id, bool read = false) =>
        new("42:90", new() { Id = 90, Username = "Peer" },
            new(id, 90, "message", DateTimeOffset.UnixEpoch.AddSeconds(int.Parse(id))), read);

    [Fact]
    public void RestoredOutboxSurvivesDisabledDraftsAndAccountResetClearsAllState()
    {
        var inbox = new ChatController(new Clock());
        inbox.SetDraft(90, "draft");
        inbox.SetPending(new(90, "body", "preview", DateTimeOffset.UnixEpoch));
        inbox.Append(new([Dialog("1")], null), 42);
        var snapshot = inbox.Snapshot();
        inbox.Reset();
        Assert.Empty(inbox.Pending);
        Assert.Empty(inbox.Drafts);
        Assert.Empty(inbox.Unread.TotalBadge);
        inbox.RestoreLocal(snapshot, false);
        Assert.Empty(inbox.Drafts);
        Assert.True(inbox.Pending[90].Uncertain);
        Assert.Equal("1+", inbox.Unread.TotalBadge);
    }

    [Fact]
    public async Task InboxPublishesBeforeTheThreadAndRejectsLateReadReceipts()
    {
        var inbox = new ChatController(new Clock());
        inbox.Append(new([Dialog("1", true)], null), 42);
        var thread = new TaskCompletionSource<ChatMessagePage>();
        var badge = "";
        var refresh = inbox.RefreshAsync(new([Dialog("3")], "more"), 42, 90,
            (_, _) => thread.Task, () => badge = inbox.Unread.TotalBadge, () => true, default);
        Assert.Equal("1+", badge);
        var recent = new ChatMessagePage([Dialog("1").LastMessage!, Dialog("2").LastMessage!, Dialog("3").LastMessage!], null);
        thread.SetResult(recent);
        Assert.Same(recent, (await refresh)!.SelectedPage);
        Assert.Equal("2", inbox.Unread.TotalBadge);
        var receipt = new TaskCompletionSource();
        var pending = inbox.MarkReadAsync(90, () => receipt.Task, () => true);
        inbox.Upsert(Dialog("4"));
        receipt.SetResult();
        Assert.False(await pending);
        Assert.False(Assert.Single(inbox.Conversations).Read);
        Assert.True(await inbox.MarkReadAsync(90, () => Task.CompletedTask, () => true));
        Assert.Empty(inbox.Unread.TotalBadge);
    }

    [Fact]
    public async Task SwitchingChatAccountsDuringAnOptionalThreadReadCannotRestoreOldDialogs()
    {
        var inbox = new ChatController(new Clock());
        inbox.Append(new([Dialog("1", true)], null), 42);
        var thread = new TaskCompletionSource<ChatMessagePage>();
        var refresh = inbox.RefreshAsync(new([Dialog("2")], "more"), 42, 90, (_, _) => thread.Task,
            () => { }, () => true, default);
        inbox.Reset();
        thread.SetResult(new([], null));
        Assert.Null(await refresh);
        Assert.Empty(inbox.Conversations);
        Assert.Empty(inbox.Unread.TotalBadge);
        Assert.Null(inbox.Cursor);
    }

    [Fact]
    public async Task ClearingHomeDiscardsLateSectionUpdates()
    {
        using var http = new HttpClient();
        var api = new SoundCloudWebClient(http) { Session = Account(), Transport = new Transport() };
        var library = new LibraryController(api, false, TimeProvider.System, default);
        var home = new HomeController(api, library, TimeProvider.System);
        var likes = new TaskCompletionSource<HashSet<long>>();
        var frames = 0;
        var load = home.LoadAsync(42, new([], null), () => likes.Task, _ => { }, _ => { }, _ => frames++, default);
        Assert.Contains("recommendations", home.Pending);
        home.Clear();
        var before = frames;
        likes.SetResult([]);
        await load;
        Assert.Equal(before, frames);
        Assert.Null(home.Content);
        Assert.Null(home.Session);
        Assert.Empty(home.Pending);
    }

    [Fact]
    public void NavigationCancelsOldWorkAndPreservesOnlyValidHistory()
    {
        using var nav = new NavigationController<string, string>("home", (a, b) => a == b, default);
        var first = nav.Begin("library", "scroll-1", true);
        var old = nav.Token;
        var second = nav.Begin("library", "scroll-2", true);
        Assert.True(old.IsCancellationRequested);
        Assert.Equal(2, nav.History.Count);
        nav.Complete(first);
        Assert.True(nav.Current.Pending);
        nav.Complete(second);
        Assert.False(nav.Current.Pending);
        Assert.True(nav.Move(-1, () => "scroll-3"));
        Assert.Equal("scroll-1", nav.Current.Snapshot);
        Assert.True(nav.CanGoForward);
        nav.Begin("chats", "scroll-4", false);
        Assert.False(nav.CanGoForward);
        for (var i = 0; i < 115; ++i) nav.Begin(i.ToString(), "state", false);
        Assert.Equal(100, nav.History.Count);
        nav.RemoveInactive(_ => true);
        Assert.Equal("114", Assert.Single(nav.History).Route);
        nav.Reset();
        Assert.Equal("home", nav.Current.Route);
        Assert.False(nav.CanGoBack);
    }

    private sealed class Player : IAudioPlayer
    {
        internal readonly TaskCompletionSource Stopped = new();
        internal int Plays;
        internal bool Paused;
        public Task PlayAsync(AudioSource source, CancellationToken token) { ++Plays; return Task.CompletedTask; }
        public Task StopAsync() => Stopped.Task;
        public void Stop() { }
        public void Pause(bool paused) => Paused = paused;
        public Task SeekAsync(double seconds, CancellationToken token) => Task.CompletedTask;
        public void Volume(double percent) { }
        public AudioState Poll() => new(0, 0, false, false, false);
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task SupersededPreparationCannotStartPlaybackAndPauseSurvivesLoading()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var http = new HttpClient();
            var api = new SoundCloudWebClient(http);
            using var controller = new PlaybackController(api, new(api), http, new(root.FullName), default);
            using var player = new Player();
            Task<PlaybackController.Prepared?> Select(long id) =>
                controller.PrepareAsync(controller.Begin(), player, new() { Id = id, Title = "Test" },
                    _ => "fixture", () => false, () => { });
            var old = Select(1);
            var active = Select(2);
            controller.SetPaused(player, true);
            player.Stopped.SetResult();
            Assert.Null(await old);
            Assert.Equal(2, (await active)!.Track.Id);
            controller.ConfirmReady(player);
            Assert.Equal(1, player.Plays);
            Assert.True(player.Paused);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ReplacedBrowserCannotPublishQueuedEventsOrPersistThePreviousAccount()
    {
        using var http = new HttpClient();
        var api = new SoundCloudWebClient(http);
        using var sessions = new SessionController(api, http, default);
        var pending = new Queue<Action>();
        var events = 0;
        var old = new NativeBrowserSession(Account());
        sessions.Attach(old, true, pending.Enqueue, _ => events++, _ => events++);
        Assert.IsType<SoundCloudHttpTransport>(api.Transport);
        sessions.NotificationHandler!(new("checking"));
        sessions.NotificationHandler!(new("session"));
        Assert.Equal(2, pending.Count);
        var active = new NativeBrowserSession(Account(43));
        sessions.Attach(active, false, pending.Enqueue, _ => events++, _ => events++);
        while (pending.TryDequeue(out var callback)) callback();
        Assert.Equal(0, events);
        Assert.False(await sessions.PersistAsync(old, 42, default));
        Assert.Same(active, api.Transport);
        Assert.Equal(43, api.Session!.VerifiedUserId);
        sessions.Dispose();
        await sessions.Closing;
        Assert.Null(api.Transport);
        Assert.Null(api.Session);
    }
}
