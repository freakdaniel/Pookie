using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed record MessageMenuContext(ChatMessage Message, long Account, long Peer, Point Point, string? Copy)
{
    internal bool Matches(long account, long? peer, bool inChats) => inChats && Account == account && Peer == peer;
}

/// <summary>Holds the clicked message independently of its row, scoped to the current account and conversation.</summary>
internal sealed class ChatMessageMenu(ChatBubbleData data, ChatMessageActions actions,
    Func<Rect> bounds, Func<bool> inChats, Func<long, bool> hasPending, Func<string, bool> visible,
    Action closeOthers, Action focusInput, Action<Func<Task>> run, Func<ChatMessage, Rect, Task> openEmoji)
{
    private MessageMenuContext? chatMenuContext;
    internal ChatPopupLayer Layer { get; private set; } = null!;
    private Button chatQuickMore = null!;
    internal readonly List<(Button Button, string Action)> Items = [];
    internal readonly List<(Button Button, string Emoji)> Reactions = [];

    internal FrameworkElement CreateView()
    {
        var quick = new StackPanel().Horizontal().Spacing(2);
        foreach (var emoji in ChatProtocol.Reactions)
        {
            var button = TrackButtons.Action(ChatEmojiArtwork.View(emoji, 26), () => React(emoji), TrackButtons.Text, 38).Width(38).Padding(5).CornerRadius(19);
            quick.Add(button); Reactions.Add((button, emoji));
        }
        chatQuickMore = TrackButtons.Icon(Icons.View("caret-down", 20), () => run(OpenEmojiAsync), TrackButtons.Text, 38).Width(38).Padding(7); quick.Add(chatQuickMore);
        var reactionCard = new GlassCard(PopupAppearance.AppBackground) { HoverEnabled = false }.Background(PopupAppearance.Surface).CornerRadius(22).Padding(4, 3).Child(quick);
        var chatMessageMenuBody = new StackPanel().Vertical().Spacing(0);
        void Action(string id, string icon, string label)
        {
            var button = ShellMenus.Choice(icon, label, () => Execute(id)); button.Height = 36;
            Items.Add((button, id)); chatMessageMenuBody.Add(button);
        }
        Action("reply", "arrow-bend-up-left", UiText.Get("chats.reply.action"));
        Action("copy", "copy", UiText.Get("common.copy"));
        Action("select", "selection", UiText.Get("common.select"));
        Action("save", "download-simple", UiText.Get("chats.attachment.save"));
        Action("retry", "arrows-clockwise", UiText.Get("chats.send.retry"));
        Action("discard", "trash", UiText.Get("chats.send.cancel"));
        var actionsCard = new GlassCard(PopupAppearance.AppBackground) { HoverEnabled = false }.Background(PopupAppearance.Surface).CornerRadius(PopupAppearance.Radius).Padding(PopupAppearance.Padding).Width(224).Left().Child(chatMessageMenuBody);
        var content = new StackPanel().Vertical().Spacing(6).Width(288).Children(reactionCard, actionsCard);
        content.Focusable = true;
        Layer = new ChatPopupLayer(content, () => chatMenuContext is { } c ? new Rect(c.Point.X, c.Point.Y, 0, 0) : Rect.Empty, bounds, atPointer: true).Initialize();
        Layer.Closed = () => chatMenuContext = null;
        content.OnKeyDown(e =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); focusInput(); }
            else if (e.Key is Key.Down or Key.Up)
            {
                var buttons = Items.Select(a => a.Button).Where(b => b.IsVisible && b.IsEnabled).ToArray();
                if (buttons.Length == 0) return;
                var index = Array.FindIndex(buttons, b => b.IsFocused);
                buttons[(index + (e.Key == Key.Down ? 1 : buttons.Length - 1) + buttons.Length) % buttons.Length].Focus(); e.Handled = true;
            }
        });
        return Layer;
    }

    internal void Open(ChatBubbleRow row, Point point, bool toggle = false)
    {
        if (row.Message is not { } message || !row.Bound || data.Peer() is not { } peer) return;
        if (toggle && Layer.IsOpen && IsCurrent(chatMenuContext) && chatMenuContext!.Message.Id == message.Id)
        { Close(); return; }
        closeOthers();
        var copy = row.Body.SelectedText ?? (row.Body.Text.Length > 0 ? row.Body.Text : null);
        chatMenuContext = new(message, data.Account(), peer, point, copy);
        var pending = actions.Outgoing(message); var media = ChatMediaReference.Parse(message.Body) != null || pending?.HasMedia == true;
        foreach (var (button, action) in Items)
        {
            button.IsVisible = action switch { "reply" => pending == null, "copy" => copy != null,
                "save" => media, "retry" => pending?.State == ChatDelivery.Failed, "discard" => pending != null, _ => true };
            button.IsEnabled = action is "copy" or "select" || !actions.Sending();
        }
        foreach (var (button, emoji) in Reactions)
        {
            button.IsEnabled = pending == null && !actions.Sending() && !hasPending(peer);
            ((MaterialTrackButton)button).Palette(data.Reactions(message.Id)?.GetValueOrDefault(data.Account()) == emoji ? Color.FromRgb(43, 79, 107) : Color.Transparent, TrackButtons.OnSurface);
        }
        chatQuickMore.IsEnabled = Reactions[0].Button.IsEnabled;
        Layer.Show(); Layer.Surface.Focus();
    }

    private bool IsCurrent(MessageMenuContext? context) =>
        context?.Matches(data.Account(), data.Peer(), inChats()) == true;
    private void Execute(string action)
    {
        var context = chatMenuContext;
        Close();
        if (!IsCurrent(context)) return;
        var message = context!.Message;
        switch (action)
        {
            case "reply": actions.Reply(message); break;
            case "copy": if (context.Copy != null) actions.Copy(context.Copy); break;
            case "select": if (visible(message.Id)) actions.Select(message); break;
            case "save": actions.Save(message); break;
            case "retry": if (!actions.Sending() && actions.Outgoing(message)?.State == ChatDelivery.Failed) actions.Retry(); break;
            case "discard": if (!actions.Sending() && actions.Outgoing(message) != null) actions.Discard(); break;
        }
    }

    private void React(string emoji)
    {
        var context = chatMenuContext;
        Close();
        if (IsCurrent(context)) actions.React(context!.Message, emoji);
    }

    internal Task OpenEmojiAsync()
    {
        var context = chatMenuContext;
        if (!IsCurrent(context) || actions.Outgoing(context!.Message) != null || actions.Sending())
            return Task.CompletedTask;
        return openEmoji(context.Message, new Rect(context.Point.X + 24, context.Point.Y + 48, 0, 0));
    }

    internal void DismissUnfocused()
    {
        if (Layer.IsOpen && (!IsCurrent(chatMenuContext) || !Layer.IsFocusWithin)) Close();
    }

    internal void Close(bool immediate = false) => Layer?.Close(immediate);
}
