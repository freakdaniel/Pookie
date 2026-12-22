using Pookie.App.Messages;
using Pookie.SoundCloud;
using System.Collections.ObjectModel;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    // Some views and controllers are created after their consumers.
    private void RenderInbox() => Inbox.Render();
    private bool AtBottom() => Scroll.AtBottom();
    private void CaptureAnchor() => Scroll.CapturePanelAnchor();
    private void RequestBottom() => Scroll.RequestBottom();
    private void RestoreOutbox() => Thread.RestoreOutbox();
    private void FocusComposer() => Composer.Input.Focus();

    private ChatComposerController CreateComposer() => new(app, shell, catalog, Data, ThreadStatus, new(
        Voice: () => Voice, Media: () => Attachments, Hosting: () => chatMedia, Klipy: () => klipy,
        MaxHeight: () => Columns.ActualHeight * .4 - 16,
        ResizeStarted: () =>
        {
            if (Scroll.State.WasAtBottom || Scroll.State.ToBottom || Scroll.AtBottom()) Scroll.State.FollowResize();
        },
        ResizeCompleted: () => Messages.Viewport.InvalidateArrange(), EnableOptions: enabled => Identity.Options.IsEnabled = enabled,
        RequestBottom: RequestBottom,
        RefreshTimeline: () => Thread.Refresh(), RenderInbox: RenderInbox, RestoreOutbox: RestoreOutbox,
        MarkNew: id => Messages.Entrances.Add(id), OpenGifs: () => Emoji.ToggleAsync(), CloseGifs: () => Emoji.Close(),
        OpenMusicPicker: Music.OpenPickerAsync, OpenMusicUrl: Music.OpenUrlAsync, CloseMessageMenu: () => Overlays.Menu.Close(),
        MusicCache: Music.Cache, CacheMusic: Music.Remember, ReplyPreview: (message, peer) => Quotes.Preview(message, peer),
        BindReply: (quote, reply) => Quotes.Bind(quote, reply, composer: true),
        JumpToReply: (peer, id) => Thread.JumpAsync(peer, id, keepDetails: true)));

    private ChatSearchController CreateSearch(ObservableCollection<ChatConversation> conversations) => new(app, Data, new(
        Artwork: catalog.Artwork, Items: conversations, InboxStatus: InboxStatus, ThreadStatus: ThreadStatus,
        FocusComposer: FocusComposer, RenderInbox: RenderInbox, Jump: (peer, id, keep) => Thread.JumpAsync(peer, id, keep),
        RefreshMedia: () => Info.RefreshAsync()));

    private ChatMusicController CreateMusic() => new(app, Data, audio, catalog, views, new(
        CanAttach: () => Composer.CanAttach(),
        PreparePicker: () => { Composer.CloseAttachMenu(true); Composer.Input.Focus(); },
        InsertLink: url => Composer.InsertMusicLink(url),
        AtBottom: AtBottom, RenderInbox: RenderInbox));

    private ChatEmojiController CreateEmojiPicker() => new(app, Data, Composer, Voice, Attachments, MediaView, new(
        Bounds: () => Columns.Bounds, CloseMenus: () => { Overlays.Menu.Close(); shell.Menus.CloseAll(); },
        Klipy: () => klipy));

    private ChatInfoController CreateInfo() => new(app, shell, catalog, views, Data, Search, Music, Attachments, new(
        CaptureAnchor: CaptureAnchor, FocusComposer: FocusComposer,
        Jump: (peer, id) => Thread.JumpAsync(peer, id), ThreadStatus: ThreadStatus));

    private ChatDataController CreateChatData() => new(app.Api, app.Paths, Resources, new(
        User: app.User, InChats: () => app.Page.Value == Page.Chats, Active: () => app.Window().IsActive,
        Disposed: app.Disposed, Closing: () => Session.Closing, Demo: app.Demo,
        Blocked: app.Blocked, Settings: app.Settings,
        Media: () => chatMedia, Lifetime: app.Lifetime, Run: app.Run, Error: app.Error),
        new(InboxStatus: InboxStatus, ThreadStatus: ThreadStatus,
            Reset: () => Session.Reset(), RestoreMedia: () => { Preferences.RefreshFavorites(); Voice.CleanupFiles(); },
            RestoreOutbox: RestoreOutbox, ResetGifCache: () => Attachments.ResetGifCache(),
            ClearEntrances: Messages.Entrances.Clear, RefreshBadge: () => Inbox.RefreshBadge(),
            RenderInbox: RenderInbox, RefreshLoading: () => Thread.RefreshLoading(), RefreshComposer: () => Composer.Refresh(),
            EnableMore: enabled => Search.More.IsEnabled = enabled,
            ShowRecipient: (recipient, changed) => Identity.SetRecipient(recipient, changed),
            ThreadVisible: () => Columns.Selected || Columns.ActualWidth >= 760,
            ShowLatestAsync: () => { Columns.Selected = true; return Scroll.ShowLatestAsync(); },
            StopRecordingAsync: () => Voice.LeaveThreadAsync(), LeaveThread: () => Session.LeaveThread(),
            SelectRecipient: recipient =>
            {
                Columns.Selected = true;
                Identity.SetRecipient(recipient, changed: true);
                Messages.FloatingDate.IsVisible = false;
            },
            ShowThread: recipient => Thread.Show(recipient), ResetScroll: () => Scroll.State.Reset(),
            RestoreAnchor: (id, y, offset) => Scroll.State.Restore(id, y, offset),
            RequestBottom: RequestBottom, PreparePage: (initial, older, peer) => Thread.PreparePage(initial, older, peer),
            ReconcileAsync: () => Thread.ReconcileAsync(), AtBottom: AtBottom,
            FinishPage: () =>
            {
                Messages.Dirty = true;
                Messages.Viewport.InvalidateVisual();
                Thread.RefreshLoading();
                Composer.Refresh();
            }),
        new(() => Emoji.Close(), () => Thread.Refresh(), clear => Composer.ClearConfirmedDraft(clear)));

    private ChatBubbleBindings CreateBubbleBindings()
    {
        var data = new ChatBubbleData(() => Data.AccountId, () => Data.Recipient?.Id, () => app.User()?.Id,
            Selection.Ids, Messages.Entrances.Remove, Messages.StartsDay, Messages.Group,
            message => Attachments.Cache.SummaryFor(message, Data.Recipient?.Id ?? 0)?.Reply,
            message => Attachments.Cache.Find(message)?.Caption, id => Data.Reactions.GetValueOrDefault(id),
            author => author == Data.AccountId ? shell.Avatar().Source : Identity.Avatar.Source);
        var actions = new ChatMessageActions(
            message => Data.FindOutgoing(message) is { } item ? new OutgoingStatus(item.State, item.HasMedia, item.Error) : null,
            () => Composer.Sending, Composer.ReplyTo, Selection.Toggle, shell.Copy, () => app.Run(Composer.RetryAsync),
            Composer.DiscardPending, message => app.Run(() => Transfers.SaveAsync(message.Id, 0)),
            message => Attachments.Cache.Find(message)?.Attachments.Length > 0 ||
                Attachments.Cache.SummaryFor(message, Data.Recipient?.Id ?? 0)?.Files?.Length > 0,
            (message, emoji) => app.Run(() => Composer.ReactAsync(message, emoji)));
        return new(data, actions, app.Window, (row, point, toggle) => Overlays.Menu.Open(row, point, toggle),
            row =>
            {
                if (row.Message is { } message && ChatEnvelopeHosting.IsReference(message.Body))
                    app.Run(() => Data.RetryEnvelopeAsync(message, Data.Recipient?.Id ?? 0));
                else app.Run(() => MediaView.OpenAsync(row));
            },
            url => app.Run(() => Music.OpenUrlAsync(url)),
            reply => app.Run(() => Thread.JumpAsync(reply.PeerId, reply.MessageId)),
            (quote, reply) => Quotes.Bind(quote, reply), MediaView.BindPreview, row => Music.Bind(row),
            MediaView.StopAnimations, Scroll.CapturePanelAnchor,
            () => { if (app.Page.Value == Page.Chats) Scroll.RequestBottom(Scroll.State.Animated); });
    }
}
