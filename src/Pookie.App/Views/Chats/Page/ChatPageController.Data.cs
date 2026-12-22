using Pookie.Localization;
using System.Collections.ObjectModel;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    internal readonly ChatDataController Data;

    private ChatDataController CreateChatData() => new(app.Api, app.Paths, Resources, new(
        User: () => app.User(), InChats: () => app.Page.Value == Page.Chats, Active: () => app.Window().IsActive,
        Disposed: () => app.Disposed(), Closing: () => Closing, Demo: app.Demo,
        Blocked: () => app.Blocked(), Settings: () => app.Settings(),
        Media: () => chatMedia, Lifetime: app.Lifetime, Run: app.Run, Error: app.Error),
        new(InboxStatus: InboxStatus, ThreadStatus: ThreadStatus,
            Reset: ResetChats, RestoreMedia: () => { RefreshChatFavoriteMedia(); Voice.CleanupFiles(); },
            RestoreOutbox: RestoreChatOutbox, ResetGifCache: () => Attachments.ResetGifCache(),
            ClearEntrances: chatMessageEntrances.Clear, RefreshBadge: RefreshChatHeaderBadge,
            RenderInbox: RenderChatInbox, RefreshLoading: RefreshChatLoading, RefreshComposer: () => Composer.Refresh(),
            EnableMore: enabled => Search.More.IsEnabled = enabled,
            ShowRecipient: (recipient, changed) =>
            {
                chatName.Text = recipient.Username;
                if (changed) app.Run(() => UpdateChatAvatarAsync(recipient));
            },
            ThreadVisible: () => Columns.Selected || Columns.ActualWidth >= 760,
            ShowLatestAsync: () => { Columns.Selected = true; return ShowLatestChatAsync(); },
            StopRecordingAsync: () => Voice.LeaveThreadAsync(), LeaveThread: LeaveChatThread,
            SelectRecipient: recipient =>
            {
                Columns.Selected = true;
                chatName.Text = recipient.Username;
                app.Run(() => UpdateChatAvatarAsync(recipient));
                chatFloatingDate.IsVisible = false;
            },
            ShowThread: ShowChatThread, ResetScroll: chatScroll.Reset,
            RestoreAnchor: (id, y, offset) => chatScroll.Restore(id, y, offset),
            RequestBottom: () => RequestChatBottom(), PreparePage: PrepareChatPage,
            ReconcileAsync: FinishChatPageAsync, AtBottom: ChatIsAtBottom,
            FinishPage: () =>
            {
                chatPresentationDirty = true;
                chatViewport.InvalidateVisual();
                RefreshChatLoading();
                Composer.Refresh();
            }),
        new(() => Emoji.Close(), RefreshChatTimeline, clear => Composer.ClearConfirmedDraft(clear)));

    internal readonly ObservableCollection<ChatConversation> chatInboxItems = [];
    internal readonly ObservableCollection<ChatMessageItem> chatMessageItems = [];
    internal readonly ChatScrollController chatScroll = new();
    private bool chatScrollReconcileQueued;
    private ScrollViewer? chatDateViewer;
    private double chatDateOffset;
    internal bool ChatIsAtBottom()
    {
        var viewer = chatMessagesView.FindVisualChild<ScrollViewer>() as ScrollViewer;
        return chatScroll.AtBottom(viewer, viewer == null ? null : shell.Scrolls.GetValueOrDefault(viewer));
    }

    internal Task OpenAsync() => app.Pages.LoadAsync(new(Page.Chats), async _ =>
    {
        await Data.EnsureAccountAsync();
        await Data.RestoreHistoryAsync();
        Columns.Selected = Data.Recipient != null;
        RefreshChatTimeline();
        await Data.RefreshAsync();
    });

    internal void ResetChats()
    {
        Resources.CancelStarts(renew: true);
        Data.ResetEnvelopes();
        chatReplyLookups.Clear();
        Composer.PrepareReset();
        Voice.Reset(); Info.Close(); Search.CloseThread(); chatScroll.StopFollowing();
        Columns.ResetDetails(); Info.Reset(); Search.Reset();
        ClearChatSelection(); Composer.ClearReply(); CancelChatReads(); Emoji.Reset(); MessageMenu.Close(true);
        Data.StopAccount();
        Composer.ResetDelivery();
        ++chatAvatarGeneration;
        if (chatHeaderAvatar != null) chatHeaderAvatar.Source = Icons.Source("user", TextAppearance.MutedIcon);
        var persistenceClosing = Data.ClearAccount();
        ClearChatVisualCache();
        chatMessageItems.Clear(); chatInboxItems.Clear(); RefreshChatHeaderBadge();
        Attachments.Clear(clearSummaries: true); Composer.ClearAttachments();
        Data.AwaitRetirement(persistenceClosing);
        chatScroll.Reset();
        if (chatName != null)
        {
            chatName.Text = UiText.Get("chats.messages.heading"); chatFloatingDate.IsVisible = false;
            chatName.InvalidateMeasure(); Columns.Selected = false;
            Composer.SetText("");
            InboxStatus.Value = ThreadStatus.Value = "";
            Search.More.IsVisible = false;
            RefreshChatLoading();
            Composer.Refresh();
        }
    }

    private void CancelChatReads()
    {
        StopChatScrolling();
        Composer.CloseAttachMenu(); Music.ClosePicker(); Viewer.Close(true);
        Attachments.CancelAutomatic(); Attachments.CancelKlipy();
        Data.CancelReads();
        if (Composer.Surface != null) Composer.SetDragging(false);
        chatDateLayer?.ResetOverlay();
        foreach (var row in ChatRows) VisualTree.Visit(row.Attachments, child => { if (child is ChatPhotoFrame frame) frame.Stop(); });
    }

    internal void RenderChatInbox()
    {
        RefreshChatHeaderBadge();
        Search.RefreshSidebar();
        if (Search.Filtering) return;
        var visible = Data.Inbox.Ordered(Data.Workspace.Pins);
        ChatPageItems.Apply(chatInboxItems, visible, c => c.Id);
        Search.More.IsVisible = Data.ListCursor != null;
        inboxView.Refresh();
    }

    private void LeaveChatThread()
    {
        Composer.SaveDraft(); ClearChatSelection(); Composer.ClearReply(); Info.Close(); Search.LeaveThread();
        Data.Workspace = Data.Workspace with { SavedOpen = false };
        app.Window().PerformLayout(); RememberChatThread(); Composer.ClearAttachments(); CancelChatReads();
        Composer.Surface.SnapNextLayout();
        foreach (var row in ChatRows) row.Clear();
    }

    private void ShowChatThread(SoundCloudUser recipient)
    {
        chatThreadLoading.Reset();
        ThreadStatus.Value = "";
        Composer.RestoreDraft(recipient.Id);
        RefreshChatTimeline();
        // Returning from Saved Messages may reuse the same keyed timeline.
        // Its containers were cleared above, so explicitly bind them again even
        // when no message IDs or bodies changed on the server.
        chatMessagesView.ItemsSource.Invalidate();
        inboxView.Select(recipient.Id);
        if (chatScroll.AnchorId != null)
        {
            var index = chatMessageItems.ToList().FindIndex(item => item.Id == chatScroll.AnchorId);
            if (index >= 0) chatMessagesView.ScrollIntoView(index);
        }
        app.Window().PerformLayout();
    }

    private Func<ChatMessagePage, bool> PrepareChatPage(bool initial, bool older, long peer)
    {
        var viewer = chatMessagesView.FindVisualChild<ScrollViewer>() as ScrollViewer;
        return result =>
        {
            // Read the current viewport after every network/cache await. The
            // user can leave the bottom while that work is pending.
            var nearBottom = chatScroll.ToBottom || ChatIsAtBottom();
            var before = viewer == null ? ((double, double)?)null : (SmoothScroll.Maximum(viewer), viewer.VerticalOffset);
            var change = Data.MergePage(peer, result, initial, older, nearBottom, out var pendingId);
            var added = change.Added;
            var anchoredOlder = older && added.Length > 0 && CaptureChatReadingAnchor(viewer);
            if (!initial && !older) foreach (var message in added.TakeLast(20)) chatMessageEntrances.Add(message.Id);
            if (chatMessageEntrances.Count > 128) chatMessageEntrances.Clear();
            if (pendingId != null && change.Confirmed is { } confirmed)
            {
                var slot = chatMessageItems.ToList().FindIndex(m => m.Id == pendingId);
                if (slot >= 0) chatMessageItems[slot].Message = confirmed;
                chatMessageEntrances.Remove(confirmed.Id);
            }
            RefreshChatTimeline();
            if (anchoredOlder && chatScroll.AnchorId != null)
            {
                var anchorIndex = chatMessageItems.ToList().FindIndex(item => item.Id == chatScroll.AnchorId);
                if (anchorIndex >= 0) chatMessagesView.ScrollIntoView(anchorIndex);
            }
            if (initial || !older && nearBottom) RequestChatBottom(chatScroll.Animated);
            else if (older && added.Length > 0 && !anchoredOlder && before.HasValue) chatScroll.PreserveOffset(before.Value);
            ThreadStatus.Value = Data.Messages.Count == 0 ? UiText.Get("chats.message.first") : chatMessageItems.Count == 0 ? UiText.Get("chats.history.loadEarlier") : "";
            if (change.Latest is { } latest &&
                Data.Inbox.UpdateLatest(peer, latest)) RenderChatInbox();
            app.Window().PerformLayout();
            return nearBottom;
        };
    }

    private async Task FinishChatPageAsync()
    {
        RememberChatThread();
        Data.ReconcilePending();
        await Data.ConfirmCachedPendingAsync();
        Composer.Refresh();
    }

    internal void RequestChatBottom(bool animate = false)
    {
        if (!animate) StopChatScrolling();
        chatScroll.RequestBottom(animate);
        chatViewport.InvalidateArrange();
        chatViewport.InvalidateVisual();
    }

    internal void ArrangeChatScroll()
    {
        // Only presentation replenishes this budget. Reposting layout to the
        // dispatcher does not yield to native input or advance animation clocks.
        chatScroll.Presented();
        if (app.Disposed() || !shell.Workspace().IsVisible || app.Page.Value != Page.Chats || app.Window().WindowState == WindowState.Minimized) return;
        if (chatMessagesView.FindVisualChild<ScrollViewer>() is not ScrollViewer currentViewer) return;
        foreach (var control in new FrameworkElement[] { chatInbox, chatMessagesView, Search.PeopleSearch })
            if (control.FindVisualChild<ScrollViewer>() is ScrollViewer scroll)
            {
                scroll.HorizontalScroll = ScrollMode.Disabled;
                if (!shell.Scrolls.ContainsKey(scroll))
                    shell.Scrolls[scroll] = new SmoothScroll(scroll)
                    {
                        Enabled = app.Settings().SmoothScrolling,
                        UserScrolling = control == chatMessagesView ? BeginChatUserScroll : null,
                        DirectUserScrolling = control == chatMessagesView ? chatScroll.CancelRestoration : null,
                        // The virtual presenter also corrects offsets when media
                        // heights refine outside an explicit anchor restoration.
                        // Direct input cancels the motion via its own callback.
                        RestoringAnchor = control == chatMessagesView ? () => true : null,
                        Advanced = control == chatMessagesView ? chatScroll.Advanced : null
                    };
            }
        // Animated layer roots can bypass FrameRendered. At actual presentation
        // keep pending anchor/bottom corrections alive until they settle, even
        // when a final child layout invalidation was consumed by its ancestor.
        if ((chatScroll.RestoreOffset != null || chatScroll.ToBottom) && !chatScrollReconcileQueued)
        {
            chatScrollReconcileQueued = true;
            Application.Current.Dispatcher!.BeginInvoke(() =>
            {
                chatScrollReconcileQueued = false;
                if (app.Disposed() || app.Page.Value != Page.Chats) return;
                chatViewport.InvalidateArrange(); app.Window().InvalidateVisual();
            });
        }
        var geometry = (currentViewer.Bounds, currentViewer.VerticalOffset, SmoothScroll.Maximum(currentViewer), Attachments.ActiveLoads);
        if (!chatPresentationDirty && chatPresentationGeometry == geometry && !Columns.Animating && !Composer.Surface.IsResizing) return;
        chatPresentationDirty = false; chatPresentationGeometry = geometry;
        foreach (var row in ChatRows.Where(r => !r.Bound && r.Message != null).ToArray()) row.Clear();
        if (chatMessagesView.FindVisualChild<ScrollViewer>() is not ScrollViewer viewer) return;
        if (chatDateViewer != viewer)
        {
            if (chatDateViewer != null) chatDateViewer.ScrollChanged -= OnChatDateScroll;
            chatDateViewer = viewer; chatDateOffset = viewer.VerticalOffset;
            viewer.ScrollChanged += OnChatDateScroll;
        }
        RefreshChatDateOverlay();
        if (Data.Recipient != null)
            foreach (var row in ChatRows.Where(r => r.Bound && r.Message != null && r.Root.Bounds.Bottom > viewer.Bounds.Y && r.Root.Bounds.Y < viewer.Bounds.Bottom).OrderBy(r => r.Root.Bounds.Y))
                Attachments.QueuePreview(row.Message!, Data.Recipient.Id);
        if (!Data.JumpingLatest && chatScroll.RestoreOffset == null && !chatScroll.ToBottom && !Data.WindowBusy && !Data.ThreadBusy && Data.Messages.Count > 0)
        {
            var prefetch = Math.Clamp(viewer.ActualHeight * .5, 96, 400);
            if (viewer.VerticalOffset < prefetch && DateTimeOffset.UtcNow >= Data.OlderRetryAfter &&
                (Data.MessageCursor != null || Data.History != null && Data.OlderCacheBoundary != Data.Messages[0].Id))
                app.Run(() => ShiftChatWindowAsync(true));
            else if (Data.WindowHasNewer && SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 48) app.Run(() => ShiftChatWindowAsync(false));
        }
        if (app.Window().IsActive && !chatScroll.Animated && !Data.WindowHasNewer && !Data.WindowBusy &&
            ChatIsAtBottom() && chatScroll.WasAtBottom && Data.ThreadLoaded && !Data.ThreadBusy &&
            app.User() is { } user && app.Api.Session is { } session && Data.Recipient is { } peer &&
            Data.Unread.States.GetValueOrDefault(peer.Id) is { Count: > 0 })
            app.Run(() => Data.MarkReadAsync(session, user.Id, peer.Id, Data.Revision));
    }

    private void StopChatScrolling()
    {
        if (chatDateViewer != null && shell.Scrolls.TryGetValue(chatDateViewer, out var motion)) motion.Stop();
    }

    internal void BeginChatUserScroll()
    {
        if (chatScroll.Animated) StopChatScrolling();
        Data.CancelJump();
        chatScroll.UserScrolled();
        foreach (var row in ChatRows) row.FollowMediaResize = false;
    }

    private bool SynchronizeChatScroll()
    {
        if (app.Page.Value != Page.Chats || chatMessagesView.FindVisualChild<ScrollViewer>() is not ScrollViewer viewer) return false;
        return chatScroll.Synchronize(viewer, shell.Scrolls.GetValueOrDefault(viewer), app.Window().DpiScale,
            Composer.Surface is { IsResizing: true } || Columns.Animating, LocateChatAnchor, ChatGeometryAnimating);
    }

    private double? LocateChatAnchor(string id, bool bubble)
    {
        var row = ChatRows.FirstOrDefault(r => r.Bound && r.Message?.Id == id && r.Root.ActualHeight > 0);
        return row == null ? null : bubble ? row.Bubble.Bounds.Y : row.Root.Bounds.Y;
    }

    private bool ChatGeometryAnimating() => Columns.Animating ||
        ChatRows.Any(row => row.Bound && (row.Reactions.Animating || row.Content.ResizeAnimationRunning));

    private void OnChatDateScroll()
    {
        chatViewport.InvalidateVisual();
        chatPresentationDirty = true;
        if (chatDateViewer is not { } viewer || Math.Abs(chatDateOffset - viewer.VerticalOffset) < .1) return;
        chatViewport.InvalidateArrange();
        chatDateOffset = viewer.VerticalOffset;
        if (app.Page.Value == Page.Chats && chatScroll.RestoreOffset == null && !chatScroll.ToBottom && chatScroll.Prepend == null) chatDateLayer.Pulse();
        RefreshChatDateOverlay();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Closing = true;
        app.Page.Changed -= PageChanged;
        app.Page.Changed -= RefreshHeader;
        app.SignedIn.Changed -= RefreshChatHeaderBadge;
        Resources.CancelStarts(renew: false);
        MessageMenu.Close(true);
        Emoji.Dispose();
        Composer.SaveDraft();
        Voice.CleanupFiles();
        RememberChatThread();
        Data.RetireHistory();
        Search.Dispose();
        PollTimer.Dispose();
        CancelChatReads();
        Viewer.Dispose();
        Info.Dispose();
        if (chatDateViewer != null) chatDateViewer.ScrollChanged -= OnChatDateScroll;
        chatDateLayer.Dispose(); Voice.Dispose();
        Composer.Dispose();
        foreach (var row in ChatRows) row.Clear();
        Data.Polling.Dispose();
        Data.CancelAccount();
        chatInboxLoading.Dispose(); chatThreadLoading.Dispose(); Attachments.Clear(clearSummaries: true); ClearChatVisualCache(); chatMedia.Dispose(); klipy.Dispose();
    }
}
