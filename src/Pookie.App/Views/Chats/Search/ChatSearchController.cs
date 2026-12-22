using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;
using Aprillz.MewUI.Animation;
using System.Collections.ObjectModel;

namespace Pookie.App;

internal sealed record ChatSearchBindings(
    ArtworkLoader Artwork, ObservableCollection<ChatConversation> Items,
    ObservableValue<string> InboxStatus, ObservableValue<string> ThreadStatus,
    Action FocusComposer, Action RenderInbox, Func<long, string, bool, Task> Jump, Func<Task> RefreshMedia);

/// <summary>Coordinates sidebar and conversation search, including the shared history scan.</summary>
internal sealed partial class ChatSearchController : IDisposable
{
    private readonly ChatPageContext app;
    private readonly ChatDataController Data;
    private readonly ChatSearchBindings ui;
    private ObservableValue<string> InboxStatus => ui.InboxStatus;
    private ObservableValue<string> ThreadStatus => ui.ThreadStatus;

    internal ChatSearchController(ChatPageContext app, ChatDataController data, ChatSearchBindings ui)
    {
        this.app = app;
        Data = data;
        this.ui = ui;
    }

    private FrameworkElement identity = null!;
    private DispatcherTimer sidebarTimer = null!;
    internal TextBox Field = null!;
    internal TextBox MessageSearch = null!;
    internal Button More = null!;
    internal bool Filtering { get; private set; }
    internal bool HistoryLoading { get; private set; }
    internal TextBlock? HistoryProgress;
    private bool findingMessages;
    private long? scanPeer;
    private CancellationTokenSource? historySearch;
    private ChatTabs GlobalSearchModes = null!;
    internal StackPanel GlobalSearchResults = null!, ThreadSearchResults = null!;
    internal FrameworkElement GlobalSearchFrame = null!, SearchIdentity = null!;
    internal ChatSearchPopup ThreadSearchPopup = null!;
    internal ChatPanelTransition SidebarTransition = null!, SearchResultsTransition = null!, GlobalResultsTransition = null!;
    internal Border SearchLanding = null!;
    private string? landingKey;
    internal FrameworkElement SidebarNormal = null!, SidebarSearch = null!, PeopleSearch = null!;
    internal Border SidebarBackSlot = null!;
    internal Button SidebarBack = null!;
    internal bool SidebarSearching;
    private string? scanKey;
    private string? resultKeyThread, resultKeyGlobal;
    private Image GlobalSearchIcon = null!;
    private LoadingSpinner GlobalSearchBusy = null!, ThreadSearchBusy = null!;
    internal TextBlock CountLabel = null!;
    internal Button SearchPrevious = null!, SearchNext = null!, GlobalSearchClear = null!;
    internal DispatcherTimer MessageTimer = null!;
    private bool globalMessages, forceGlobal;
    internal bool ThreadSearchOpen { get; private set; }
    private readonly ChatSearchSelection selection = new();
    internal ChatSearchHit[] Hits => selection.Hits;
    private long revisionNumber;

    internal FrameworkElement BuildSidebar(FrameworkElement normal, FrameworkElement people)
    {
        Field = new TextBox().Placeholder(UiText.Get("header.search")).Background(Color.Transparent).BorderThickness(0).FontSize(13).OnTextChanged(_ =>
        {
            historySearch?.Cancel(); scanKey = null; ++Data.SearchRevision;
            if (GlobalSearchModes != null) RefreshSidebar();
            sidebarTimer.Stop(); sidebarTimer.Start();
        });
        sidebarTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(450));
        sidebarTimer.Tick += () => { sidebarTimer.Stop(); app.Run(SearchSidebarAsync); };
        More = TrackButtons.Action(new TextBlock().Text(UiText.Get("chats.loadMore.conversations")).FontSize(12), () => app.Run(Data.LoadMoreAsync), TrackButtons.Text, 34).IsVisible(false);
        var searchModes = BuildModes();
        SidebarNormal = normal;
        PeopleSearch = people; SearchLanding = new Border().BorderThickness(0).Background(Color.Transparent).IsVisible(false);
        SidebarSearch = new DockPanel().LastChildFill().Spacing(10).Children(searchModes.DockTop(),
            new Grid().Columns("*").Rows("*").Children(people, GlobalSearchFrame, SearchLanding));
        SidebarTransition = new ChatPanelTransition(); SidebarTransition.Show(SidebarNormal);
        SidebarBack = TrackButtons.Icon(Icons.View("arrow-left", 22, TextAppearance.MutedIcon), CloseGlobal, TrackButtons.Text, 40)
            .Hint(UiText.Get("chats.navigation.back")).Left().IsHitTestVisible(false);
        SidebarBack.IsTabStop = false;
        SidebarBackSlot = new Border().Width(0).Height(40).BorderThickness(0).Background(Color.Transparent)
            .ClipToBounds().Child(SidebarBack).Opacity(0);
        SidebarBackSlot.Transitions = DesktopMotion.PrefersReducedMotion()
            ? [Transition.Create(UIElement.OpacityProperty, 160)]
            : [Transition.Create(FrameworkElement.WidthProperty, 200), Transition.Create(UIElement.OpacityProperty, 160)];
        return new DockPanel().LastChildFill().Spacing(12).Children(
            new DockPanel().LastChildFill().Children(SidebarBackSlot.DockLeft(), BuildGlobalField()).DockTop(),
            new TextBlock().BindText(InboxStatus).BindIsVisible(InboxStatus, text => text.Length > 0).FontSize(12).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap).DockTop(),
            More.DockBottom(), SidebarTransition);
    }

    internal void Find()
    {
        if (Data.Recipient == null) Field.Focus();
        else OpenThread();
    }

    internal async Task SearchSidebarAsync()
    {
        var query = Field.Text.Trim();
        if (app.Page.Value != Page.Chats || app.User() == null || app.Api.Session == null) return;
        var search = ++Data.SearchRevision;
        Filtering = query.Length > 0;
        if (!Filtering)
        {
            InboxStatus.Value = "";
            ui.RenderInbox();
            if (globalMessages && forceGlobal) await SearchMessagesAsync();
            return;
        }

        RefreshSidebar();
        More.IsVisible = false;
        if (globalMessages)
        {
            InboxStatus.Value = "";
            findingMessages = true;
            scanPeer = null;
            await SearchMessagesAsync();
            return;
        }

        await Data.SearchPeopleAsync(query, search, items => ChatPageItems.Apply(ui.Items, items, c => c.Id));
    }

    internal void CollapseResults()
    {
        if (ThreadSearchOpen) ThreadSearchPopup.Expanded = false;
    }

    internal void LeaveThread()
    {
        CloseThread();
        MessageSearch.Text = "";
    }

    internal void Pause() => sidebarTimer.Stop();

    internal void Reset()
    {
        Filtering = false;
        globalMessages = forceGlobal = findingMessages = HistoryLoading = false;
        MessageSearch.Text = ""; CountLabel.Text = "";
        Field.Text = ""; sidebarTimer.Stop(); GlobalSearchResults.Clear(); ThreadSearchResults.Clear();
        SearchLanding.Child = null; landingKey = null; SearchLanding.IsVisible = false;
        GlobalSearchFrame.IsVisible = false; ThreadSearchPopup.Reset(); GlobalResultsTransition.Reset(); GlobalResultsTransition.Show(GlobalSearchResults);
        SearchResultsTransition.Reset(); SearchResultsTransition.Show(ThreadSearchResults);
        SidebarTransition.Reset(); SidebarTransition.Show(SidebarNormal); SidebarSearching = false; scanKey = resultKeyThread = resultKeyGlobal = null;
        RefreshSidebar(); RefreshActivity(false);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        ++revisionNumber;
        historySearch?.Cancel();
        historySearch?.Dispose();
        historySearch = null;
        sidebarTimer.Dispose();
        MessageTimer.Dispose();
    }
}
