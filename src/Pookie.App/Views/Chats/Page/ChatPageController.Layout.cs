using Pookie.Localization;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    internal static readonly Color ChatGlassSurface = PopupAppearance.Surface;
    internal readonly ObservableValue<string> InboxStatus = new(""), ThreadStatus = new("");
    internal ChatInboxView inboxView = null!;
    internal ItemsControl chatInbox = null!, chatMessagesView = null!;
    internal ChatViewport chatViewport = null!;
    internal TextBlock chatName = null!, chatFloatingDateText = null!;
    internal GlassCard chatFloatingDate = null!;
    private ChatDateLayer chatDateLayer = null!;
    internal Image chatHeaderAvatar = null!;
    internal ChatLoadingView chatInboxLoading = null!, chatThreadLoading = null!;
    internal Button chatBack = null!;
    internal GlassCard chatIdentityCard = null!;
    internal FrameworkElement chatNormalIdentity = null!;
    internal Button chatOptions = null!;
    internal AnimatedContextMenu chatOptionsMenu = null!;
    internal ChatColumns Columns = null!;
    internal DispatcherTimer PollTimer = null!;
    internal ChatMediaHosting chatMedia = new();
    internal KlipyClient klipy = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Border, ChatBubbleRow> chatRows = new();
    internal IEnumerable<ChatBubbleRow> ChatRows => chatRows.Select(pair => pair.Value);

    internal FrameworkElement Build()
    {
        inboxView = new(ChatBubbleRow.ChatAccent, TextAppearance.MutedIcon, DescribeInboxRow,
            recipient => app.Run(() => Data.SelectAsync(recipient)), ToggleChatPin, LoadInboxAvatar);
        chatInbox = inboxView.CreateList(chatInboxItems);
        chatInboxLoading = new(chatInbox, inbox: true);
        var inbox = Search.BuildSidebar(chatInboxLoading.Root, inboxView.CreateList(chatInboxItems));

        chatName = new TextBlock().Text(UiText.Get("chats.messages.heading")).FontSize(16).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis);
        chatBack = TrackButtons.Icon(Icons.View("arrow-left", 20), () => { Composer.SaveDraft(); Columns.Selected = false; }, TrackButtons.Text, 36).IsVisible(false);
        chatMessagesView = new ItemsControl().Items(Array.Empty<ChatMessageItem>(), m => m.Key).ItemsLayout(new RowsLayout())
            .Background(Color.Transparent).BorderThickness(0).Padding(0).ItemPadding(new Thickness(0, 0, 0, 0));
        chatMessagesView.MouseWheel += _ => BeginChatUserScroll();
        chatMessagesView.ItemTemplate = ChatMessageTemplate();
        chatMessagesView.ItemsSource = ItemsView.Create(chatMessageItems, m => m.Body, m => m.Key);
        chatFloatingDateText = new TextBlock().FontSize(12).SemiBold();
        chatFloatingDate = new GlassCard { HoverEnabled = false, ShadowEnabled = false }.Background(Color.FromArgb(222, 48, 51, 56)).CornerRadius(14).Padding(12, 5)
            .Child(chatFloatingDateText).CenterHorizontal().IsVisible(false);
        chatFloatingDate.VerticalAlignment = VerticalAlignment.Top; chatFloatingDate.IsHitTestVisible = false;
        chatDateLayer = new(chatFloatingDate);
        chatViewport = new ChatViewport(chatMessagesView, PopupAppearance.AppBackground).Initialize();
        chatViewport.SynchronizeScroll = SynchronizeChatScroll;
        chatViewport.Restoring = () => chatScroll.Restoring;
        chatViewport.ComposerResizing = () => Composer.Surface is { IsResizing: true };
        chatThreadLoading = new(new Grid().Columns("*").Rows("*").Children(chatViewport, chatDateLayer), inbox: false);
        var historyArea = chatThreadLoading.Root;
        chatMessagesView.MouseDown += _ => Search.CollapseResults();
        Composer.Build();
        // The vector placeholder has its own shared raster. A second,
        // per-Image surface can oscillate between the window and glass scales.
        chatHeaderAvatar = Icons.Avatar(38);
        chatHeaderAvatar.Source = Icons.Source("user", TextAppearance.MutedIcon);
        var identity = TrackButtons.Action(new Grid().Columns("38,*").Rows("*").Spacing(10).Children(
            new Border().Width(38).Height(38).CornerRadius(19).ClipToBounds().Child(chatHeaderAvatar).Column(0).CenterVertical(),
            chatName.Column(1).Left().CenterVertical()), Info.Open, TrackButtons.Text, 46).Padding(0);
        ((FrameworkElement)identity.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
        ((MaterialTrackButton)identity).SuppressStateLayer();
        var find = TrackButtons.Icon(Icons.View("magnifying-glass", 21, TextAppearance.MutedIcon), Search.OpenThread, TrackButtons.Text, 36);
        shell.Shortcut(find, ShortcutAction.Find, UiText.Get("chats.menu.search"));
        chatNormalIdentity = new Grid().Columns("Auto,*,36,36").Rows("*").Spacing(8).Children(chatBack.Column(0).CenterVertical(), identity.Column(1).CenterVertical(), find.Column(2).CenterVertical());
        chatIdentityCard = new GlassCard { HoverEnabled = false }.Background(ChatGlassSurface).Height(48).CornerRadius(24).Padding(4, 0).MaxWidth(ChatColumns.ReadingWidth).CenterHorizontal().Child(new ChatMessageColumn(chatNormalIdentity).Initialize());
        chatOptions = TrackButtons.Icon(Icons.View("dots-three", 24, TextAppearance.MutedIcon), () => chatOptionsMenu.Show(chatOptions), TrackButtons.Text, 36)
            .CornerRadius(18).Hint(UiText.Get("chats.conversation.actions"));
        ((Grid)chatNormalIdentity).Add(chatOptions.Column(3).CenterVertical());
        chatOptionsMenu = ChatOptionsMenu.Attach(chatOptions, () => Data.Recipient, user => app.Run(() => catalog.OpenUser(user)),
            () => app.Run(() => shell.ShowSettings(SettingsSection.Chats)), Search.OpenThread, Info.Open);
        FrameworkElement ReadingChrome(FrameworkElement content) => new ChatMessageColumn(content, () => Columns.ScrollGutter).Initialize()
            .Bind(UIElement.IsVisibleProperty, content, UIElement.IsVisibleProperty);
        var threadStatus = new TextBlock().BindText(ThreadStatus).BindIsVisible(ThreadStatus, value => value.Length > 0)
            .FontSize(12).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap);
        var thread = new DockPanel().LastChildFill().Spacing(12).Children(
            ReadingChrome(chatIdentityCard).DockTop(),
            ReadingChrome(threadStatus).DockTop(),
            ReadingChrome(ChatSelectionView()).DockTop(), ReadingChrome(Composer.Card).DockBottom(), historyArea);
        var threadSurface = new ChatStage(new Grid().Columns("*").Rows("*").Children(thread, new ChatStage(Search.BuildThreadPopup(chatNormalIdentity), rightInset: () => Columns.ScrollGutter).Initialize()), centerReadingColumn: false).Initialize();
        Columns = new ChatColumns(new GlassCard(PopupAppearance.AppBackground).Background(ChatGlassSurface).CornerRadius(24).Padding(12).Margin(0, 0, 0, 16).Child(inbox), threadSurface, compact => chatBack.IsVisible = compact).Initialize();
        Columns.GeometryChanged = chatViewport.InvalidateArrange;
        Columns.SetDetails(Info.Build(Columns, chatHeaderAvatar));
        Columns.CloseDetails = Info.Close;
        Columns.OverlayHeader = chatIdentityCard;
        Columns.SizeChanged += _ => Composer.Layout.InvalidateMeasure();
        PollTimer = new DispatcherTimer(TimeSpan.FromSeconds(1));
        PollTimer.Tick += Data.PollIfDue;
        app.Page.Changed += PageChanged;
        Composer.Refresh();
        return Columns;
    }

    private void PageChanged()
    {
        if (app.Page.Value == Page.Chats)
        {
            PollTimer.Start();
            return;
        }

        app.Run(Voice.StopAsync);
        app.Run(Voice.StopPlaybackAsync);
        if (!app.Settings().ChatBackgroundRefresh) Data.Polling.Cancel();
        Search.Pause();
        chatInboxLoading.Pause();
        chatThreadLoading.Pause();
        Emoji.Close();
        CancelChatReads();
        Composer.SaveDraft();
        Composer.SetDragging(false);
        foreach (var row in ChatRows) row.Spinner.IsActive = false;
    }

    private void LoadInboxAvatar(string? url, Action<ImageSource> apply)
    {
        var session = app.Api.Session;
        app.Run(async () =>
        {
            var source = await catalog.Artwork.SharedArtworkAsync(url);
            if (!app.Disposed() && app.Api.Session == session && source != null) apply(source);
        });
    }

    internal IDataTemplate ChatMessageTemplate() => new DelegateTemplate<ChatMessageItem>(context =>
    {
        var row = new ChatBubbleRow(BubbleBindings); chatRows.Add(row.Root, row); context.Register("row", row.Root); return new ChatMessageColumn(row.Root, () => Columns.ScrollGutter).Initialize();
    }, (_, message, _, context) => { var row = ChatRow(context); row.Bind(message.Message); row.ItemKey = message.Key; },
       (_, _, _, context) => { ChatRow(context).Bound = false; chatPresentationDirty = true; });

    private ChatBubbleRow ChatRow(TemplateContext context) => chatRows.TryGetValue(context.Get<Border>("row"), out var row) ? row : throw new InvalidOperationException("Missing chat row.");
}
