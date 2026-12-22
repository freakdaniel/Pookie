using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class ChatSearchController
{
    private FrameworkElement BuildModes()
    {
        GlobalSearchModes = new ChatTabs();
        GlobalSearchModes.AddTab(UiText.Get("chats.conversations.heading"), () => { historySearch?.Cancel(); scanKey = resultKeyGlobal = null; globalMessages = false; app.Run(SearchSidebarAsync); });
        GlobalSearchModes.AddTab(UiText.Get("header.messages"), () => { CloseThread(); globalMessages = true; app.Run(SearchSidebarAsync); });
        GlobalSearchModes.IsVisible = false;
        GlobalSearchResults = new StackPanel().Vertical().Spacing(2);
        GlobalResultsTransition = new ChatPanelTransition(); GlobalResultsTransition.Show(GlobalSearchResults);
        GlobalSearchFrame = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0).Content(GlobalResultsTransition).IsVisible(false);
        Field.GotFocus += () => { forceGlobal = true; RefreshSidebar(); };
        Field.LostFocus += RefreshSidebar;
        Field.OnKeyDown(e => { if (e.Key == Key.Escape) { e.Handled = true; CloseGlobal(); } });
        return GlobalSearchModes;
    }

    internal void RefreshSidebar()
    {
        var showing = globalMessages && Field.Text.Trim().Length > 0;
        var searching = forceGlobal || Field.Text.Length > 0;
        if (searching)
        {
            GlobalSearchFrame.IsVisible = showing;
            var landing = Field.Text.Trim().Length == 0;
            if (PeopleSearch != null) PeopleSearch.IsVisible = !showing && !landing;
            if (SearchLanding != null) { SearchLanding.IsVisible = landing; if (landing) RefreshLanding(); }
        }
        if (SidebarTransition != null && searching != SidebarSearching)
        {
            SidebarSearching = searching;
            SidebarTransition.Show(searching ? SidebarSearch : SidebarNormal, searching ? 1 : -1);
        }
        if (SidebarBackSlot != null)
        {
            SidebarBack.IsTabStop = SidebarBack.IsHitTestVisible = searching;
            SidebarBackSlot.Width = searching ? 46 : 0;
            SidebarBackSlot.Opacity = searching ? 1 : 0;
        }
        GlobalSearchModes.IsVisible = true;
        if (GlobalSearchClear != null) GlobalSearchClear.IsVisible = Field.Text.Length > 0;
    }

    private void RefreshLanding()
    {
        var recent = Data.Conversations.OrderByDescending(c => Data.Workspace.Positions.ContainsKey(c.Recipient.Id))
            .ThenByDescending(c => c.LastMessage?.SentAt).Take(4).ToArray();
        var key = string.Join("|", recent.Select(c => $"{c.Id}:{c.Recipient.AvatarUrl}:{c.Recipient.Username}"));
        if (key == landingKey) return;
        landingKey = key;
        var avatars = new Grid().Columns(string.Join(",", Enumerable.Repeat("*", Math.Max(1, recent.Length)))).Rows("Auto").Spacing(4);
        for (var i = 0; i < recent.Length; i++)
        {
            var dialog = recent[i]; var avatar = Icons.Avatar(42);
            avatar.Source = Icons.Source("user", TextAppearance.MutedIcon);
            var content = new StackPanel().Vertical().Spacing(7).Children(
                new Border().Width(42).Height(42).CornerRadius(21).ClipToBounds().Child(avatar).CenterHorizontal(),
                new TextBlock().Text(dialog.Recipient.Username).FontSize(11).TextTrimming(TextTrimming.CharacterEllipsis).CenterHorizontal().MaxWidth(62));
            avatars.Add(TrackButtons.Action(content, () => { CloseGlobal(); app.Run(() => Data.SelectAsync(dialog.Recipient)); }, TrackButtons.Text, 80).Padding(2, 0).Column(i));
            var account = Data.AccountId;
            app.Run(async () => { var source = await ui.Artwork.SharedArtworkAsync(dialog.Recipient.AvatarUrl); if (!app.Disposed() && account == Data.AccountId && source != null) avatar.Source = source; });
        }
        SearchLanding.Child = new Border().Top().CornerRadius(20).Background(Color.FromRgb(36, 36, 40))
            .Padding(8).Child(avatars).IsVisible(recent.Length > 0);
    }

    private FrameworkElement BuildGlobalField()
    {
        GlobalSearchClear = TrackButtons.Icon(Icons.View("x-mark", 16, TextAppearance.MutedIcon), () => { Field.Text = ""; Field.Focus(); }, TrackButtons.Text, 28).IsVisible(false).Hint(UiText.Get("search.clear"));
        Field.Padding = new Thickness(0);
        GlobalSearchIcon = Icons.View("magnifying-glass", 20, TextAppearance.MutedIcon).Center();
        GlobalSearchBusy = new LoadingSpinner().Width(16).Height(16).IsActive(false).IsVisible(false).Center();
        var card = new GlassCard().Height(40).CornerRadius(20).Padding(12, 0).Child(new Grid().Columns("20,*,Auto").Rows("*").Spacing(10).Children(
            new Grid().Columns("*").Rows("*").Children(GlobalSearchIcon, GlobalSearchBusy).Column(0), Field.Column(1).CenterVertical(), GlobalSearchClear.Column(2).CenterVertical()));
        card.MouseDown += e =>
        {
            if (!e.Handled && e.Button == MouseButton.Left) Field.Focus();
        };
        Field.GotFocus += () => card.SetEmphasized(true); Field.LostFocus += () => card.SetEmphasized(false);
        return card;
    }

    internal void CloseGlobal()
    {
        historySearch?.Cancel(); scanKey = resultKeyGlobal = null; globalMessages = forceGlobal = Filtering = false;
        GlobalSearchModes.Select(0); Field.Text = ""; sidebarTimer.Stop(); RefreshSidebar(); InboxStatus.Value = ""; ui.RenderInbox();
        if (Data.Recipient != null) ui.FocusComposer(); else app.Window().FocusManager.ClearFocus();
    }

    internal void OpenGlobal()
    {
        CloseThread(); forceGlobal = globalMessages = findingMessages = true; scanPeer = null;
        GlobalSearchModes.Select(1); RefreshSidebar(); Field.Focus(); app.Run(() => SearchMessagesAsync());
    }
}
