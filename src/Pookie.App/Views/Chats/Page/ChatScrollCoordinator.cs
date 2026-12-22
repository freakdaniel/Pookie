using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Coordinates viewport presentation, reading anchors, history paging and automatic read receipts.</summary>
internal sealed class ChatScrollCoordinator(ChatPageContext app, ChatPageShell shell, ChatDataController Data,
    ChatMessageList Messages, ChatInboxController Inbox, ChatComposerController Composer,
    ChatSearchController Search, ChatMediaController Attachments, Func<ChatColumns> columns,
    Action refreshTimeline) : IDisposable
{
    private (Rect Bounds, double Offset, double Maximum, int Loads) chatPresentationGeometry;
    internal readonly ChatScrollController State = new();
    private bool chatScrollReconcileQueued;
    private ScrollViewer? chatDateViewer;
    private double chatDateOffset;

    internal bool AtBottom()
    {
        var viewer = Messages.Control.FindVisualChild<ScrollViewer>() as ScrollViewer;
        return State.AtBottom(viewer, viewer == null ? null : shell.Scrolls.GetValueOrDefault(viewer));
    }

    internal void RequestBottom(bool animate = false)
    {
        if (!animate) Stop();
        State.RequestBottom(animate);
        Messages.Viewport.InvalidateArrange();
        Messages.Viewport.InvalidateVisual();
    }

    internal void FramePresented()
    {
        // Only presentation replenishes this budget. Reposting layout to the
        // dispatcher does not yield to native input or advance animation clocks.
        State.Presented();
        if (app.Disposed() || !shell.Workspace().IsVisible || app.Page.Value != Page.Chats || app.Window().WindowState == WindowState.Minimized) return;
        if (Messages.Control.FindVisualChild<ScrollViewer>() is not ScrollViewer currentViewer) return;
        foreach (var control in new FrameworkElement[] { Inbox.Control, Messages.Control, Search.PeopleSearch })
            if (control.FindVisualChild<ScrollViewer>() is ScrollViewer scroll)
            {
                scroll.HorizontalScroll = ScrollMode.Disabled;
                if (!shell.Scrolls.ContainsKey(scroll))
                    shell.Scrolls[scroll] = new SmoothScroll(scroll)
                    {
                        Enabled = app.Settings().SmoothScrolling,
                        UserScrolling = control == Messages.Control ? BeginUserScroll : null,
                        DirectUserScrolling = control == Messages.Control ? State.CancelRestoration : null,
                        // The virtual presenter also corrects offsets when media
                        // heights refine outside an explicit anchor restoration.
                        // Direct input cancels the motion via its own callback.
                        RestoringAnchor = control == Messages.Control ? () => true : null,
                        Advanced = control == Messages.Control ? State.Advanced : null
                    };
            }
        // Animated layer roots can bypass FrameRendered. At actual presentation
        // keep pending anchor/bottom corrections alive until they settle, even
        // when a final child layout invalidation was consumed by its ancestor.
        if ((State.RestoreOffset != null || State.ToBottom) && !chatScrollReconcileQueued)
        {
            chatScrollReconcileQueued = true;
            Application.Current.Dispatcher!.BeginInvoke(() =>
            {
                chatScrollReconcileQueued = false;
                if (app.Disposed() || app.Page.Value != Page.Chats) return;
                Messages.Viewport.InvalidateArrange(); app.Window().InvalidateVisual();
            });
        }
        var geometry = (currentViewer.Bounds, currentViewer.VerticalOffset, SmoothScroll.Maximum(currentViewer), Attachments.ActiveLoads);
        if (!Messages.Dirty && chatPresentationGeometry == geometry && !columns().Animating && !Composer.Surface.IsResizing) return;
        Messages.Dirty = false; chatPresentationGeometry = geometry;
        foreach (var row in Messages.Rows.Where(r => !r.Bound && r.Message != null).ToArray()) row.Clear();
        if (Messages.Control.FindVisualChild<ScrollViewer>() is not ScrollViewer viewer) return;
        if (chatDateViewer != viewer)
        {
            if (chatDateViewer != null) chatDateViewer.ScrollChanged -= OnChatDateScroll;
            chatDateViewer = viewer; chatDateOffset = viewer.VerticalOffset;
            viewer.ScrollChanged += OnChatDateScroll;
        }
        RefreshChatDateOverlay();
        if (Data.Recipient != null)
            foreach (var row in Messages.Rows.Where(r => r.Bound && r.Message != null && r.Root.Bounds.Bottom > viewer.Bounds.Y && r.Root.Bounds.Y < viewer.Bounds.Bottom).OrderBy(r => r.Root.Bounds.Y))
                Attachments.QueuePreview(row.Message!, Data.Recipient.Id);
        if (!Data.JumpingLatest && State.RestoreOffset == null && !State.ToBottom && !Data.WindowBusy && !Data.ThreadBusy && Data.Messages.Count > 0)
        {
            var prefetch = Math.Clamp(viewer.ActualHeight * .5, 96, 400);
            if (viewer.VerticalOffset < prefetch && DateTimeOffset.UtcNow >= Data.OlderRetryAfter &&
                (Data.MessageCursor != null || Data.History != null && Data.OlderCacheBoundary != Data.Messages[0].Id))
                app.Run(() => ShiftChatWindowAsync(true));
            else if (Data.WindowHasNewer && SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 48) app.Run(() => ShiftChatWindowAsync(false));
        }
        if (app.Window().IsActive && !State.Animated && !Data.WindowHasNewer && !Data.WindowBusy &&
            AtBottom() && State.WasAtBottom && Data.ThreadLoaded && !Data.ThreadBusy &&
            app.User() is { } user && app.Api.Session is { } session && Data.Recipient is { } peer &&
            Data.Unread.States.GetValueOrDefault(peer.Id) is { Count: > 0 })
            app.Run(() => Data.MarkReadAsync(session, user.Id, peer.Id, Data.Revision));
    }

    internal void Stop()
    {
        if (chatDateViewer != null && shell.Scrolls.TryGetValue(chatDateViewer, out var motion)) motion.Stop();
    }

    internal void BeginUserScroll()
    {
        if (State.Animated) Stop();
        Data.CancelJump();
        State.UserScrolled();
        foreach (var row in Messages.Rows) row.FollowMediaResize = false;
    }

    internal bool Synchronize()
    {
        if (app.Page.Value != Page.Chats || Messages.Control.FindVisualChild<ScrollViewer>() is not ScrollViewer viewer) return false;
        return State.Synchronize(viewer, shell.Scrolls.GetValueOrDefault(viewer), app.Window().DpiScale,
            Composer.Surface is { IsResizing: true } || columns().Animating, LocateChatAnchor, ChatGeometryAnimating);
    }

    private double? LocateChatAnchor(string id, bool bubble)
    {
        var row = Messages.Rows.FirstOrDefault(r => r.Bound && r.Message?.Id == id && r.Root.ActualHeight > 0);
        return row == null ? null : bubble ? row.Bubble.Bounds.Y : row.Root.Bounds.Y;
    }

    private bool ChatGeometryAnimating() => columns().Animating ||
        Messages.Rows.Any(row => row.Bound && (row.Reactions.Animating || row.Content.ResizeAnimationRunning));

    private void OnChatDateScroll()
    {
        Messages.Viewport.InvalidateVisual();
        Messages.Dirty = true;
        if (chatDateViewer is not { } viewer || Math.Abs(chatDateOffset - viewer.VerticalOffset) < .1) return;
        Messages.Viewport.InvalidateArrange();
        chatDateOffset = viewer.VerticalOffset;
        if (app.Page.Value == Page.Chats && State.RestoreOffset == null && !State.ToBottom && State.Prepend == null) Messages.DateLayer.Pulse();
        RefreshChatDateOverlay();
    }

    internal (string Id, double Y, double Offset)? ReadAnchor(ScrollViewer? viewer)
    {
        if (viewer == null) return null;
        var anchor = Messages.Rows.Where(r => r.Bound && r.Message != null && r.Root.Bounds.Bottom > viewer.Bounds.Y + 1 &&
            r.Root.Bounds.Y < viewer.Bounds.Bottom).OrderBy(r => r.Root.Bounds.Y).FirstOrDefault();
        if (anchor == null) return null;
        return (anchor.Message!.Id, anchor.Bubble.Bounds.Y - viewer.Bounds.Y, viewer.VerticalOffset);
    }

    internal bool CaptureAnchor(ScrollViewer? viewer)
    {
        if (ReadAnchor(viewer) is not { } anchor) return false;
        RestoreAnchor(anchor); return true;
    }

    private void RestoreAnchor((string Id, double Y, double Offset) anchor)
    {
        // Prepending can remove this row's date badge. Anchor the bubble itself
        // so the text stays put even when that decoration changes height.
        State.Restore(anchor.Id, anchor.Y, anchor.Offset, bubble: true);
    }

    private Task ShiftChatWindowAsync(bool older) => Data.ShiftWindowAsync(older,
        readAnchor: () => ReadAnchor(Messages.Control.FindVisualChild<ScrollViewer>() as ScrollViewer),
        present: anchor =>
        {
            if (anchor is { } reading) RestoreAnchor(reading);
            refreshTimeline();
            if (State.AnchorId != null)
            {
                var index = Messages.IndexOf(State.AnchorId);
                if (index >= 0) Messages.Control.ScrollIntoView(index);
            }
            app.Window().PerformLayout();
            Remember();
        },
        invalidate: () =>
        {
            Messages.Dirty = true;
            Messages.Viewport.InvalidateVisual();
        });

    internal Task ShowLatestAsync() => Data.ShowLatestAsync(
        requestBottom: () => RequestBottom(animate: true),
        cancelRestore: State.CancelRestoration,
        present: () =>
        {
            refreshTimeline();
            app.Window().PerformLayout();
        });

    internal void Remember()
    {
        if (Data.Recipient == null || !Data.ThreadLoaded) return;
        var viewer = Messages.Control.FindVisualChild<ScrollViewer>() as ScrollViewer;
        var anchor = viewer == null ? null : Messages.Rows.Where(r => r.Bound && r.Message != null && r.Root.Bounds.Bottom > viewer.Bounds.Y + 1 && r.Root.Bounds.Y < viewer.Bounds.Bottom)
            .OrderBy(r => r.Root.Bounds.Y).FirstOrDefault();
        var y = anchor == null || viewer == null ? 0 : anchor.Root.Bounds.Y - viewer.Bounds.Y;
        var bottom = AtBottom();
        Data.RememberThread(State.RestoreOffset ?? viewer?.VerticalOffset ?? 0, bottom, anchor?.Message?.Id, y);
    }

    internal void CapturePanelAnchor()
    {
        if (app.Page.Value == Page.Chats && (State.WasAtBottom || State.ToBottom || AtBottom())) { State.FollowResize(); return; }
        if (app.Page.Value != Page.Chats || State.ToBottom || State.RestoreOffset != null || Messages.Control.FindVisualChild<ScrollViewer>() is not ScrollViewer viewer) return;
        var row = Messages.Rows.Where(r => r.Bound && r.Message != null && r.Root.Bounds.Bottom > viewer.Bounds.Y + 1 && r.Root.Bounds.Y < viewer.Bounds.Bottom).OrderBy(r => r.Root.Bounds.Y).FirstOrDefault();
        if (row == null) return;
        State.Restore(row.Message!.Id, row.Root.Bounds.Y - viewer.Bounds.Y, viewer.VerticalOffset);
    }

    private void RefreshChatDateOverlay()
    {
        if (Data.Recipient == null || Messages.Items.Count == 0 || Messages.Control.FindVisualChild<ScrollViewer>() is not ScrollViewer viewer)
        { Messages.DateLayer.ResetOverlay(); return; }
        var top = viewer.Bounds.Y;
        var rows = Messages.Rows.Where(r => r.Bound && r.Message != null && r.Root.ActualHeight > 0).OrderBy(r => r.Root.Bounds.Y).ToArray();
        foreach (var row in rows) row.DateBadge.Opacity = 1;
        var visible = rows.FirstOrDefault(r => r.Root.Bounds.Bottom > top + 30 && r.Root.Bounds.Y < viewer.Bounds.Bottom);
        if (visible?.Message == null) { Messages.DateLayer.ResetOverlay(); return; }
        var day = visible.Message.SentAt.ToLocalTime().Date;
        var original = rows.FirstOrDefault(r => r.Message!.SentAt.ToLocalTime().Date == day && r.DateBadge.IsVisible);
        var pinned = viewer.VerticalOffset > 24 && (original == null || original.DateBadge.Bounds.Y < top + 8);
        var y = original != null && !pinned ? original.DateBadge.Bounds.Y - Messages.DateLayer.Bounds.Y : top - Messages.DateLayer.Bounds.Y + 8;
        var next = rows.FirstOrDefault(r => r.DateBadge.IsVisible && r.Message!.SentAt.ToLocalTime().Date > day && r.DateBadge.Bounds.Y > top);
        if (next != null) y = Math.Min(y, next.DateBadge.Bounds.Y - Messages.DateLayer.Bounds.Y - Math.Max(26, Messages.FloatingDate.DesiredSize.Height) - 6);
        Messages.FloatingDateText.Text = ChatPresentation.Day(visible.Message.SentAt);
        Messages.DateLayer.Place(visible.Root.Bounds.X + visible.Root.ActualWidth / 2 - Messages.DateLayer.Bounds.X, y, pinned);
        if (original != null && Messages.FloatingDate.IsVisible && original.DateBadge.Bounds.Bottom > top)
            original.DateBadge.Opacity = 1 - Messages.FloatingDate.Opacity;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (chatDateViewer != null) chatDateViewer.ScrollChanged -= OnChatDateScroll;
        Messages.DateLayer.Dispose();
    }
}
