using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class ChatSearchController
{
    internal async Task SearchMessagesAsync(bool scanning = false)
    {
        if (Data.History == null || !ThreadSearchOpen && !globalMessages) return;
        var thread = ThreadSearchOpen; var query = (thread ? MessageSearch.Text : Field.Text).Trim();
        var scope = thread ? Data.Recipient?.Id : null; var account = Data.AccountId; var revision = ++revisionNumber; var store = Data.History;
        ChatSearchHit[] results = [];
        if (query.Length > 0)
            results = await store.SearchAsync(query, scope, Data.ReadToken());
        if (app.Disposed() || account != Data.AccountId || revision != revisionNumber || Data.History != store || thread != ThreadSearchOpen) return;
        var resultKey = query + ":" + scope + ":" + string.Join("|", results.Select(hit => hit.PeerId + ":" + hit.Message.Id));
        var unchanged = resultKey == (thread ? resultKeyThread : resultKeyGlobal);
        if (unchanged) { if (!scanning) StartScan(query, scope); return; }
        var target = new StackPanel().Vertical().Spacing(2);
        if (thread) { ThreadSearchResults = target; resultKeyThread = resultKey; }
        else { GlobalSearchResults = target; resultKeyGlobal = resultKey; }
        if (thread)
        {
            selection.Replace(results, preserveSelection: scanning);
            CountLabel.Text = selection.Counter;
            SearchPrevious.IsEnabled = SearchNext.IsEnabled = results.Length > 0;
        }
        for (var i = 0; i < results.Length; i++)
        {
            var hit = results[i]; var index = i;
            target.Add(BuildResult(hit, () => app.Run(thread ? () => OpenHitAsync(index) : () => ui.Jump(hit.PeerId, hit.Message.Id, false))));
        }
        if (results.Length == 0)
        {
            var empty = new TextBlock().Text(query.Length == 0 ? UiText.Get("search.text.placeholder") : HistoryLoading ? UiText.Get("search.loading") : UiText.Get("search.empty")).FontSize(13).Foreground(TextAppearance.Secondary).Margin(12, 14);
            empty.Tag = "chat.search.empty"; target.Add(empty);
        }
        if (thread) { SearchResultsTransition.Show(target); if (!scanning) ThreadSearchPopup.Expanded = true; }
        else { GlobalResultsTransition.Show(target); RefreshSidebar(); }
        if (!scanning) StartScan(query, scope);
    }

    internal FrameworkElement BuildResult(ChatSearchHit hit, Action activate)
    {
        var dialog = Data.Conversations.FirstOrDefault(c => c.Recipient.Id == hit.PeerId);
        var author = ThreadSearchOpen && hit.Message.SenderId == Data.AccountId ? app.User() : dialog?.Recipient;
        var name = author?.Username ?? UiText.Get("chats.conversation.label");
        var avatar = Icons.Avatar(32); avatar.Source = Icons.Source("user", TextAppearance.MutedIcon);
        var content = new Grid().Columns("32,*").Rows("*").Spacing(10).Children(new Border().CornerRadius(16).ClipToBounds().BorderThickness(0).Child(avatar).Width(32).Height(32).Column(0).CenterVertical(),
            new StackPanel().Vertical().Spacing(4).Column(1).CenterVertical().Children(new Grid().Columns("*,Auto").Rows("Auto").Spacing(6).Children(
                new TextBlock().Text(name).FontSize(13).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis).Column(0),
                new TextBlock().Text(ChatPresentation.InboxTime(hit.Message.SentAt, DateTimeOffset.UtcNow)).FontSize(10).Foreground(TextAppearance.Secondary).Column(1)),
                BuildSnippet(ChatProtocol.Project(hit.Message, Data.AccountId, hit.PeerId).Text)));
        var button = TrackButtons.Action(content, activate, TrackButtons.Text, 64).Padding(8, 0).CornerRadius(12);
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        var account = Data.AccountId;
        app.Run(async () => { var image = await ui.Artwork.SharedArtworkAsync(author?.AvatarUrl); if (image != null && !app.Disposed() && account == Data.AccountId) avatar.Source = image; });
        return button;
    }

    private TextBlock BuildSnippet(string body)
    {
        var text = ChatPresentation.MessagePreview(body); var query = (ThreadSearchOpen ? MessageSearch.Text : Field.Text).Trim();
        var label = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary).TextTrimming(TextTrimming.CharacterEllipsis);
        var match = query.Length == 0 ? -1 : text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (match < 0) { label.Text = text; return label; }
        var boundaries = System.Globalization.StringInfo.ParseCombiningCharacters(text).Append(text.Length).ToArray();
        var start = boundaries.Last(b => b <= match); var end = boundaries.First(b => b >= match + query.Length);
        var excerpt = boundaries.Last(b => b <= Math.Max(0, start - 35));
        if (excerpt > 0) label.Inlines.Add(new Aprillz.MewUI.Controls.Run("…"));
        if (start > excerpt) label.Inlines.Add(new Aprillz.MewUI.Controls.Run(text[excerpt..start]));
        label.Inlines.Add(new Aprillz.MewUI.Controls.Run(text[start..end]) { Foreground = ChatBubbleRow.ChatAccent, FontWeight = FontWeight.SemiBold });
        var excerptEnd = boundaries.First(b => b >= Math.Min(text.Length, end + 160));
        if (end < excerptEnd) label.Inlines.Add(new Aprillz.MewUI.Controls.Run(text[end..excerptEnd]));
        if (excerptEnd < text.Length) label.Inlines.Add(new Aprillz.MewUI.Controls.Run("…"));
        return label;
    }

    internal Task NavigateAsync(int direction) => OpenHitAsync(selection.Next(direction));

    internal async Task OpenHitAsync(int index)
    {
        if (selection.Select(index) is not { } hit) return;
        await ui.Jump(hit.PeerId, hit.Message.Id, true);
        if (!ThreadSearchOpen || selection.Index < 0) return;
        CountLabel.Text = selection.Counter;
        ThreadSearchPopup.Expanded = false;
    }
}
