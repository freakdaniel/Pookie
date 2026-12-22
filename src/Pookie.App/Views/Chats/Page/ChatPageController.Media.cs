using Pookie.SoundCloud;
using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    internal readonly ChatMediaController Attachments;
    internal readonly ChatMediaPresenter MediaView;
    internal readonly ChatMediaLifetime Resources;
    internal readonly ChatVoiceController Voice;
    internal readonly ChatMediaViewer Viewer;

    private (ChatMediaController, ChatMediaPresenter, ChatVoiceController, ChatMediaViewer) CreateChatComponents()
    {
        var session = new ChatMediaSession(
            Account: () => app.User()?.Id, Peer: () => Data.Recipient?.Id, Revision: () => Data.Revision,
            Disposed: () => app.Disposed(), Settings: () => app.Settings(),
            AccountToken: () => Data.AccountLifetime?.Token ?? app.Lifetime, ReadToken: Data.ReadToken,
            Hosting: () => chatMedia, Klipy: () => klipy, History: () => Data.History, Run: app.Run);
        var (attachments, presenter) = CreateChatMedia(session);
        var media = new ChatPlaybackContext(session, Resources, attachments, () => Closing,
            () => Composer.Input, () => ChatRows, ThreadStatus, audio.Suspend, audio.Restore);
        var recording = new ChatVoiceController(media, Composer.AttachmentDraft, new(
            Account: () => Data.AccountId, Ready: () => Data.Ready, Root: app.Paths.Root,
            Messages: () => Data.Messages,
            Sending: () => Composer.Sending, Pending: Data.Pending.ContainsKey, SendAsync: Composer.SendAsync,
            Composer: () => Composer.Layout, RefreshComposer: Composer.Refresh,
            Workspace: () => Data.Workspace, StoreDraft: Composer.StoreVoiceDraft, SaveWorkspace: Data.SaveWorkspace,
            SaveDraft: Composer.SaveDraft, UpdateAttachments: Composer.UpdateAttachments, ClearAttachments: Composer.ClearAttachments,
            CloseViewerAsync: () => Viewer.CloseForVoiceAsync()));
        var gallery = new ChatMediaViewer(media, recording, shell.ArtworkMenu, new(
            Window: () => app.Window(), InChats: () => app.Page.Value == Page.Chats,
            Timeline: () => chatMessageItems.Select(item => item.Message), SaveAsync: SaveChatAttachmentAsync,
            Button: views.PlayerButton, Slider: views.Slider, Hovers: views.Hovers));
        return (attachments, presenter, recording, gallery);
    }

    private (ChatMediaController, ChatMediaPresenter) CreateChatMedia(ChatMediaSession session)
    {
        var downloads = new ChatMediaController(session, NeedsChatPreview, VisibleInThread, Data.WriteCurrent);
        var bindings = new ChatMediaViewBindings(
            Window: () => app.Window(), Rows: () => ChatRows, ChatAccount: () => Data.AccountId,
            Outgoing: Data.FindOutgoing, Active: ChatMediaActive,
            VideoVisible: row => ChatMediaActive() && !Viewer.Open.Value && ((FrameworkElement)Columns.Children[1]).IsVisible &&
                row.Bubble.Bounds.Bottom > chatViewport.Bounds.Y && row.Bubble.Bounds.Y < chatViewport.Bounds.Bottom,
            AutoPlayVideo: () => !Closing && app.Settings().ChatAutoPlayVideo,
            AnimationVisible: AnimationVisible, AtBottom: ChatIsAtBottom,
            Following: () => chatScroll.ToBottom || chatScroll.WasAtBottom,
            RequestBottom: () => RequestChatBottom(), CaptureAnchor: CaptureChatPanelAnchor,
            RefreshInbox: () => inboxView.Refresh(), InvalidateMessages: () => chatMessagesView.InvalidateMeasure(),
            SetStatus: text => ThreadStatus.Value = text, ActivateAsync: (id, index) => Viewer.ActivateAsync(id, index),
            VoiceCard: (id, index, info) => Voice.CreateCard(id, index, info), ReleaseMusic: Music.Release, TrackCleanup: Resources.Retain);
        var view = new ChatMediaPresenter(session, downloads, bindings, catalog.Covers);
        downloads.Clearing += () => { foreach (var row in ChatRows) row.Clear(); };
        downloads.PreviewAvailable += view.ShowPreview;
        downloads.PackageAvailable += view.ShowPackage;
        downloads.DownloadFailed += view.ShowFailure;
        downloads.OutgoingReady += view.ShowOutgoing;
        downloads.OutgoingCommitted += view.CommitOutgoing;
        downloads.Cache.SummaryChanged += key =>
        {
            Info.RefreshPreviews(key);
            if (Composer.Reply != null) Composer.RefreshReply();
            foreach (var row in ChatRows.Where(row => row.Bound)) row.RefreshQuote();
        };
        return (downloads, view);
    }

    private bool VisibleInThread(ChatMessage message, long peer) =>
        app.Page.Value == Page.Chats && Data.Recipient?.Id == peer && ChatRows.Any(row => row.Bound &&
            row.Message?.Id == message.Id && row.Root.Bounds.Bottom > chatViewport.Bounds.Y &&
            row.Root.Bounds.Y < chatViewport.Bounds.Bottom);

    private bool NeedsChatPreview(ChatMessage message, long peer)
    {
        if (app.Disposed() || !shell.Workspace().IsVisible || app.Page.Value != Page.Chats) return false;
        if (VisibleInThread(message, peer)) return true;
        return ((FrameworkElement)Columns.Children[0]).IsVisible &&
            inboxView.Bindings.Any(pair => pair.Value.Recipient.Id == peer && pair.Value.LastMessage?.Id == message.Id &&
                pair.Key.Bounds.Bottom > Columns.Bounds.Y && pair.Key.Bounds.Y < Columns.Bounds.Bottom) &&
            Attachments.Cache.SummaryFor(message, peer)?.Photos == null;
    }

    private bool ChatMediaActive() => app.Window().IsActive && app.Page.Value == Page.Chats;

    private bool AnimationVisible(Image image)
    {
        var viewport = Emoji.GifViewport(image);
        if (viewport == null)
        {
            if (!((FrameworkElement)Columns.Children[1]).IsVisible) return false;
            viewport = chatMessagesView.FindVisualChild<ScrollViewer>() as ScrollViewer;
        }
        return viewport == null || image.Bounds.Bottom > viewport.Bounds.Y && image.Bounds.Y < viewport.Bounds.Bottom;
    }

    private async Task SaveChatAttachmentAsync(string messageId, int index)
    {
        var message = chatMessageItems.FirstOrDefault(m => m.Id == messageId)?.Message;
        var peer = Data.Recipient?.Id;
        if (message != null && peer != null && Attachments.Cache.Find(message) == null)
        {
            await Attachments.EnsureAsync(message, peer.Value);
            if (Data.Recipient?.Id != peer || !chatMessageItems.Any(m => m.Id == messageId)) return;
        }
        if (message == null || Attachments.Cache.Find(message) is not { } package || index < 0 || index >= package.Attachments.Length)
        { ThreadStatus.Value = UiText.Get("media.save.reopen"); return; }
        var attachment = package.Attachments[index]; var revision = Data.Revision;
        var destination = await FileDialog.SaveFileAsync(new SaveFileDialogOptions { Owner = app.Window(), Title = UiText.Get("chats.attachment.save"), FileName = attachment.Name }, app.Lifetime);
        if (destination == null || app.Disposed() || revision != Data.Revision || Attachments.Cache.Find(message) != package) return;
        await File.WriteAllBytesAsync(destination, attachment.Data, app.Lifetime);
    }
}
