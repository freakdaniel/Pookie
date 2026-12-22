using System.Text.Json;
using Pookie.App;
using Pookie.App.Messages;
using Pookie.App.Storage;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ChatReadReceiptTests
{
    [Fact]
    public void DisposingControllerTwiceCancelsThreadAndInboxReads()
    {
        using var fixture = new Fixture();
        var thread = fixture.Data.ReadToken();
        var inbox = fixture.Data.PollingToken();
        fixture.Data.Dispose();
        fixture.Data.Dispose();
        Assert.True(thread.IsCancellationRequested);
        Assert.True(inbox.IsCancellationRequested);
    }

    private static ChatConversation Dialog(long peer, int sequence = 1, bool read = false) =>
        new($"42:{peer}", new() { Id = peer, Username = $"peer-{peer}" },
            new($"{peer}-{sequence}", peer, "hello", DateTimeOffset.UnixEpoch.AddMinutes(sequence)), read);

    private static TaskCompletionSource Pause() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task SwitchingWhileReconcilingOnlyMarksTheNewConversation()
    {
        using var fixture = new Fixture();
        var pause = fixture.NextReconciliation = Pause();
        var previous = fixture.RefreshAsync();
        Assert.False(previous.IsCompleted);
        Assert.Empty(fixture.Receipts);

        await fixture.Data.SelectAsync(Dialog(91).Recipient);
        pause.SetResult();
        await previous;

        Assert.Equal(91L, Assert.Single(fixture.Receipts).Peer);
        Assert.Equal("1+", fixture.Data.Unread.Badge(90));
        Assert.Empty(fixture.Data.Unread.Badge(91));
        Assert.Equal(1, fixture.Rendered);
    }

    [Fact]
    public async Task CancellingDuringReconciliationCannotStartAReplacementReceipt()
    {
        using var fixture = new Fixture();
        var pause = fixture.NextReconciliation = Pause();
        var previous = fixture.RefreshAsync();
        Assert.False(previous.IsCompleted);

        fixture.Data.CancelReads();
        pause.SetResult();
        await previous;
        Assert.Empty(fixture.Receipts);
        Assert.Equal("2+", fixture.Data.Unread.TotalBadge);

        await fixture.RefreshAsync();
        Assert.Equal(90L, Assert.Single(fixture.Receipts).Peer);
        Assert.Empty(fixture.Data.Unread.Badge(90));
    }

    [Fact]
    public async Task SwitchingDuringSendCancelsTheRequestAndDiscardsALateSuccess()
    {
        using var fixture = new Fixture();
        var pause = fixture.NextResponse = Pause();
        var previous = fixture.RefreshAsync();
        var sent = Assert.Single(fixture.Receipts);

        await fixture.Data.SelectAsync(Dialog(91).Recipient);
        Assert.True(sent.Token.IsCancellationRequested);
        pause.SetResult();
        await previous;

        Assert.Equal(new long[] { 90, 91 }, fixture.Receipts.Select(r => r.Peer));
        Assert.False(fixture.Data.Conversations.Single(c => c.Recipient.Id == 90).Read);
        Assert.True(fixture.Data.Conversations.Single(c => c.Recipient.Id == 91).Read);
        Assert.Equal("1+", fixture.Data.Unread.TotalBadge);
        Assert.Equal(1, fixture.Rendered);
    }

    [Fact]
    public async Task RejectedSelectionOrSessionNeverReachesTheTransport()
    {
        using var fixture = new Fixture();
        var data = fixture.Data;
        await data.MarkReadAsync(fixture.Session, 42, 91, data.Revision);
        await data.MarkReadAsync(fixture.Session, 42, 90, data.Revision - 1);
        await data.MarkReadAsync(fixture.Session, 43, 90, data.Revision);
        fixture.Api.Session = new("other", "new", "Fixture");
        await data.MarkReadAsync(fixture.Session, 42, 90, data.Revision);

        Assert.Empty(fixture.Receipts);
        Assert.Equal("2+", data.Unread.TotalBadge);
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("hidden")]
    [InlineData("outside")]
    [InlineData("scrolled")]
    [InlineData("cancelled")]
    [InlineData("session")]
    [InlineData("account")]
    public async Task LosingTheReadingContextWhileWaitingPreservesUnreadState(string reason)
    {
        using var fixture = new Fixture();
        var pause = fixture.NextResponse = Pause();
        var operation = fixture.RefreshAsync();
        Assert.Single(fixture.Receipts);

        switch (reason)
        {
            case "inactive": fixture.Active = false; break;
            case "hidden": fixture.ThreadVisible = false; break;
            case "outside": fixture.InChats = false; break;
            case "scrolled": fixture.AtBottom = false; break;
            case "cancelled": fixture.Data.CancelReads(); break;
            case "session": fixture.Api.Session = new("other", "new", "Fixture"); break;
            case "account": fixture.Api.Session = fixture.Session with { VerifiedUserId = 43 }; break;
        }
        pause.SetResult();
        await operation;

        Assert.Equal("2+", fixture.Data.Unread.TotalBadge);
        Assert.Equal(0, fixture.Rendered);
    }

    [Fact]
    public async Task IncomingMessageCannotBeClearedBeforeItIsDisplayed()
    {
        using var fixture = new Fixture();
        var pause = fixture.NextResponse = Pause();
        var previous = fixture.RefreshAsync();
        Assert.Single(fixture.Receipts);
        var latest = Dialog(90, 2);
        var page = new ChatMessagePage([Dialog(90).LastMessage!, latest.LastMessage!], null);
        var refinement = Pause();
        var refresh = fixture.Data.Inbox.RefreshAsync(new([latest], null), 42, 90,
            async (_, _) => { await refinement.Task; return page; }, () => { }, () => true, default);

        pause.SetResult();
        await previous;
        await fixture.Data.MarkReadAsync(fixture.Session, 42, 90, fixture.Data.Revision);
        Assert.Single(fixture.Receipts);
        Assert.Equal("2+", fixture.Data.Unread.Badge(90));
        refinement.SetResult();
        await refresh;
        Assert.False(fixture.Data.Conversations.Single(c => c.Recipient.Id == 90).Read);

        await fixture.Data.RefreshThreadAsync(prefetched: page);
        Assert.Equal(2, fixture.Receipts.Count);
        Assert.Empty(fixture.Data.Unread.Badge(90));
        Assert.Equal("1+", fixture.Data.Unread.Badge(91));
    }

    [Fact]
    public async Task OlderThreadResultCannotAcknowledgeANewerInboxWatermark()
    {
        using var fixture = new Fixture();
        var data = fixture.Data;
        var earlier = Dialog(90).LastMessage!;
        var latest = Dialog(90, 2);
        var page = new ChatMessagePage([earlier, latest.LastMessage!], null);
        await data.Inbox.RefreshAsync(new([latest], null), 42, 90,
            (_, _) => Task.FromResult(page), () => { }, () => true, default);
        data.Inbox.UpdateLatest(90, earlier);

        await data.MarkReadAsync(fixture.Session, 42, 90, data.Revision);

        Assert.Empty(fixture.Receipts);
        Assert.Equal("2+", data.Unread.Badge(90));
    }

    [Fact]
    public async Task FinishingAnOptionalReadCannotUndoAnAcknowledgedReceipt()
    {
        var inbox = new ChatController(TimeProvider.System);
        var baseline = Dialog(90, read: true);
        var latest = Dialog(90, 2);
        inbox.Append(new([baseline], null), 42);
        var refinement = new TaskCompletionSource<ChatMessagePage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var refresh = inbox.RefreshAsync(new([latest], null), 42, 90,
            (_, _) => refinement.Task, () => { }, () => true, default);

        Assert.True(await inbox.MarkReadAsync(90, () => Task.CompletedTask, () => true));
        refinement.SetResult(new([baseline.LastMessage!, latest.LastMessage!], null));
        await refresh;

        Assert.True(Assert.Single(inbox.Conversations).Read);
        Assert.Empty(inbox.Unread.TotalBadge);
    }

    [Fact]
    public async Task StaleFailureCannotThrottleTheNextValidReceipt()
    {
        var inbox = new ChatController(TimeProvider.System);
        inbox.Append(new([Dialog(90)], null), 42);
        var pause = Pause();
        var current = true;
        var pending = inbox.MarkReadAsync(90, () => pause.Task, () => current);
        current = false;
        pause.SetException(new HttpRequestException("offline"));
        Assert.False(await pending);
        Assert.False(await inbox.MarkReadAsync(90, () => throw new InvalidOperationException(), () => false));
        Assert.True(await inbox.MarkReadAsync(90, () => Task.CompletedTask, () => true));
    }

    private sealed class Fixture : ISoundCloudTransport, IDisposable
    {
        private readonly HttpClient http = new();
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("pookie-read-");
        private readonly ChatMediaLifetime resources = new(() => false);
        private readonly AppConfiguration settings = new();
        internal readonly WebSession Session = new("fixture", "token", "Fixture") { VerifiedUserId = 42 };
        internal readonly SoundCloudWebClient Api;
        internal readonly ChatDataController Data;
        internal readonly List<(long Peer, CancellationToken Token)> Receipts = [];
        internal TaskCompletionSource? NextReconciliation, NextResponse;
        internal bool Active = true, InChats = true, ThreadVisible = true, AtBottom = true;
        internal int Rendered;

        internal Fixture()
        {
            Api = new(http) { Session = Session, Transport = this };
            var app = new ChatDataSession(() => new() { Id = 42 }, () => InChats, () => Active,
                () => false, () => false, false, () => false, () => settings,
                () => throw new InvalidOperationException(), _ => { }, e => e.Message, default);
            var ui = new ChatDataBindings(new(""), new(""), Reset: Ignore, RestoreMedia: Ignore,
                RestoreOutbox: Ignore, ResetGifCache: Ignore, ClearEntrances: Ignore, RefreshBadge: Ignore,
                RenderInbox: () => Rendered++, RefreshLoading: Ignore, RefreshComposer: Ignore, EnableMore: _ => { },
                ShowRecipient: (_, _) => { }, ThreadVisible: () => ThreadVisible, ShowLatestAsync: () => Task.CompletedTask,
                StopRecordingAsync: () => Task.CompletedTask, LeaveThread: LeaveThread, SelectRecipient: _ => { },
                ShowThread: _ => { }, ResetScroll: Ignore, RestoreAnchor: (_, _, _) => { }, RequestBottom: Ignore,
                PreparePage: Prepare, ReconcileAsync: ReconcileAsync, AtBottom: () => AtBottom, FinishPage: Ignore);
            Data = new(Api, new(root.FullName), resources, app, ui, new(Ignore, Ignore, _ => { }))
                { AccountId = 42, Recipient = Dialog(90).Recipient };
            Data.Inbox.Append(new([Dialog(90), Dialog(91)], null), 42);
            Data.MergePage(90, new([Dialog(90).LastMessage!], null), true, false, true, out _);
        }

        private static void Ignore() { }
        private void LeaveThread() => Data.CancelReads();

        internal Task RefreshAsync() => Data.RefreshThreadAsync(prefetched: new([Dialog(90).LastMessage!], null));

        private Func<ChatMessagePage, bool> Prepare(bool initial, bool older, long peer) => page =>
        {
            Data.MergePage(peer, page, initial, older, true, out _);
            return true;
        };

        private Task ReconcileAsync()
        {
            var pause = NextReconciliation;
            NextReconciliation = null;
            return pause?.Task ?? Task.CompletedTask;
        }

        public async Task<JsonDocument> RequestChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Kind == "thread")
                return JsonDocument.Parse("""[{"id":"91-1","sender_urn":"soundcloud:users:91","content":"hello","sent_at":"1970-01-01T00:01:00Z"}]""");
            if (request.Kind != "read") throw new InvalidOperationException();
            Receipts.Add((request.RecipientId, cancellationToken));
            var pause = NextResponse;
            NextResponse = null;
            // Deliver the late response even when the caller has already cancelled.
            if (pause != null) await pause.Task;
            return JsonDocument.Parse("{}");
        }

        public Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken token) => throw new NotSupportedException();
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken token) => throw new NotSupportedException();

        public void Dispose()
        {
            Data.Dispose();
            resources.Dispose();
            http.Dispose();
            root.Delete(recursive: true);
        }
    }
}
