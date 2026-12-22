using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;
using Aprillz.MewUI.Automation;

namespace Pookie.App;

internal sealed record ChatEmojiBindings(Func<Rect> Bounds, Action CloseMenus, Func<KlipyClient> Klipy);

/// <summary>Manages the shared picker for emoji insertion, reactions and GIF attachments.</summary>
internal sealed partial class ChatEmojiController(
    ChatPageContext app, ChatDataController Data, ChatComposerController Composer,
    ChatVoiceController Voice, ChatMediaController Attachments, ChatMediaPresenter MediaView,
    ChatEmojiBindings ui) : IDisposable
{
    internal readonly ObservableValue<bool> GifsOpen = new(false);
    internal TextBox Search = null!;
    internal TextBlock GifStatus = null!;
    internal TrackCollectionGrid GifResults = null!;
    private ScrollViewer GifScroll = null!;
    private CancellationTokenSource? GifLoading;
    private long GifGeneration;
    private long Generation;
    internal ChatPopupLayer Popup = null!;
    internal GlassCard Card = null!;
    internal ChatEmojiPanelLayout Layout = null!;
    internal ChatPanelTransition PanelTransition = null!;
    internal ItemsControl Results = null!;
    private ChatEmojiResultsFade ResultsFade = null!;
    private FrameworkElement GifBody = null!, Body = null!;
    internal StackPanel Categories = null!;
    internal ChatEmojiModeBar Modes = null!;
    internal Button GifRetry = null!;
    private DispatcherTimer SearchTimer = null!;
    private DispatcherTimer LeaveTimer = null!;
    internal bool Loading, Updating, GifMode;
    private string? Group;
    internal ChatMessage? Target;
    private long Peer, Account;
    private Rect? Anchor;
    private readonly List<(Button Button, string? Group)> CategoryButtons = [];
    private sealed record EmojiRow(string Key, string Title, ChatEmoji[] Values);
    internal sealed class EmojiSlot { internal string? Value; }
    internal readonly System.Runtime.CompilerServices.ConditionalWeakTable<Button, EmojiSlot> Slots = new();

    internal FrameworkElement Build()
    {
        Search = new TextBox().Placeholder(UiText.Get("chats.emoji.search")).Background(Color.Transparent).BorderThickness(0).FontSize(13).MaxLength(100);
        Search.OnTextChanged(_ =>
        {
            if (Updating) return;
            UpdateSearchMode();
            SearchTimer.Stop(); SearchTimer.Start();
        });
        Search.OnKeyDown(e => { if (e.Key == Key.Enter && GifMode) { e.Handled = true; app.Run(SearchGifsAsync); } });
        SearchTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(220));
        SearchTimer.Tick += () => { SearchTimer.Stop(); if (GifMode) app.Run(SearchGifsAsync); else RefreshResults(); };
        GifStatus = new TextBlock().FontSize(13).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap).MaxWidth(280).CenterHorizontal();
        GifRetry = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.retry")).FontSize(13), () => app.Run(SearchGifsAsync), TrackButtons.Text, 32).CenterHorizontal().IsVisible(false);
        GifResults = new TrackCollectionGrid(3, 94, 3);
        GifScroll = new ScrollViewer().Content(GifResults).Background(Color.Transparent).BorderThickness(0).Padding(6, 0, 6, 6);
        GifScroll.ScrollChanged += QueueVisiblePreviews;
        GifBody = new Grid().Columns("*").Rows("*").Children(GifScroll,
            new StackPanel().Vertical().Spacing(8).Center().Children(GifStatus, GifRetry));
        Results = new ItemsControl().Items(Array.Empty<EmojiRow>(), r => r.Key).ItemsLayout(new RowsLayout())
            .Background(Color.Transparent).BorderThickness(0).Padding(8, 0).ItemPadding(new Thickness(0));
        Results.ItemTemplate = CreateRowTemplate();
        Body = ResultsFade = new ChatEmojiResultsFade(Results).Initialize();
        PanelTransition = new ChatPanelTransition(); PanelTransition.Show(Body);
        Categories = new StackPanel().Horizontal().Spacing(0);
        void Category(string? group, string icon)
        {
            var button = TrackButtons.Icon(Icons.View(icon, 19, TextAppearance.MutedIcon), () => SelectCategory(group), TrackButtons.Text, 34).Width(34).Padding(6, 0);
            CategoryButtons.Add((button, group)); Categories.Add(button);
        }
        Category(null, "clock");
        foreach (var group in ChatEmojiCatalog.Groups) Category(group.Group, group.Icon);
        var categories = new ScrollViewer().HorizontalScroll(ScrollMode.Auto).VerticalScroll(ScrollMode.Disabled).Content(Categories).Padding(0).BorderThickness(0).Background(Color.Transparent);
        Modes = new ChatEmojiModeBar(SetGifMode);
        Layout = new ChatEmojiPanelLayout(categories, MaterialSearchField.Create(Search), PanelTransition, Modes).Initialize();
        Card = new GlassCard(PopupAppearance.AppBackground) { HoverEnabled = false, Focusable = true }.Background(PopupAppearance.Surface).CornerRadius(20).Padding(0).Child(Layout);
        LeaveTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(180));
        LeaveTimer.Tick += () =>
        {
            LeaveTimer.Stop();
            if (!Card.IsMouseOver && !Composer.EmojiButton.IsMouseOver) Close();
        };
        Card.MouseEnter += _ => LeaveTimer.Stop();
        Card.MouseLeave += _ => { LeaveTimer.Stop(); LeaveTimer.Start(); };
        Popup = new ChatPopupLayer(Card, () => Anchor ?? Composer.EmojiButton.Bounds, ui.Bounds).Initialize();
        Popup.Closed = () => { Target = null; Anchor = null; ClearGifResults(); };
        Card.OnKeyDown(e => { if (e.Key == Key.Escape) { e.Handled = true; Close(); Composer.Input.Focus(); } });
        return Popup;
    }

    private DelegateTemplate<EmojiRow> CreateRowTemplate() => new DelegateTemplate<EmojiRow>(context =>
    {
        var title = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary).CenterVertical().Margin(6, 0);
        var grid = new Grid().Columns("*,*,*,*,*,*,*,*").Rows("40");
        context.Register("title", title); context.Register("grid", grid);
        for (var i = 0; i < 8; i++)
        {
            var image = ChatEmojiArtwork.View("");
            var slot = new EmojiSlot();
            var button = TrackButtons.Action(image, () => { if (slot.Value != null) Pick(slot.Value); }, TrackButtons.Text, 40).Padding(2).CornerRadius(10).Column(i);
            Slots.Add(button, slot);
            context.Register("image" + i, image); context.Register("button" + i, button); grid.Add(button);
        }
        var root = new Grid().Columns("*").Rows("*").Children(title, grid); context.Register("root", root); return root;
    }, (_, row, _, context) =>
    {
        var title = context.Get<TextBlock>("title"); title.Text = row.Title; title.IsVisible = row.Title.Length > 0;
        context.Get<Grid>("root").Height = row.Title.Length > 0 ? 28 : 40;
        context.Get<Grid>("grid").IsVisible = row.Title.Length == 0;
        for (var i = 0; i < 8; i++)
        {
            var button = context.Get<Button>("button" + i); var emoji = row.Values.ElementAtOrDefault(i);
            AutomationProperties.SetName(button, emoji?.Name ?? "");
            button.IsVisible = emoji != null; Slots.GetValue(button, _ => new()).Value = emoji?.Value;
            context.Get<Image>("image" + i).Source = emoji == null ? null : ChatEmojiArtwork.Source(emoji.Value);
        }
    }, (_, _, _, context) => { for (var i = 0; i < 8; i++) context.Get<Image>("image" + i).Source = null; });

    internal async Task ToggleAsync()
    {
        if (Popup.IsOpen) { Close(); Composer.Input.Focus(); return; }
        if (Data.Recipient == null || Composer.Sending || Voice.Draft != null || Voice.Recording) return;
        Target = null; Anchor = null;
        await OpenAsync();
    }

    private async Task OpenAsync()
    {
        if (Data.Recipient == null) return;
        Account = Data.AccountId; Peer = Data.Recipient.Id;
        ui.CloseMenus();
        Composer.CloseAttachMenu();
        Updating = true; Search.Text = ""; Updating = false;
        Group = null; Layout.SearchMode(false, true); Loading = true;
        SetGifMode(false); Popup.Show(); Card.Focus();
        var generation = ++Generation;
        await Task.Run(ChatEmojiCatalog.Warm);
        if (app.Disposed() || !Popup.IsOpen || generation != Generation || Account != Data.AccountId || Peer != Data.Recipient?.Id) return;
        Loading = false; RefreshResults();
    }

    internal void SetGifMode(bool gif)
    {
        if (gif && (!Popup.IsOpen || !app.Settings().KlipyEnabled || Target != null)) return;
        var changed = GifMode != gif; GifMode = gif;
        Modes.SetMode(gif, app.Settings().KlipyEnabled && Target == null);
        GifsOpen.Value = gif && Popup.IsOpen;
        Updating = true; if (changed) Search.Text = ""; Updating = false;
        Search.Placeholder = gif ? UiText.Get("chats.gifs.search") : UiText.Get("chats.emoji.search");
        Categories.IsVisible = !gif;
        UpdateSearchMode();
        PanelTransition.Show(gif ? GifBody : Body, gif ? 1 : -1);
        if (gif)
        {
            GifsOpen.Value = true;
            GifStatus.IsVisible = !ui.Klipy().Available;
            GifStatus.Text = ui.Klipy().Available ? "" : UiText.Get("chats.gifs.unavailable");
            GifRetry.IsVisible = false;
            if (ui.Klipy().Available) app.Run(SearchGifsAsync);
        }
        else { ClearGifResults(); if (!Loading) RefreshResults(); }
    }

    internal void UpdateSearchMode() => Layout.SearchMode(GifMode || Search.Text.Trim().Length > 0);
    internal void SelectCategory(string? group)
    { Group = group; Updating = true; Search.Text = ""; Updating = false; UpdateSearchMode(); RefreshResults(); Card.Focus(); }
    private void RefreshResults()
    {
        if (Loading || GifMode) return;
        var rows = new List<EmojiRow>();
        void Section(string key, string title, IEnumerable<ChatEmoji> values)
        {
            var array = values.ToArray(); if (array.Length == 0) return;
            rows.Add(new(key + ":title", title, []));
            var index = 0; foreach (var chunk in array.Chunk(8)) rows.Add(new(key + ":" + index++, "", chunk));
        }
        var query = Search.Text.Trim();
        if (query.Length > 0) Section("search", UiText.Get("search.results.heading"), ChatEmojiCatalog.Search(query));
        else if (Group != null) Section(Group, ChatEmojiCatalog.Title(Group), ChatEmojiCatalog.Search("", Group));
        else
        {
            Section("recent", UiText.Get("common.recent"), (Data.Workspace.RecentEmoji ?? ChatProtocol.Reactions).Select(ChatEmojiCatalog.Find).OfType<ChatEmoji>());
            foreach (var group in ChatEmojiCatalog.Groups) Section(group.Group, group.Title, ChatEmojiCatalog.All.Where(e => e.Group == group.Group));
        }
        if (rows.Count == 0) rows.Add(new("empty", UiText.Get("search.empty"), []));
        ResultsFade.Replace(() =>
        {
            Results.ItemsSource = ItemsView.Create(rows, r => r.Key, r => r.Key);
            if (Results.FindVisualChild<ScrollViewer>() is ScrollViewer scroll) scroll.SetScrollOffsets(0, 0);
        }, Popup.Reveal > .99);
        foreach (var (button, group) in CategoryButtons)
        { TrackButtons.SetVariant(button, group == Group ? TrackButtons.Tonal : TrackButtons.Text); ((MaterialTrackButton)button).SetPassive(group == Group); }
    }

    internal void Pick(string value)
    {
        if (!Popup.IsOpen || Data.Recipient?.Id != Peer || Data.AccountId != Account || !ChatEmojiCatalog.IsEmoji(value)) return;
        if (Target is { } target) { Close(); app.Run(() => Composer.ReactAsync(target, value)); return; }
        if (!Composer.InsertEmoji(value)) return;
        Data.Workspace = Data.Workspace with { RecentEmoji = ChatEmojiCatalog.Remember(Data.Workspace.RecentEmoji, value) }; Data.SaveWorkspace();
    }

    internal void Close()
    {
        LeaveTimer?.Stop();
        SearchTimer?.Stop(); GifsOpen.Value = false; ++GifGeneration; ++Generation;
        ResultsFade?.Stop();
        GifLoading?.Cancel(); GifLoading?.Dispose(); GifLoading = null;
        GifPreviewQueue.Clear(); Popup?.Close();
        if (GifResults != null) { MediaView.StopAnimations(GifResults); StopGifSkeletons(); }
    }

    internal Task OpenReactionAsync(ChatMessage message, Rect anchor)
    {
        Target = message;
        Anchor = anchor;
        return OpenAsync();
    }

    internal void ObserveFocus()
    {
        if (!Popup.IsOpen) return;
        if (Account != Data.AccountId || Peer != Data.Recipient?.Id ||
            !Popup.IsFocusWithin && !Composer.EmojiButton.IsFocusWithin && !Composer.Input.IsFocusWithin)
            Close();
    }

    internal void DisableGifs()
    {
        if (Popup.IsOpen) SetGifMode(false);
        Attachments.CancelKlipy();
        Composer.RemoveGif();
    }

    internal void RefreshAnimations()
    {
        if (app.Settings().ChatAnimateGifs && GifsOpen.Value) app.Run(SearchGifsAsync);
    }

    internal void Reset()
    {
        Close();
        Popup?.Close(true);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Reset();
        GifScroll.ScrollChanged -= QueueVisiblePreviews;
        LeaveTimer.Dispose();
        SearchTimer.Dispose();
        ChatEmojiArtwork.Clear();
    }
}
