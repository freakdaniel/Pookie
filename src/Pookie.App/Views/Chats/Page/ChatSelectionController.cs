using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Keeps multi-selection and clipboard ordering in sync with the current conversation.</summary>
internal sealed class ChatSelectionController(ChatPageShell shell,
    ChatDataController Data, ChatMediaController Attachments, ChatMessageList Messages)
{
    internal StackPanel Bar = null!;
    private TextBlock label = null!;
    internal readonly HashSet<string> Ids = [];

    private void CopySelection()
    {
        var lines = Messages.Items.Where(item => Ids.Contains(item.Id)).Select(item => CopyText(item.Message));
        shell.Copy(string.Join(Environment.NewLine, lines));
    }

    private string CopyText(ChatMessage message)
    {
        if (ChatMediaReference.Parse(message.Body) != null)
        {
            var summary = Attachments.Cache.SummaryFor(message, Data.Recipient?.Id ?? 0);
            return !string.IsNullOrEmpty(summary?.Caption) ? summary.Caption : summary?.Label ?? UiText.Get("chats.attachment.label");
        }
        return ChatProtocol.Project(message, Data.AccountId, Data.Recipient?.Id ?? 0).Text;
    }

    internal FrameworkElement Build()
    {
        label = new TextBlock().FontSize(13).CenterVertical();
        Bar = new StackPanel().Horizontal().Spacing(6).Children(label,
            TrackButtons.Icon(Icons.View("copy", 18), CopySelection, TrackButtons.Glass, 34).Hint(UiText.Get("chats.selection.copyInOrder")),
            TrackButtons.Icon(Icons.View("x-mark", 18), Clear, TrackButtons.Text, 34));
        Bar.IsVisible = false;
        return Bar;
    }

    internal void Toggle(ChatMessage message)
    {
        if (!Ids.Add(message.Id)) Ids.Remove(message.Id);
        Refresh();
    }

    internal void Clear()
    {
        Ids.Clear();
        Refresh();
    }

    private void Refresh()
    {
        if (Bar == null) return;
        Bar.IsVisible = Ids.Count > 0;
        label.Text = UiText.Format("chats.selection.count", Ids.Count);
        foreach (var row in Messages.Rows) row.Root.Background = Ids.Contains(row.Message?.Id ?? "") ? Color.FromArgb(35, 128, 196, 249) : Color.Transparent;
    }
}
