using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Resolves quoted messages and ignores late replies for recycled rows.</summary>
internal sealed class ChatQuoteController(ChatPageContext app, ChatDataController Data, ChatMediaController media)
{
    private readonly Dictionary<(long Peer, string Id), Task<ChatMessage?>> lookups = [];

    internal string Preview(ChatMessage message, long peer)
    {
        if (ChatMediaReference.Parse(message.Body) != null)
        {
            var summary = media.Cache.SummaryFor(message, peer);
            return ChatPresentation.Preview(!string.IsNullOrWhiteSpace(summary?.Caption) ? summary.Caption : summary?.Label ?? UiText.Get("chats.attachment.label"));
        }
        return ChatPresentation.Preview(ChatProtocol.Project(message, Data.AccountId, peer).Text);
    }

    internal void Bind(ChatQuoteView quote, ChatReplyReference reference, bool composer = false)
    {
        var version = quote.BeginBinding(); var account = Data.AccountId; var revision = Data.Revision;
        var original = Data.Recipient?.Id == reference.PeerId ? Data.Messages.FirstOrDefault(m => m.Id == reference.MessageId) : null;
        original ??= Data.Workspace.Favorites.FirstOrDefault(f => f.PeerId == reference.PeerId && f.Message.Id == reference.MessageId)?.Message;
        void Apply(ChatMessage? message)
        {
            var author = message == null ? UiText.Get("share.tabs.message") : message.SenderId == account ? app.User()?.Username ?? UiText.Get("common.you") :
                Data.Conversations.FirstOrDefault(c => c.Recipient.Id == reference.PeerId)?.Recipient.Username ?? Data.Recipient?.Username ?? UiText.Get("chats.contact.label");
            var summary = message == null ? null : media.Cache.SummaryFor(message, reference.PeerId);
            var preview = message == null ? reference.Preview : Preview(message, reference.PeerId);
            quote.Set(composer ? message == null ? UiText.Get("chats.reply.toMessage") : UiText.Compose($"{UiText.Get("chats.reply.toPrefix")}{author}") : author,
                string.IsNullOrWhiteSpace(preview) ? UiText.Get("share.tabs.message") : preview, summary?.Thumbnail);
        }
        if (original != null) { Apply(original); return; }
        var store = Data.History;
        if (store == null) { Apply(null); return; }
        var key = (reference.PeerId, reference.MessageId);
        if (!lookups.TryGetValue(key, out var lookup))
        {
            lookup = store.FindMessageAsync(key.PeerId, key.MessageId, Data.ReadToken());
            lookups[key] = lookup;
            while (lookups.Count > 128) lookups.Remove(lookups.Keys.First());
        }
        if (lookup.IsCompletedSuccessfully) { Apply(lookup.Result); return; }
        Apply(null);
        app.Run(async () =>
        {
            try
            {
                var loaded = await lookup;
                if (!app.Disposed() && account == Data.AccountId && revision == Data.Revision && store == Data.History && quote.BindingVersion == version) Apply(loaded);
            }
            catch (OperationCanceledException) { if (lookups.GetValueOrDefault(key) == lookup) lookups.Remove(key); }
            catch { if (lookups.GetValueOrDefault(key) == lookup) lookups.Remove(key); }
        });
    }

    internal void Clear() => lookups.Clear();
}
