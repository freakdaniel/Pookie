using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

/// <summary>Keyboard and pointer commands resolve the message currently bound to this row.</summary>
internal sealed class ChatRowCommands : IDisposable
{
    private readonly ChatBubbleRow row;
    private readonly ChatBubbleBindings bindings;
    private readonly ContextMenu menu = new();
    private readonly MenuItem retryItem, removeItem, saveItem;

    internal ChatRowCommands(ChatBubbleRow row, ChatBubbleBindings bindings)
    {
        this.row = row;
        this.bindings = bindings;
        var actions = bindings.Actions;
        var root = row.Root;
        var copy = new Command("pookie.chat.copy", UiText.Get("clipboard.copyText"));
        var retry = new Command("pookie.chat.retry", UiText.Get("chats.send.retry"));
        var remove = new Command("pookie.chat.discard", UiText.Get("chats.message.remove"));
        var save = new Command("pookie.chat.save", UiText.Get("chats.attachment.save"));
        var reply = new Command("pookie.chat.reply", UiText.Get("chats.reply.action"));
        var select = new Command("pookie.chat.select", UiText.Get("common.select"));
        root.Commands.Register(copy, () => { if (CopyContent() is { } text) actions.Copy(text); },
            () => !string.IsNullOrEmpty(CopyContent()));
        root.Commands.Register(retry, actions.Retry, () => actions.Outgoing(row.Message)?.State == ChatDelivery.Failed);
        root.Commands.Register(remove, actions.Discard, () => actions.Outgoing(row.Message) != null && !actions.Sending());
        root.Commands.Register(save, () => { if (row.Message is { } item) actions.Save(item); },
            () => row.Message is { } item && actions.CanSave(item));
        root.Commands.Register(reply, () => { if (row.Message is { } item) actions.Reply(item); },
            () => row.Message != null && actions.Outgoing(row.Message) == null);
        root.Commands.Register(select, () => { if (row.Message is { } item) actions.Select(item); });
        foreach (var emoji in ChatProtocol.Reactions)
        {
            var command = new Command("chat.react." + emoji, emoji);
            root.Commands.Register(command, () => { if (row.Message is { } item) actions.React(item, emoji); },
                () => !actions.Sending());
        }
        foreach (var command in new[] { reply, copy, select }) menu.Items.Add(new MenuItem(command));
        retryItem = new(retry);
        removeItem = new(remove);
        saveItem = new(save);
        root.ContextMenu = menu;
        root.Focusable = true;
        root.MouseDown += e =>
        {
            if (e.Button != MouseButton.Right) return;
            e.Handled = true;
            root.Focus();
            bindings.OpenMenu(row, e.GetPosition(bindings.Window()), true);
        };
        root.KeyDown += e =>
        {
            if (e.Key != Key.F10 || !e.Modifiers.HasFlag(ModifierKeys.Shift)) return;
            e.Handled = true;
            bindings.OpenMenu(row, new(row.Bubble.Bounds.X + 20, row.Bubble.Bounds.Y + 20), false);
        };
    }

    private string? CopyContent()
    {
        if (row.Body.SelectedText is { } selected) return selected;
        if (row.Message is not { } message) return null;
        return ChatMediaReference.Parse(message.Body) == null
            ? bindings.Data.Project(message).Text : bindings.Data.MediaCaption(message);
    }

    internal void Refresh()
    {
        var pending = bindings.Actions.Outgoing(row.Message);
        SetVisible(retryItem, pending != null);
        SetVisible(removeItem, pending != null);
        SetVisible(saveItem, row.Message != null && (pending?.HasMedia == true || ChatMediaReference.Parse(row.Message.Body) != null));
    }

    private void SetVisible(MenuItem item, bool visible)
    {
        if (!visible) menu.Items.Remove(item);
        else if (!menu.Items.Contains(item)) menu.Items.Add(item);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (row.Root.ContextMenu == menu) row.Root.ContextMenu = null;
        menu.Dispose();
    }
}
