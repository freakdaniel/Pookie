using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class ChatSearchController
{
    private FrameworkElement BuildThreadField()
    {
        MessageSearch = new TextBox().MaxLength(256).Placeholder(UiText.Get("chats.menu.search")).Background(Color.Transparent).BorderThickness(0).Padding(0).FontSize(14);
        MessageTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(220));
        MessageTimer.Tick += () => { MessageTimer.Stop(); app.Run(() => SearchMessagesAsync()); };
        MessageSearch.OnTextChanged(_ => { historySearch?.Cancel(); scanKey = null; ++revisionNumber; MessageTimer.Stop(); if (ThreadSearchOpen) MessageTimer.Start(); });
        MessageSearch.GotFocus += () => { if (ThreadSearchOpen) ThreadSearchPopup.Expanded = true; };
        MessageSearch.OnKeyDown(e =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; CloseThread(); }
            if (e.Key == Key.Enter) { e.Handled = true; app.Run(() => NavigateAsync(e.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1)); }
        });
        ThreadSearchBusy = new LoadingSpinner().Width(12).Height(12).IsActive(false).IsVisible(false).CenterVertical();
        CountLabel = new TextBlock().FontSize(11).Foreground(TextAppearance.Secondary).CenterVertical();
        SearchPrevious = TrackButtons.Icon(Icons.View("arrow-left", 17, TextAppearance.MutedIcon), () => app.Run(() => NavigateAsync(-1)), TrackButtons.Text, 30).Hint(UiText.Get("chats.search.previousResult"));
        SearchNext = TrackButtons.Icon(Icons.View("arrow-right", 17, TextAppearance.MutedIcon), () => app.Run(() => NavigateAsync(1)), TrackButtons.Text, 30).Hint(UiText.Get("chats.search.nextResult"));
        var close = TrackButtons.Icon(Icons.View("x-mark", 18, TextAppearance.MutedIcon), () => { if (MessageSearch.Text.Length > 0) MessageSearch.Text = ""; else CloseThread(); }, TrackButtons.Text, 30).Hint(UiText.Get("search.clearOrClose"));
        SearchIdentity = new Grid().Columns("20,*,Auto,30,30,30").Rows("*").Spacing(4).Children(Icons.View("magnifying-glass", 20, TextAppearance.MutedIcon).Center().Column(0), MessageSearch.Column(1).CenterVertical(), new StackPanel().Horizontal().Spacing(5).Children(ThreadSearchBusy, CountLabel).Column(2).CenterVertical(), SearchPrevious.Column(3).CenterVertical(), SearchNext.Column(4).CenterVertical(), close.Column(5).CenterVertical()).IsVisible(false);
        return SearchIdentity;
    }

    internal FrameworkElement BuildThreadPopup(FrameworkElement normalIdentity)
    {
        identity = normalIdentity;
        ThreadSearchResults = new StackPanel().Vertical().Spacing(2);
        SearchResultsTransition = new ChatPanelTransition(); SearchResultsTransition.Show(ThreadSearchResults);
        ThreadSearchPopup = new ChatSearchPopup(BuildThreadField(),
            new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0).MaxHeight(277).Content(SearchResultsTransition)).Margin(54, 4, 44, 0);
        return ThreadSearchPopup;
    }

    internal void OpenThread()
    {
        if (Data.Recipient == null) { OpenGlobal(); return; }
        findingMessages = true; scanPeer = Data.Recipient?.Id;
        ThreadSearchOpen = true; identity.IsVisible = true; SearchIdentity.IsVisible = true; ThreadSearchPopup.Searching = true;
        ThreadSearchPopup.Expanded = true; MessageSearch.Focus(); app.Run(() => SearchMessagesAsync());
    }

    internal void CloseThread()
    {
        ++revisionNumber; scanKey = null; resultKeyThread = null;
        if (ThreadSearchOpen) historySearch?.Cancel();
        if (MessageTimer != null) MessageTimer.Stop();
        ThreadSearchOpen = false;
        if (identity != null) { identity.IsVisible = true; ThreadSearchPopup.Searching = false; }
        selection.Replace([], preserveSelection: false);
        findingMessages = globalMessages && Field.Text.Length > 0;
    }
}
