using Pookie.App.Storage;
using Pookie.Localization;
using Pookie.SoundCloud;
using Aprillz.MewUI;

namespace Pookie.App.Messages;

internal sealed record ChatDataSession(Func<SoundCloudUser?> User, Func<bool> InChats, Func<bool> Active,
    Func<bool> Disposed, Func<bool> Closing, bool Demo, Func<bool> Blocked, Func<AppConfiguration> Settings,
    Func<ChatMediaHosting> Media, Action<Func<Task>> Run, Func<Exception, string> Error, CancellationToken Lifetime);

internal sealed record ChatDeliveryBindings(Action CloseGifs, Action RefreshTimeline, Action<bool> ClearComposer);

internal sealed record ChatDataBindings(ObservableValue<string> InboxStatus, ObservableValue<string> ThreadStatus,
    Action Reset, Action RestoreMedia, Action RestoreOutbox, Action ResetGifCache, Action ClearEntrances,
    Action RefreshBadge, Action RenderInbox, Action RefreshLoading, Action RefreshComposer, Action<bool> EnableMore,
    Action<SoundCloudUser, bool> ShowRecipient, Func<bool> ThreadVisible, Func<Task> ShowLatestAsync,
    Func<Task> StopRecordingAsync, Action LeaveThread, Action<SoundCloudUser> SelectRecipient,
    Action<SoundCloudUser> ShowThread, Action ResetScroll, Action<string?, double, double> RestoreAnchor,
    Action RequestBottom, Func<bool, bool, long, Func<ChatMessagePage, bool>> PreparePage,
    Func<Task> ReconcileAsync, Func<bool> AtBottom, Action FinishPage);

/// <summary>Scopes inbox polling, conversation selection, message history and pending reads to one account.</summary>
internal sealed partial class ChatDataController(SoundCloudWebClient api, AppDataPaths dataPaths,
    ChatMediaLifetime resources, ChatDataSession app, ChatDataBindings ui, ChatDeliveryBindings delivery) : IDisposable
{
    internal readonly ChatController Inbox = new(TimeProvider.System);
    internal ChatUnreadTracker Unread => Inbox.Unread;
    internal IReadOnlyList<ChatConversation> Conversations => Inbox.Conversations;
    internal string? ListCursor => Inbox.Cursor;
    internal bool ListLoaded => Inbox.Loaded;
    internal readonly ChatPollingService Polling = new(TimeProvider.System);
    private bool ActiveInbox => app.InChats() && app.Active();
    internal bool MayRefresh => ChatPollingService.Allowed(app.Settings().ChatBackgroundRefresh, ActiveInbox);
    internal CancellationToken PollingToken() => Polling.Token(AccountLifetime?.Token ?? app.Lifetime);
    internal bool ThreadRefreshRequested;
    private long TimelineNavigation;
    private TaskCompletionSource? ThreadIdle;
    private CancellationTokenSource? TimelineRead;
    internal ChatThread Thread { get; private set; } = new();
    internal IReadOnlyList<ChatMessage> Messages => Thread.Messages;
    internal bool WindowHasNewer => Thread.HasNewer;
    internal bool ThreadLoaded => Thread.Loaded;
    internal IReadOnlyDictionary<long, string> Drafts => Inbox.Drafts;
    internal IReadOnlyDictionary<long, ChatPending> Pending => Inbox.Pending;
    internal ChatLocalStore? LocalStore { get; private set; }
    internal SoundCloudUser? Recipient;
    internal string? MessageCursor => Thread.Cursor;
    internal long AccountId, SearchRevision;
    internal long Revision { get; private set; }
    internal bool InboxBusy { get; private set; }
    internal bool ThreadBusy { get; private set; }
    private CancellationTokenSource? ReadCancellation;
    internal ChatHistoryStore? History;
    private ChatWorkspaceStore? WorkspaceStore;
    internal ChatWorkspaceState Workspace = ChatWorkspaceStore.Empty;
    private bool DiskRestored;
    internal bool WindowBusy { get; private set; }
    internal string? OlderCacheBoundary;
    internal DateTimeOffset OlderRetryAfter { get; private set; }
    internal IReadOnlyDictionary<string, Dictionary<long, string>> Reactions => Thread.Reactions;
    internal readonly ChatThreadCache ThreadCache = new();

    internal readonly Dictionary<long, ChatOutgoingItem> Outgoing = [];
    internal CancellationTokenSource? AccountLifetime { get; private set; }
    internal ChatEnvelopeHosting Envelopes { get; private set; } = new();

    private readonly SemaphoreSlim SelectionGate = new(1, 1);

    internal bool Current(WebSession session, long account, long revision) =>
        !app.Disposed() && !app.Closing() && api.Session == session && app.User()?.Id == account &&
        AccountId == account && Revision == revision;

    internal void ResetEnvelopes() => Envelopes = new();

    internal async Task SearchPeopleAsync(string query, long search, Action<ChatConversation[]> display)
    {
        if (app.User() is not { } user || api.Session is not { } session) return;
        var local = Inbox.Matching(query);
        display(local);
        if (query.Length < 2)
        {
            ui.InboxStatus.Value = UiText.Get("search.people.minimumLength");
            return;
        }

        bool StillSearching() => !app.Disposed() && api.Session == session && app.User()?.Id == user.Id &&
            search == SearchRevision && app.InChats();

        ui.InboxStatus.Value = UiText.Get("search.people.loading");
        try
        {
            var results = await api.SearchResultsAsync(query, SearchSection.People, ReadToken());
            if (!StillSearching()) return;
            var combined = Inbox.CombineRecipients(user.Id, local, results.Items.Select(i => i.User).OfType<SoundCloudUser>());
            display(combined);
            ui.InboxStatus.Value = combined.Length == 0 ? UiText.Get("search.people.empty") : "";
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (StillSearching()) ui.InboxStatus.Value = app.Error(error); }
    }

    internal void PollIfDue()
    {
        if (app.Disposed() || app.Demo || app.Closing() || InboxBusy || app.User() == null || api.Session == null || !MayRefresh ||
            app.Blocked() || !Polling.Due) return;
        app.Run(RefreshAsync);
    }

    internal async Task RefreshAsync()
    {
        if (app.Disposed() || app.Closing() || InboxBusy || !MayRefresh) return;
        var startedUser = app.User(); var startedSession = api.Session;
        var restoring = EnsureAccountAsync(); var restoreRevision = Revision;
        await restoring;
        if (app.Disposed() || app.Closing() || InboxBusy || !MayRefresh || app.User() != startedUser || api.Session != startedSession || Revision != restoreRevision) return;
        if (app.Demo || app.User() is not { } user || api.Session == null)
        { ui.InboxStatus.Value = UiText.Get("auth.required.conversation"); ui.RefreshComposer(); return; }
        Polling.Started(ActiveInbox);
        InboxBusy = true; ui.RefreshLoading();
        ChatMessagePage? selectedPage = null;
        var selectedReadFailed = false;
        var session = api.Session; var revision = Revision; var token = PollingToken();
        ui.InboxStatus.Value = "";
        try
        {
            var result = await GetConversationsAsync(user.Id, token: token);
            var update = await Inbox.RefreshAsync(result, user.Id, app.InChats() ? Recipient?.Id : null,
                (peer, stop) => GetMessagesAsync(user.Id, peer, token: stop), ui.RefreshBadge,
                () => Current(session, user.Id, revision) && MayRefresh, token);
            if (update == null || !Current(session, user.Id, revision) || token.IsCancellationRequested) return;
            selectedPage = update.SelectedPage;
            if (update.SelectedError is { } failure)
            {
                selectedReadFailed = true;
                ui.ThreadStatus.Value = app.Error(failure);
            }
            if (update.UnreadChanged) SaveState();
            if (Recipient != null && Conversations.FirstOrDefault(c => c.Recipient.Id == Recipient.Id) is { } selected)
            {
                var avatarChanged = Recipient.AvatarUrl != selected.Recipient.AvatarUrl;
                Recipient = selected.Recipient;
                ui.ShowRecipient(Recipient, avatarChanged);
            }
            ui.InboxStatus.Value = Conversations.Count == 0 ? UiText.Get("chats.inbox.empty") : "";
            ui.RenderInbox();
            if (History != null) await History.SaveDialogsAsync(Conversations, token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            if (!Current(session, user.Id, revision)) return;
            ui.InboxStatus.Value = app.Error(error);
            Polling.Failed(error);
            if (error is SoundCloudException { SessionRejected: true }) throw;
            return;
        }
        finally { if (Revision == revision) { InboxBusy = false; ui.RefreshLoading(); } }
        if (!selectedReadFailed && !token.IsCancellationRequested && MayRefresh &&
            Current(session, user.Id, revision) && app.InChats() && Recipient != null)
            await RefreshThreadAsync(prefetched: selectedPage);
    }

    internal async Task LoadMoreAsync()
    {
        if (InboxBusy || ListCursor == null || app.User() is not { } user || api.Session == null) return;
        InboxBusy = true; ui.EnableMore(false);
        var session = api.Session; var revision = Revision; var cursor = ListCursor;
        try
        {
            var result = await GetConversationsAsync(user.Id, cursor, ReadToken());
            if (!Current(session, user.Id, revision)) return;
            if (Inbox.Append(result, user.Id)) SaveState();
            ui.RenderInbox();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (Current(session, user.Id, revision)) ui.InboxStatus.Value = app.Error(error); }
        finally { if (Revision == revision) { InboxBusy = false; ui.EnableMore(true); } }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        CancelReads();
        Polling.Dispose();
        CancelAccount();
        RetireHistory();
    }
}
