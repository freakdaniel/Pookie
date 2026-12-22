using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.Localization;
using Pookie.SoundCloud;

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
        var media = new ChatPlaybackContext(session, Resources, attachments, () => Session.Closing,
            () => Composer.Input, () => Messages.Rows, ThreadStatus, audio.Suspend, audio.Restore);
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
            Timeline: () => Messages.Items.Select(item => item.Message), SaveAsync: (id, index) => Transfers.SaveAsync(id, index),
            Button: views.PlayerButton, Slider: views.Slider, Hovers: views.Hovers));
        return (attachments, presenter, recording, gallery);
    }

    private (ChatMediaController, ChatMediaPresenter) CreateChatMedia(ChatMediaSession session)
    {
        var downloads = new ChatMediaController(session, (message, peer) => Transfers.NeedsPreview(message, peer),
            (message, peer) => Transfers.VisibleInThread(message, peer), Data.WriteCurrent);
        var bindings = new ChatMediaViewBindings(
            Window: () => app.Window(), Rows: () => Messages.Rows, ChatAccount: () => Data.AccountId,
            Outgoing: Data.FindOutgoing, Active: () => Transfers.Active(),
            VideoVisible: row => Transfers.Active() && !Viewer.Open.Value && ((FrameworkElement)Columns.Children[1]).IsVisible &&
                row.Bubble.Bounds.Bottom > Messages.Viewport.Bounds.Y && row.Bubble.Bounds.Y < Messages.Viewport.Bounds.Bottom,
            AutoPlayVideo: () => !Session.Closing && app.Settings().ChatAutoPlayVideo,
            AnimationVisible: image => Transfers.AnimationVisible(image), AtBottom: () => Scroll.AtBottom(),
            Following: () => Scroll.State.ToBottom || Scroll.State.WasAtBottom,
            RequestBottom: () => Scroll.RequestBottom(), CaptureAnchor: () => Scroll.CapturePanelAnchor(),
            RefreshInbox: () => Inbox.View.Refresh(), InvalidateMessages: () => Messages.Control.InvalidateMeasure(),
            SetStatus: text => ThreadStatus.Value = text, ActivateAsync: (id, index) => Viewer.ActivateAsync(id, index),
            VoiceCard: (id, index, info) => Voice.CreateCard(id, index, info), ReleaseMusic: Music.Release, TrackCleanup: Resources.Retain);
        var view = new ChatMediaPresenter(session, downloads, bindings, catalog.Covers);
        downloads.Clearing += () => { foreach (var row in Messages.Rows) row.Clear(); };
        downloads.PreviewAvailable += view.ShowPreview;
        downloads.PackageAvailable += view.ShowPackage;
        downloads.DownloadFailed += view.ShowFailure;
        downloads.OutgoingReady += view.ShowOutgoing;
        downloads.OutgoingCommitted += view.CommitOutgoing;
        downloads.Cache.SummaryChanged += key =>
        {
            Info.RefreshPreviews(key);
            if (Composer.Reply != null) Composer.RefreshReply();
            foreach (var row in Messages.Rows.Where(row => row.Bound)) row.RefreshQuote();
        };
        return (downloads, view);
    }
}
