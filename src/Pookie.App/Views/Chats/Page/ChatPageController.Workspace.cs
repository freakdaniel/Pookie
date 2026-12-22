using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    internal StackPanel chatSelectionBar = null!;
    private TextBlock chatSelectionLabel = null!;
    internal readonly HashSet<string> Selected = [];
    private long chatAvatarGeneration;
    internal void CaptureChatPanelAnchor()
    {
        if (app.Page.Value == Page.Chats && (chatScroll.WasAtBottom || chatScroll.ToBottom || ChatIsAtBottom())) { chatScroll.FollowResize(); return; }
        if (app.Page.Value != Page.Chats || chatScroll.ToBottom || chatScroll.RestoreOffset != null || chatMessagesView.FindVisualChild<ScrollViewer>() is not ScrollViewer viewer) return;
        var row = ChatRows.Where(r => r.Bound && r.Message != null && r.Root.Bounds.Bottom > viewer.Bounds.Y + 1 && r.Root.Bounds.Y < viewer.Bounds.Bottom).OrderBy(r => r.Root.Bounds.Y).FirstOrDefault();
        if (row == null) return;
        chatScroll.Restore(row.Message!.Id, row.Root.Bounds.Y - viewer.Bounds.Y, viewer.VerticalOffset);
    }

    internal void ToggleChatPin(long peer)
    {
        Data.Workspace = Data.Workspace with { Pins = Data.Workspace.Pins.Contains(peer) ? Data.Workspace.Pins.Where(p => p != peer).ToArray() : Data.Workspace.Pins.Append(peer).ToArray() };
        Data.SaveWorkspace(); RenderChatInbox();
    }

    private string ChatCopyText(ChatMessage message)
    {
        if (ChatMediaReference.Parse(message.Body) != null)
        {
            var summary = Attachments.Cache.SummaryFor(message, Data.Recipient?.Id ?? 0);
            return !string.IsNullOrEmpty(summary?.Caption) ? summary.Caption : summary?.Label ?? UiText.Get("chats.attachment.label");
        }
        return ChatProtocol.Project(message, Data.AccountId, Data.Recipient?.Id ?? 0).Text;
    }

    private FrameworkElement ChatSelectionView()
    {
        chatSelectionLabel = new TextBlock().FontSize(13).CenterVertical();
        chatSelectionBar = new StackPanel().Horizontal().Spacing(6).Children(chatSelectionLabel,
            TrackButtons.Icon(Icons.View("copy", 18), () => shell.Copy(string.Join(Environment.NewLine, chatMessageItems.Where(m => Selected.Contains(m.Id)).Select(m => ChatCopyText(m.Message)))), TrackButtons.Glass, 34).Hint(UiText.Get("chats.selection.copyInOrder")),
            TrackButtons.Icon(Icons.View("x-mark", 18), ClearChatSelection, TrackButtons.Text, 34));
        chatSelectionBar.IsVisible = false; return chatSelectionBar;
    }

    internal void ToggleChatSelection(ChatMessage message)
    { if (!Selected.Add(message.Id)) Selected.Remove(message.Id); RefreshChatSelection(); }
    internal void ClearChatSelection() { Selected.Clear(); RefreshChatSelection(); }
    private void RefreshChatSelection()
    {
        if (chatSelectionBar == null) return;
        chatSelectionBar.IsVisible = Selected.Count > 0; chatSelectionLabel.Text = UiText.Format("chats.selection.count", Selected.Count);
        foreach (var row in ChatRows) row.Root.Background = Selected.Contains(row.Message?.Id ?? "") ? Color.FromArgb(35, 128, 196, 249) : Color.Transparent;
    }

    private async Task JumpChatMessageAsync(long peer, string id, bool keepDetails = false)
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
            Data.Thread.Replace(cached.Messages, Data.MessageCursor, Data.WindowHasNewer); RefreshChatTimeline();
        }
        if (!keepDetails) Info.Close();
        chatScroll.UserScrolled(); chatScroll.CancelRestoration();
        var index = chatMessageItems.ToList().FindIndex(m => m.Id == id);
        if (index >= 0) { chatMessagesView.ScrollIntoView(index); app.Window().PerformLayout(); foreach (var row in ChatRows.Where(r => r.Message?.Id == id)) row.Highlight(); }
        ThreadStatus.Value = "";
    }

    private async Task UpdateChatAvatarAsync(SoundCloudUser peer)
    {
        var generation = ++chatAvatarGeneration; var revision = Data.Revision;
        chatHeaderAvatar.Source = Icons.Source("user", TextAppearance.MutedIcon);
        var avatar = await catalog.Artwork.SharedArtworkAsync(peer.AvatarUrl);
        if (!app.Disposed() && Data.Revision == revision && generation == chatAvatarGeneration && Data.Recipient?.Id == peer.Id)
            chatHeaderAvatar.Source = avatar is null ? Icons.Source("user", TextAppearance.MutedIcon) : avatar;
    }
}
