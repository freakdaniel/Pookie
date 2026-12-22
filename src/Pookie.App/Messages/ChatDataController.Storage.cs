using Pookie.App.Storage;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App.Messages;

internal sealed partial class ChatDataController
{
    private Task accountRestore = Task.CompletedTask;
    internal bool Ready;
    internal Task PersistenceClosing = Task.CompletedTask;
    internal Task EnsureAccountAsync()
    {
        var userId = app.User()?.Id ?? 0;
        if (AccountId == userId) return accountRestore;
        ui.Reset();
        AccountId = userId;
        AccountLifetime = CancellationTokenSource.CreateLinkedTokenSource(app.Lifetime);
        if (userId <= 0) return accountRestore = Task.CompletedTask;
        LocalStore = new(dataPaths, userId);
        History = new(dataPaths, userId);
        app.Media().DiskCache = new(dataPaths, userId);
        WorkspaceStore = new(dataPaths, userId);
        return accountRestore = RestoreAccountAsync(userId, LocalStore, WorkspaceStore);
    }

    private async Task RestoreAccountAsync(long account, ChatLocalStore local, ChatWorkspaceStore workspaceStore)
    {
        await PersistenceClosing;
        var saved = await Task.Run(() => (Local: local.Load(), Workspace: workspaceStore.Load()));
        if (app.Disposed() || AccountId != account || LocalStore != local) return;
        Ready = true;
        Workspace = saved.Workspace;
        if (!app.Settings().ChatSaveDrafts) Workspace = Workspace with { Drafts = null };
        ui.RestoreMedia();
        DiskRestored = false;
        Inbox.RestoreLocal(saved.Local, app.Settings().ChatSaveDrafts);
        ui.RefreshBadge();
        ui.RestoreOutbox();
        if (!app.Settings().ChatSaveDrafts) SaveState();
    }

    internal Task FlushAsync() => Task.WhenAll(PersistenceClosing, resources.DrainAsync(),
        LocalStore?.FlushAsync() ?? Task.CompletedTask, WorkspaceStore?.FlushAsync() ?? Task.CompletedTask);

    internal void SaveWorkspace()
    {
        if (!Ready || WorkspaceStore == null) return;
        var store = WorkspaceStore;
        var save = store.SaveAsync(app.Settings().ChatSaveDrafts ? Workspace : Workspace with { Drafts = null });
        app.Run(async () =>
        {
            try { await save; }
            catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
            { if (!app.Disposed() && WorkspaceStore == store) ui.ThreadStatus.Value = UiText.Get("chats.storage.saveFailed"); }
        });
    }

    internal void SaveDraft(string text, ChatReplyReference? reply, ChatVoiceDraft? recording, bool rendering)
    {
        if (!Ready || LocalStore == null || AccountId <= 0) return;
        if (Recipient != null && !rendering)
        {
            Inbox.SetDraft(Recipient.Id, text);
        }
        if (Recipient != null)
        {
            var drafts = Workspace.Drafts ?? new Dictionary<long, ChatDraft>();
            var draft = new ChatDraft(text, reply, recording);
            if (draft.IsEmpty) drafts.Remove(Recipient.Id); else drafts[Recipient.Id] = draft;
            Workspace = Workspace with { Drafts = drafts }; SaveWorkspace();
        }
        SaveState();
    }

    internal void SaveState()
    {
        ui.RefreshBadge();
        var store = LocalStore;
        if (!Ready || store == null) return;
        var snapshot = Inbox.Snapshot();
        var save = store.SaveAsync(snapshot, app.Settings().ChatSaveDrafts);
        app.Run(async () =>
        {
            try { await save; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { if (!app.Disposed() && LocalStore == store) ui.ThreadStatus.Value = UiText.Get("chats.storage.outboxSaveFailed"); }
        });
    }

    internal void RetireHistory()
    {
        var history = History; History = null;
        if (history != null) _ = resources.ReleaseAsync(history);
    }

    internal void StopAccount()
    {
        Polling.Cancel();
        CancelAccount();
        ++Revision; ++SearchRevision;
        Polling.ResetDeadline();
        RetireHistory();
    }

    internal Task ClearAccount()
    {
        var pending = FlushAsync();
        app.Media().DiskCache = null; ui.ResetGifCache(); WorkspaceStore = null; Workspace = ChatWorkspaceStore.Empty;
        Ready = false;
        AccountId = 0; LocalStore = null; Recipient = null;
        Outgoing.Clear(); ui.ClearEntrances(); Inbox.Reset(); Thread = new();
        ++TimelineNavigation;
        JumpingLatest = false;
        InboxBusy = ThreadBusy = WindowBusy = ThreadRefreshRequested = false;
        return pending;
    }

    internal void AwaitRetirement(Task pending) =>
        PersistenceClosing = Task.WhenAll(pending, resources.DrainAsync());

    internal CancellationToken ReadToken()
    {
        if (ReadCancellation == null) ReadCancellation = CancellationTokenSource.CreateLinkedTokenSource(app.Lifetime);
        return ReadCancellation.Token;
    }

    internal void CancelReads()
    {
        ReadCancellation?.Cancel();
        ReadCancellation?.Dispose();
        ReadCancellation = null;
    }

    internal void CancelAccount()
    {
        AccountLifetime?.Cancel();
        AccountLifetime?.Dispose();
        AccountLifetime = null;
    }
}
