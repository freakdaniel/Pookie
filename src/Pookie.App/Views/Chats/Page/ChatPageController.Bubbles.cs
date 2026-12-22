using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    internal readonly ChatBubbleBindings BubbleBindings;
    internal readonly ChatMessageMenu MessageMenu;

    private ChatBubbleBindings CreateBubbleBindings()
    {
        var data = new ChatBubbleData(() => Data.AccountId, () => Data.Recipient?.Id, () => app.User()?.Id,
            Selected, chatMessageEntrances.Remove, ChatStartsDay, ChatMessageGroup,
            message => Attachments.Cache.SummaryFor(message, Data.Recipient?.Id ?? 0)?.Reply,
            message => Attachments.Cache.Find(message)?.Caption, id => Data.Reactions.GetValueOrDefault(id),
            author => author == Data.AccountId ? shell.Avatar().Source : chatHeaderAvatar.Source);
        var actions = new ChatMessageActions(
            message => Data.FindOutgoing(message) is { } item ? new OutgoingStatus(item.State, item.HasMedia, item.Error) : null,
            () => Composer.Sending, Composer.ReplyTo, ToggleChatSelection, shell.Copy, () => app.Run(Composer.RetryAsync),
            Composer.DiscardPending, message => app.Run(() => SaveChatAttachmentAsync(message.Id, 0)),
            message => Attachments.Cache.Find(message)?.Attachments.Length > 0 ||
                Attachments.Cache.SummaryFor(message, Data.Recipient?.Id ?? 0)?.Files?.Length > 0,
            (message, emoji) => app.Run(() => Composer.ReactAsync(message, emoji)));
        return new(data, actions, () => app.Window(), (row, point, toggle) => MessageMenu.Open(row, point, toggle),
            row =>
            {
                if (row.Message is { } message && ChatEnvelopeHosting.IsReference(message.Body))
                    app.Run(() => Data.RetryEnvelopeAsync(message, Data.Recipient?.Id ?? 0));
                else app.Run(() => MediaView.OpenAsync(row));
            },
            url => app.Run(() => Music.OpenUrlAsync(url)),
            reply => app.Run(() => JumpChatMessageAsync(reply.PeerId, reply.MessageId)),
            (quote, reply) => BindChatQuote(quote, reply), MediaView.BindPreview, row => Music.Bind(row),
            MediaView.StopAnimations, CaptureChatPanelAnchor,
            () => { if (app.Page.Value == Page.Chats) RequestChatBottom(chatScroll.Animated); });
    }
}
