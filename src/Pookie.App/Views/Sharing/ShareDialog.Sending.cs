using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class ShareDialog
{
    internal bool Sending;

    internal async Task SendMessageAsync()
    {
        if (Sending || !Send.IsEnabled || Recipient is not { } recipient || context.User() is not { } user || context.Api.Session == null) return;
        var account = user.Id; var session = context.Api.Session; var generation = Generation;
        var link = Link.Text; var item = Target;
        var body = ShareContent.SharedMessageDraft("", ComposeText.Text, link);
        bool CurrentAccount() => !context.Disposed() && context.User()?.Id == account && context.Api.Session == session;
        bool CurrentDialog() => CurrentAccount() && generation == Generation && Dialog.IsOpen && !Closing;
        Sending = SendBusyHeld = true; RefreshShareCompose(); SetShareMessage("");
        try
        {
            var result = await delivery.SendAsync(account, recipient, body, link, item, CurrentAccount, context.Lifetime);
            if (!CurrentAccount()) return;
            if (result.Pending)
            {
                if (CurrentDialog()) SetShareMessage(UiText.Get("chats.send.pendingForRecipient"));
            }
            else if (result.Sent)
            {
                context.Status.Value = UiText.Get("chats.send.success");
                if (CurrentDialog()) Close();
            }
            else if (result.Error is { } error)
            {
                var message = result.Uncertain ? UiText.Get("chats.send.checkBeforeRetry") : context.FriendlyError(error);
                if (CurrentDialog()) SetShareMessage(message); else context.Status.Value = message;
                Pookie.Logging.AppLog.Failure("Pookie.Share", "Не удалось подтвердить отправку сообщения", error);
            }
        }
        finally
        {
            Sending = false;
            if (!Dialog.IsVisible || Dialog.IsOpen && !Closing) SendBusyHeld = false;
            if (!context.Disposed()) { RefreshShareCompose(); delivery.RefreshComposer(); }
        }
    }
}
