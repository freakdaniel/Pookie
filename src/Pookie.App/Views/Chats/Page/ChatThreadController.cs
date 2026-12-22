using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Presents the active thread, reconciles outgoing rows and locates messages across history pages.</summary>
internal sealed class ChatThreadController(ChatPageContext app, ChatDataController Data, ChatInboxController Inbox,
    ChatMessageList Messages, ChatScrollCoordinator Scroll, ChatComposerController Composer, ChatInfoController Info,
    ChatSearchController Search, ChatMediaController Attachments, ObservableValue<string> ThreadStatus)
{
    internal void Show(SoundCloudUser recipient)
    {
        Messages.Loading.Reset();
        ThreadStatus.Value = "";
        Composer.RestoreDraft(recipient.Id);
        Refresh();
        // Returning from Saved Messages may reuse the same keyed timeline.
        // Its containers were cleared above, so explicitly bind them again even
        // when no message IDs or bodies changed on the server.
        Messages.Control.ItemsSource.Invalidate();
        Inbox.View.Select(recipient.Id);
        if (Scroll.State.AnchorId != null)
        {
            var index = Messages.IndexOf(Scroll.State.AnchorId);
            if (index >= 0) Messages.Control.ScrollIntoView(index);
        }
        app.Window().PerformLayout();
    }

    internal Func<ChatMessagePage, bool> PreparePage(bool initial, bool older, long peer)
    {
        var viewer = Messages.Control.FindVisualChild<ScrollViewer>() as ScrollViewer;
        return result =>
        {
            // Read the current viewport after every network/cache await. The
            // user can leave the bottom while that work is pending.
            var nearBottom = Scroll.State.ToBottom || Scroll.AtBottom();
            var before = viewer == null ? ((double, double)?)null : (SmoothScroll.Maximum(viewer), viewer.VerticalOffset);
            var change = Data.MergePage(peer, result, initial, older, nearBottom, out var pendingId);
            var added = change.Added;
            var anchoredOlder = older && added.Length > 0 && Scroll.CaptureAnchor(viewer);
            if (!initial && !older) foreach (var message in added.TakeLast(20)) Messages.Entrances.Add(message.Id);
            if (Messages.Entrances.Count > 128) Messages.Entrances.Clear();
            if (pendingId != null && change.Confirmed is { } confirmed)
                Messages.Confirm(pendingId, confirmed);
            Refresh();
            if (anchoredOlder && Scroll.State.AnchorId != null)
            {
                var anchorIndex = Messages.IndexOf(Scroll.State.AnchorId);
                if (anchorIndex >= 0) Messages.Control.ScrollIntoView(anchorIndex);
            }
            if (initial || !older && nearBottom) Scroll.RequestBottom(Scroll.State.Animated);
            else if (older && added.Length > 0 && !anchoredOlder && before.HasValue) Scroll.State.PreserveOffset(before.Value);
            ThreadStatus.Value = Data.Messages.Count == 0 ? UiText.Get("chats.message.first") : Messages.Items.Count == 0 ? UiText.Get("chats.history.loadEarlier") : "";
            if (change.Latest is { } latest &&
                Data.Inbox.UpdateLatest(peer, latest)) Inbox.Render();
            app.Window().PerformLayout();
            return nearBottom;
        };
    }

    internal async Task ReconcileAsync()
    {
        Scroll.Remember();
        Data.ReconcilePending();
        await Data.ConfirmCachedPendingAsync();
        Composer.Refresh();
    }

    internal void Refresh()
    {
        Messages.Dirty = true;
        var rows = Data.Thread.Visible(Data.AccountId, Data.Recipient?.Id ?? 0);
        if (Data.Recipient != null && Data.Outgoing.TryGetValue(Data.Recipient.Id, out var outgoing) && !ChatProtocol.Project(outgoing.Message, Data.AccountId, Data.Recipient.Id).IsReaction) rows.Add(outgoing.Message);
        var desired = Messages.Apply(rows);
        foreach (var row in Messages.Rows)
        {
            if (row.Bound && row.Message != null && desired.FirstOrDefault(item => item.Key == row.ItemKey) is { } item)
            {
                row.Bind(item.Message);
                row.ItemKey = item.Key;
            }
            else
            {
                row.RefreshDelivery();
                row.RefreshDate();
            }
            if (row.Bound && row.Message is { } message && Data.Recipient != null && Data.FindOutgoing(message) == null && ChatMediaReference.Parse(message.Body) != null && Attachments.Cache.Find(message) == null &&
                !Attachments.IsRequested(ChatMediaCache.Key(message, Data.Recipient.Id)))
                Attachments.QueuePreview(message, Data.Recipient.Id);
        }
        Inbox.View.Refresh();
        RefreshLoading();
    }

    internal void RestoreOutbox()
    {
        foreach (var pending in Data.Pending.Values)
            Data.Outgoing[pending.RecipientId] = new(new ChatMessage($"pending:{pending.RecipientId}:{pending.CreatedAt.UtcTicks}", Data.AccountId, pending.Body, pending.CreatedAt) { ClientContent = pending.ClientContent },
                Data.Drafts.GetValueOrDefault(pending.RecipientId, pending.Body), [], null)
            { State = ChatDelivery.Failed, Error = UiText.Get("chats.send.unconfirmedHint"), BeforeSendIds = pending.BeforeIds?.ToHashSet() ?? [] };
    }

    internal void RefreshLoading()
    {
        Inbox.Loading.SetLoading(Data.InboxBusy && !Data.ListLoaded && Data.Conversations.Count == 0 && !Search.Filtering);
        Messages.Loading.SetLoading(Data.ThreadBusy && !Data.ThreadLoaded && Data.Messages.Count == 0 && Data.Outgoing.GetValueOrDefault(Data.Recipient?.Id ?? 0) == null);
    }

    internal async Task JumpAsync(long peer, string id, bool keepDetails = false)
    {
        var account = Data.AccountId;
        var user = Data.Conversations.FirstOrDefault(c => c.Recipient.Id == peer)?.Recipient;
        if (user == null)
        {
            try { user = await app.Api.GetUserAsync(peer, Data.ReadToken()); }
            catch (Exception error) when (error is HttpRequestException or SoundCloudException) { ThreadStatus.Value = UiText.Get("chats.contact.unavailable"); return; }
        }
        if (account != Data.AccountId) return;
        await Data.SelectAsync(user);
        if (Data.History == null || account != Data.AccountId || Data.Recipient?.Id != peer) return;
        if (!Data.Messages.Any(m => m.Id == id))
        {
            var cached = await Data.History.LoadWindowAsync(peer, id, token: Data.ReadToken());
            if (!cached.Messages.Any(m => m.Id == id))
            {
                ThreadStatus.Value = UiText.Get("chats.message.loadingOriginal");
                var cursor = (string?)null; var visited = new HashSet<string>();
                do
                {
                    var result = await Data.GetMessagesAsync(Data.AccountId, peer, cursor, Data.ReadToken());
                    await Data.CachePageAsync(Data.AccountId, peer, result, cursor, Data.ReadToken());
                    if (Data.Recipient?.Id != peer) return;
                    if (result.Messages.Any(m => m.Id == id)) break;
                    cursor = result.NextHref;
                } while (cursor != null && visited.Add(cursor));
                cached = await Data.History.LoadWindowAsync(peer, id, token: Data.ReadToken());
            }
            if (Data.Recipient?.Id != peer) return;
            if (!cached.Messages.Any(m => m.Id == id)) { ThreadStatus.Value = UiText.Get("chats.reply.originalUnavailable"); return; }
            Data.Thread.Replace(cached.Messages, Data.MessageCursor, Data.WindowHasNewer); Refresh();
        }
        if (!keepDetails) Info.Close();
        Scroll.State.UserScrolled(); Scroll.State.CancelRestoration();
        var index = Messages.IndexOf(id);
        if (index >= 0) { Messages.Control.ScrollIntoView(index); app.Window().PerformLayout(); foreach (var row in Messages.Rows.Where(r => r.Message?.Id == id)) row.Highlight(); }
        ThreadStatus.Value = "";
    }
}
