using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ChatComposerController
{
    internal ChatReplyReference? Reply;
    internal Grid ReplyBar = null!;
    internal ChatQuoteView ReplyQuote = null!;
    internal Button ReplyCancel = null!;

    internal void SetText(string value)
    {
        renderingDraft = true;
        try { Input.Text = value; }
        finally { renderingDraft = false; }
    }

    internal void RestoreDraft(long peer)
    {
        SetText(Data.Drafts.GetValueOrDefault(peer, ""));
        Reply = Data.Workspace.Drafts?.GetValueOrDefault(peer)?.Reply;
        RefreshReply();
        Voice.RestoreDraft(peer);
        Refresh();
    }

    internal void ClearReply()
    {
        Reply = null;
        RefreshReply();
    }

    internal void ResetDelivery() => Sending = false;

    internal void PrepareReset()
    {
        ReplyQuote.BeginBinding();
        ReplyQuote.Set("", "", null);
        Surface.SnapNextLayout();
        SaveDraft();
    }

    internal async Task ApplyDraftPreferenceAsync()
    {
        await Data.EnsureAccountAsync();
        draftTimer.Stop();
        if (!app.Settings().ChatSaveDrafts) Data.Inbox.ClearDrafts();
        SaveDraft();
    }

    internal void SaveDraft() => Data.SaveDraft(Input.Text, Reply, Voice.Draft, renderingDraft);

    internal void ClearConfirmedDraft(bool clearReply)
    {
        SetText("");
        if (clearReply) ClearReply();
        ClearAttachments();
    }

    internal async Task ClearDraftsAsync()
    {
        await Data.EnsureAccountAsync();
        draftTimer.Stop(); Data.Inbox.ClearDrafts();
        await Voice.ClearDraftsAsync();
        Data.Workspace = Data.Workspace with { Drafts = null }; ClearReply(); Data.SaveWorkspace();
        SetText("");
        ClearAttachments();
        Data.SaveState(); Refresh();
        await Data.FlushAsync();
    }

    internal void StoreVoiceDraft(long peer, ChatVoiceDraft? recording)
    {
        if (recording == null) Data.Workspace.Drafts?.Remove(peer);
        else
        {
            var drafts = Data.Workspace.Drafts ?? new Dictionary<long, ChatDraft>();
            drafts[peer] = new(Input.Text, Reply, recording);
            Data.Workspace = Data.Workspace with { Drafts = drafts };
        }
        Data.SaveWorkspace();
    }

    private FrameworkElement BuildReply()
    {
        ReplyQuote = new ChatQuoteView(ChatBubbleRow.ChatAccent, composer: true);
        var quote = TrackButtons.Action(ReplyQuote, () =>
        { if (Reply is { } reply) app.Run(() => ui.JumpToReply(reply.PeerId, reply.MessageId)); }, TrackButtons.Text, 40).Padding(0).CornerRadius(8);
        ReplyQuote.HorizontalAlignment = HorizontalAlignment.Stretch;
        ReplyCancel = TrackButtons.Icon(Icons.View("x-mark", 18, ChatBubbleRow.ChatAccent), () =>
        { ClearReply(); SaveDraft(); Input.Focus(); }, TrackButtons.Text, 36).Hint(UiText.Get("chats.reply.cancel"));
        ReplyBar = new Grid().Columns("40,*,40").Rows("40").Spacing(4).Padding(0, 4).Height(48).Children(
            Icons.View("arrow-bend-up-left", 22, ChatBubbleRow.ChatAccent).Center().Column(0), quote.Column(1), ReplyCancel.Center().Column(2)).IsVisible(false);
        return ReplyBar;
    }

    internal void ReplyTo(ChatMessage message)
    {
        if (Data.Recipient == null || Data.FindOutgoing(message) != null) return;
        Reply = new(Data.Recipient.Id, message.Id, ChatProtocol.Clip(ui.ReplyPreview(message, Data.Recipient.Id), 160));
        RefreshReply(); SaveDraft(); Input.Focus();
    }

    internal void RefreshReply()
    {
        if (ReplyQuote == null || Layout == null) return;
        if (Reply is { } reply) ui.BindReply(ReplyQuote, reply);
        else ReplyQuote.BeginBinding();
        if (Layout.SetReplyOpen(Reply != null)) Surface.AnimateReplyChange();
    }
}
