using Pookie.App.Storage;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App.Messages;

internal sealed partial class ChatDataController
{
    internal async Task SelectAsync(SoundCloudUser recipient)
    {
        if (app.User() is not { } user || api.Session == null || recipient.Id == user.Id || recipient.Id <= 0) return;
        await EnsureAccountAsync();
        if (Recipient?.Id == recipient.Id) { await ui.ShowLatestAsync(); return; }
        var selectingAccount = AccountId;
        var selectingSession = api.Session;
        bool AccountChanged() => app.User()?.Id != selectingAccount || api.Session != selectingSession || AccountId != selectingAccount;
        long selectedRevision;
        await SelectionGate.WaitAsync(app.Lifetime);
        try
        {
            if (AccountChanged()) return;
            await ui.StopRecordingAsync();
            if (AccountChanged()) return;
            ui.LeaveThread();
            selectedRevision = ++Revision;
            ThreadBusy = InboxBusy = WindowBusy = false;
            ThreadRefreshRequested = false;
            Recipient = recipient;
            ui.SelectRecipient(recipient);
            Thread = new();
            ui.ResetScroll();
            OlderCacheBoundary = null; OlderRetryAfter = default;
            var snapshot = ThreadCache.Get(recipient.Id);
            if (snapshot != null)
            {
                Thread.Restore(snapshot);
                if (snapshot.AtBottom) ui.RequestBottom();
                else ui.RestoreAnchor(snapshot.AnchorId, snapshot.AnchorY, snapshot.Offset);
            }
        }
        finally { SelectionGate.Release(); }
        if (!ThreadLoaded) await RestoreWindowAsync(recipient);
        if (Recipient?.Id != recipient.Id || AccountChanged() || Revision != selectedRevision) return;
        Workspace = Workspace with { LastPeer = recipient.Id }; SaveWorkspace();
        ui.ShowThread(recipient);
        await RefreshThreadAsync(initial: !ThreadLoaded);
    }

    internal ChatThread.Change MergePage(long peer, ChatMessagePage page, bool initial, bool older,
        bool nearBottom, out string? pendingId)
    {
        var outgoing = Outgoing.GetValueOrDefault(peer);
        var change = Thread.Merge(page, initial, older, nearBottom,
            outgoing != null && (!outgoing.HasMedia || ChatMediaReference.Parse(outgoing.Message.Body) != null)
                ? new(outgoing.Message, outgoing.BeforeSendIds, outgoing.DisplayOrder) : null);
        pendingId = outgoing?.Message.Id;
        if (change.Confirmed != null && outgoing != null) Outgoing.Remove(peer);
        return change;
    }

    internal async Task RefreshThreadAsync(bool initial = false, bool older = false, ChatMessagePage? prefetched = null)
    {
        if (ThreadBusy || !MayRefresh || Recipient == null || app.User() is not { } user || api.Session == null || older && MessageCursor == null) return;
        var recipient = Recipient; var session = api.Session; var revision = Revision;
        var cursor = older ? MessageCursor : null;
        ThreadBusy = true; ThreadRefreshRequested = false; ui.RefreshLoading(); ui.RefreshComposer();
        var present = ui.PreparePage(initial, older, recipient.Id);
        var navigation = TimelineNavigation;
        var idle = ThreadIdle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var read = CancellationTokenSource.CreateLinkedTokenSource(ReadToken(), PollingToken());
        TimelineRead = read;
        bool StillReading() => !read.IsCancellationRequested && navigation == TimelineNavigation &&
            Current(session, user.Id, revision) && Recipient?.Id == recipient.Id && app.InChats() && MayRefresh;
        try
        {
            var result = prefetched ?? await GetMessagesAsync(user.Id, recipient.Id, cursor, read.Token);
            if (!StillReading()) return;
            await CachePageAsync(user.Id, recipient.Id, result, cursor, read.Token);
            if (!StillReading()) return;
            if (!older)
            {
                result = await Thread.FillGapAsync(result, async (next, token) =>
                {
                    var segment = await GetMessagesAsync(user.Id, recipient.Id, next, token);
                    token.ThrowIfCancellationRequested();
                    await CachePageAsync(user.Id, recipient.Id, segment, next, token);
                    return segment;
                }, read.Token);
            }
            if (!StillReading()) return;
            var nearBottom = present(result);
            await ui.ReconcileAsync();
            if ((nearBottom || initial) && StillReading())
                await MarkReadAsync(session, user.Id, recipient.Id, revision, read.Token);
        }
        catch (OperationCanceledException) { }
        catch (SoundCloudException error) when (error.StatusCode == 404 && Current(session, user.Id, revision))
        { Thread.MarkLoaded(); ui.ThreadStatus.Value = UiText.Get("chats.message.first"); }
        catch (Exception error)
        {
            if (Current(session, user.Id, revision)) ui.ThreadStatus.Value = app.Error(error);
            if (error is SoundCloudException { SessionRejected: true } && api.Session == session) throw;
        }
        finally
        {
            if (ReferenceEquals(TimelineRead, read)) TimelineRead = null;
            idle.TrySetResult();
            if (ReferenceEquals(ThreadIdle, idle)) ThreadIdle = null;
            if (Revision == revision)
            {
                ThreadBusy = false;
                ui.FinishPage();
            }
        }
        // A send completed while this read was in flight; its snapshot may predate the send.
        if (ThreadRefreshRequested && !read.IsCancellationRequested && MayRefresh && Current(session, user.Id, revision) && app.InChats())
            await RefreshThreadAsync();
    }

    internal async Task MarkReadAsync(WebSession session, long account, long recipient, long revision,
        CancellationToken refresh = default)
    {
        if (refresh.IsCancellationRequested || !Current(session, account, revision) || Recipient?.Id != recipient) return;
        var navigation = TimelineNavigation;
        using var scope = refresh.CanBeCanceled ? null :
            CancellationTokenSource.CreateLinkedTokenSource(ReadToken(), PollingToken());
        var token = scope?.Token ?? refresh;
        bool CanMarkRead() => !token.IsCancellationRequested && navigation == TimelineNavigation &&
            Current(session, account, revision) && Recipient?.Id == recipient &&
            (api.Session?.VerifiedUserId is not { } verified || verified == account) &&
            ActiveInbox && !app.Blocked() && ThreadLoaded && !WindowHasNewer && !WindowBusy &&
            ui.ThreadVisible() && ui.AtBottom();

        if (await Inbox.MarkReadAsync(recipient, () => api.MarkConversationReadAsync(account, recipient, token),
                CanMarkRead, id => Messages.Any(message => message.Id == id)))
        {
            SaveState();
            ui.RenderInbox();
        }
    }
}
