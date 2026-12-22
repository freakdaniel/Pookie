using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ChatComposerController
{
    internal async Task SendAsync()
    {
        if (!SendButton.IsEnabled || Sending || app.User() is not { } user || app.Api.Session == null || Data.Recipient == null || Data.LocalStore == null) return;
        if (Input.Text.Trim().Length == 0 && AttachmentDraft.Files.Length == 0 && AttachmentDraft.Gif == null) return;
        var recipient = Data.Recipient;
        var store = Data.LocalStore;
        var draft = Input.Text;
        var files = AttachmentDraft.Files;
        var gif = AttachmentDraft.Gif;
        var reply = Reply;
        var voiceDraft = Voice.Draft;
        var hasAttachments = files.Length > 0 || gif != null;
        string? plainBody = null;
        if (!hasAttachments)
        {
            try
            {
                plainBody = reply == null ? draft.Trim() :
                    ChatProtocol.Reply(user.Id, recipient.Id, reply.MessageId, reply.Preview, draft.Trim(), hosted: true);
            }
            catch (ArgumentException) { ThreadStatus.Value = UiText.Get("chats.reply.tooLong"); return; }
        }
        var documents = AttachmentDraft.Documents.ToHashSet(AttachmentDraft.Documents.Comparer);
        var token = Data.AccountLifetime?.Token ?? app.Lifetime;
        var outgoing = new ChatOutgoingItem(new("local:" + Guid.NewGuid().ToString("N"), user.Id, draft.Trim(), DateTimeOffset.UtcNow), draft, files, gif)
        {
            Thumbnail = AttachmentPreview.Source,
            ImageSize = AttachmentDraft.ImageSize,
            Documents = documents,
            BeforeSendIds = Data.Messages.Select(m => m.Id).ToHashSet(),
            DisplayOrder = new[] { DateTimeOffset.UtcNow, Data.Messages.Select(Data.Thread.Order).DefaultIfEmpty(DateTimeOffset.MinValue).Max().AddTicks(1) }.Max()
        };
        Data.Outgoing[recipient.Id] = outgoing; ui.MarkNew(outgoing.Message.Id);
        Data.Inbox.EnsureRecipient(user.Id, recipient);
        Sending = true;
        ui.CloseGifs();
        // The outgoing item owns these files now, including clipboard staging.
        // Detach the composer before upload/POST rather than waiting for delivery.
        ClearAttachments(); Refresh();
        ThreadStatus.Value = ""; ui.RefreshTimeline(); ui.RenderInbox(); ui.RequestBottom();
        try
        {
            var body = hasAttachments
                ? await Attachments.UploadAsync(outgoing, recipient.Id, voiceDraft, reply, token)
                : reply == null ? plainBody! : await Data.Envelopes.UploadAsync(ui.Hosting(), plainBody!, user.Id, recipient.Id, token);
            if (!Data.WriteCurrent(user.Id, token)) return;
            var clientContent = !hasAttachments && reply != null ? plainBody : null;
            outgoing.Message = outgoing.Message with { Body = body, ClientContent = clientContent }; ui.RefreshTimeline();
            var label = hasAttachments ? UiText.Get("common.media") : ChatProtocol.Clip(draft, 255);
            var pending = new ChatPending(recipient.Id, body, label, DateTimeOffset.UtcNow, true, outgoing.BeforeSendIds.TakeLast(64).ToArray(), clientContent);
            await Data.Inbox.StageAsync(pending, store, app.Settings().ChatSaveDrafts);
            await Data.SendPendingAsync(pending, user.Id, recipient, token);
            if (Data.WriteCurrent(user.Id, token) && !Data.Pending.ContainsKey(recipient.Id))
            {
                if (Data.Drafts.GetValueOrDefault(recipient.Id) == draft) Data.Inbox.SetDraft(recipient.Id, "");
                if (Data.Recipient?.Id == recipient.Id)
                {
                    if (Input.Text == draft) SetText("");
                    Voice.OnSent(files);
                    ClearAttachments(); ClearReply();
                    Data.Workspace.Drafts?.Remove(recipient.Id); Data.SaveWorkspace();
                }
                Data.SaveState();
                if (app.Settings().KlipyEnabled && gif != null)
                {
                    using var share = CancellationTokenSource.CreateLinkedTokenSource(token, Attachments.KlipyToken());
                    try { await ui.Klipy().SharedAsync(gif.Slug, share.Token); } catch (Exception error) when (error is HttpRequestException or OperationCanceledException) { }
                }
            }
        }
        catch (OperationCanceledException) when (!Data.WriteCurrent(user.Id, token)) { }
        catch (Exception error)
        {
            if (Data.WriteCurrent(user.Id, token))
            {
                outgoing.State = ChatDelivery.Failed;
                outgoing.Error = Data.Pending.ContainsKey(recipient.Id) ? UiText.Get("chats.send.unconfirmedHint") : UiText.Get("chats.send.failed");
                Pookie.Logging.AppLog.Failure("Pookie.Chats", "Не удалось отправить сообщение", error);
                ui.RefreshTimeline(); ui.RenderInbox();
            }
            if (error is SoundCloudException { StatusCode: 401 }) throw;
        }
        finally
        {
            PruneStaging();
            if (Data.WriteCurrent(user.Id, token)) { Sending = false; Refresh(); ui.RefreshTimeline(); }
        }
    }

    private async Task CheckPendingAsync()
    {
        if (Sending || Data.Recipient == null || app.User() is not { } user || app.Api.Session == null || !Data.Pending.TryGetValue(Data.Recipient.Id, out var pending)) return;
        var recipient = Data.Recipient; var session = app.Api.Session; var account = user.Id;
        await Data.RefreshThreadAsync();
        await Data.ConfirmCachedPendingAsync();
        if (app.Disposed() || app.Api.Session != session || Data.Recipient?.Id != recipient.Id || !Data.Pending.ContainsKey(recipient.Id)) return;
        if (!await shell.Confirm(UiText.Get("chats.send.confirmRetry"), UiText.Get("chats.send.duplicateRisk"), app.Window())) return;
        if (app.Api.Session != session || app.User()?.Id != account || Data.Recipient?.Id != recipient.Id) return;
        Sending = true; Refresh();
        if (Data.Outgoing.TryGetValue(recipient.Id, out var retry)) { retry.State = ChatDelivery.Sending; retry.Error = null; ui.RefreshTimeline(); }
        try { await Data.SendPendingAsync(pending, account, recipient, Data.AccountLifetime?.Token ?? app.Lifetime); }
        catch (OperationCanceledException) when (app.Disposed() || app.User()?.Id != account || Data.AccountLifetime?.IsCancellationRequested == true) { }
        catch (Exception)
        {
            if (app.Api.Session == session && Data.Outgoing.TryGetValue(recipient.Id, out var failed))
            { failed.State = ChatDelivery.Failed; failed.Error = UiText.Get("chats.send.unconfirmedHint"); ui.RefreshTimeline(); }
        }
        finally { if (!app.Disposed() && Data.AccountId == account) { Sending = false; Refresh(); } }
    }

    internal void DiscardPending()
    {
        if (Sending || Data.Recipient == null) return;
        Data.Inbox.RemovePending(Data.Recipient.Id); Data.Outgoing.Remove(Data.Recipient.Id); Data.SaveState(); ui.RefreshTimeline();
        PruneStaging();
        ThreadStatus.Value = "";
        Refresh();
    }

    internal async Task RetryAsync()
    {
        if (Sending || Data.ThreadBusy || Data.Recipient == null || !Data.Outgoing.TryGetValue(Data.Recipient.Id, out var outgoing)) return;
        if (Data.Pending.ContainsKey(Data.Recipient.Id)) { await CheckPendingAsync(); return; }
        SetText(outgoing.Draft);
        if (app.Settings().ChatSaveDrafts) Data.Inbox.SetDraft(Data.Recipient.Id, outgoing.Draft);
        AttachmentDraft.Files = outgoing.Files; AttachmentDraft.Gif = outgoing.Gif;
        AttachmentDraft.Documents.Clear(); AttachmentDraft.Documents.UnionWith(outgoing.Documents); UpdateAttachments();
        Refresh(); await SendAsync();
    }

    internal async Task ReactAsync(ChatMessage message, string emoji)
    {
        if (!ChatEmojiCatalog.IsEmoji(emoji)) return;
        if (Data.FindOutgoing(message) != null || Sending || Data.Recipient == null || app.User() is not { } user || app.Api.Session == null || Data.Pending.ContainsKey(Data.Recipient.Id)) return;
        var peer = Data.Recipient; var account = user.Id; var token = Data.AccountLifetime!.Token;
        Data.Workspace = Data.Workspace with { RecentEmoji = ChatEmojiCatalog.Remember(Data.Workspace.RecentEmoji, emoji) }; Data.SaveWorkspace();
        var previous = Data.Reactions.GetValueOrDefault(message.Id)?.GetValueOrDefault(account);
        var content = ChatProtocol.React(account, peer.Id, message.Id, previous == emoji ? null : emoji);
        Sending = true; Refresh(); var committed = false;
        try
        {
            var body = await Data.Envelopes.UploadAsync(ui.Hosting(), content, account, peer.Id, token);
            if (!Data.WriteCurrent(account, token)) return;
            var pending = new ChatPending(peer.Id, body, UiText.Get("chats.reaction.label"), DateTimeOffset.UtcNow, true, Data.Messages.Select(m => m.Id).TakeLast(64).ToArray(), content);
            await Data.Inbox.StageAsync(pending, Data.LocalStore!, app.Settings().ChatSaveDrafts);
            committed = true;
            await Data.SendPendingAsync(pending, account, peer, token);
        }
        catch (OperationCanceledException) when (!Data.WriteCurrent(account, token)) { }
        catch (Exception)
        {
            if (Data.WriteCurrent(account, token))
            { if (committed) ui.RestoreOutbox(); ThreadStatus.Value = committed ? UiText.Get("chats.reaction.deliveryUnconfirmed") : UiText.Get("chats.reaction.prepareFailed"); ui.RefreshTimeline(); }
        }
        finally { if (Data.WriteCurrent(account, token)) { Sending = false; Refresh(); } }
    }
}
