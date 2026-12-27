using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal enum ChatInfoTab
{
    /// <summary>Shared music</summary>
    Music,
    /// <summary>Shared photos</summary>
    Photos,
    /// <summary>Shared videos</summary>
    Video,
    /// <summary>File attachments</summary>
    Files,
    /// <summary>Shared links</summary>
    Links
}

internal sealed record ChatInfoBindings(
    Action CaptureAnchor, Action FocusComposer, Func<long, string, Task> Jump, ObservableValue<string> ThreadStatus);

/// <summary>Owns the conversation profile, shared media tabs and their asynchronous previews</summary>
internal sealed partial class ChatInfoController(
    ChatPageContext app, ChatPageShell shell, ChatPageLibrary catalog, ChatPageViews views,
    ChatDataController Data, ChatSearchController Search, ChatMusicController Music,
    ChatMediaController Attachments, ChatInfoBindings ui) : IDisposable
{
    internal StackPanel Body = null!;
    private TextBlock Title = null!;
    internal GlassCard Card = null!;
    internal ChatProfileBackdrop ProfileBackdrop = null!;
    internal ChatPanelTransition PanelTransition = null!, MediaTransition = null!;
    internal ChatTabs? MediaPill;
    internal long? PeerId;
    internal StackPanel Profile = null!;
    internal Image Avatar = null!;
    internal TextBlock UserName = null!, Progress = null!;
    private ChatTabs Tabs = null!;
    internal SoundCloudUser? User;
    private long Revision;
    private ScrollViewer Scroll = null!;
    internal StackPanel? Library;
    private FrameworkElement? MediaEmpty, MediaMore;
    internal long Generation;
    internal ChatInfoTab? ActiveTab;

    private ChatColumns Columns = null!;
    private Image headerAvatar = null!;

    internal Task RefreshAsync() => ActiveTab is { } tab ? RenderAsync(tab) : Task.CompletedTask;

    internal FrameworkElement Build(ChatColumns columns, Image avatar)
    {
        Columns = columns;
        headerAvatar = avatar;
        // Build reusable controls with the chat workspace, before a header
        // click needs to start the drawer animation.
        Profile = CreateProfile();
        Title = new TextBlock().FontSize(17).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis);
        Body = new StackPanel().Vertical().Spacing(10);
        PanelTransition = new ChatPanelTransition(); PanelTransition.Show(Body);
        var close = TrackButtons.Icon(Icons.View("x-mark", 20), Close, TrackButtons.Text, 36);
        // A drawer is a surface, not a hoverable card. Repainting its full-size
        // glass reflection while the close button leaves the pointer competes
        // with the slide animation, especially at high DPI.
        ProfileBackdrop = new ChatProfileBackdrop(PopupAppearance.Surface) { HoverEnabled = false };
        var scroll = Scroll = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(12, 0, 12, 12).Content(PanelTransition);
        shell.Scrolls[scroll] = new SmoothScroll(scroll) { Enabled = app.Settings().SmoothScrolling };
        scroll.ScrollChanged += () => ProfileBackdrop.ScrollOffset = scroll.VerticalOffset;
        Card = ProfileBackdrop.CornerRadius(24).Padding(0).Margin(0, 0, 0, 16).Child(
            new Border().CornerRadius(24).ClipToBounds().BorderThickness(0).Padding(0).Background(Color.Transparent).Child(
            new DockPanel().LastChildFill().Spacing(0).Children(
            new Grid().Columns("36,*").Rows("52").Spacing(8).Padding(12, 0).Children(close.Column(0).CenterVertical(), Title.Column(1).CenterVertical()).DockTop(),
            scroll)));
        Card.Transitions = [];
        return Card;
    }

    internal void Reset()
    {
        PeerId = null; ++Revision; User = null;
        Avatar.Source = null; UserName.Text = "";
        ClearPreviews();
        ProfileBackdrop.Reset();
        if (Library is { } library) views.CompactRows.RemoveAll(row => library.Children.Contains(row.Root));
        Library = null; ActiveTab = null; MediaPill = null;
        Search.HistoryProgress = null;
        MediaTransition.Reset(); PanelTransition.Reset();
        Body = new StackPanel().Vertical().Spacing(12); PanelTransition.Show(Body);
        Title.Text = "";
    }

    private void ShowPanel(string title, StackPanel? body = null)
    {
        PeerId = null; ++Revision; ClearPreviews();
        ProfileBackdrop.Reset();
        ui.CaptureAnchor();
        // A hidden outgoing body has no transition to show. The drawer already
        // owns the opening slide/fade; keep section transitions for open panels.
        if (!Columns.DetailsOpen && Columns.Reveal <= 0) PanelTransition.Reset();
        ++Generation;
        Search.CancelScan();
        if (Library is { } oldLibrary) views.CompactRows.RemoveAll(row => oldLibrary.Children.Contains(row.Root));
        Library = null;
        MediaPill = null;
        Search.HistoryProgress = null;
        Title.Text = title;
        Body = body ?? new StackPanel().Vertical().Spacing(12);
        PanelTransition.Show(Body);
        shell.Scrolls[Scroll].Stop();
        Scroll.SetScrollOffsets(0, 0);
        Columns.DetailsOpen = true;
    }

    internal void Close()
    {
        PeerId = null;
        ++Revision;
        ClearPreviews();
        ++Generation;
        var open = Columns.DetailsOpen;
        Search.CloseDetails(open);
        if (!open) return;
        ui.CaptureAnchor();
        Columns.DetailsOpen = false;
        if (Data.Recipient != null) ui.FocusComposer();
        else Search.Field.Focus();
    }

    private StackPanel CreateProfile()
    {
        Avatar = Icons.Avatar(96);
        UserName = new TextBlock().FontSize(20).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis).CenterHorizontal();
        Tabs = new ChatTabs(glass: true);
        foreach (var (kind, label) in new[] {
            (ChatInfoTab.Music, UiText.Get("chats.media.music")),
            (ChatInfoTab.Photos, UiText.Get("chats.media.photos")),
            (ChatInfoTab.Video, UiText.Get("chats.media.video")),
            (ChatInfoTab.Files, UiText.Get("chats.media.files")),
            (ChatInfoTab.Links, UiText.Get("chats.media.links")) })
            Tabs.AddTab(label, () => app.Run(() => RenderAsync(kind)));
        MediaTransition = new ChatPanelTransition();
        Progress = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap).IsVisible(false);
        return new StackPanel().Vertical().Spacing(12).Children(
            new StackPanel().Vertical().Spacing(10).Margin(0, 8, 0, 16).Children(
                new Border().Width(96).Height(96).CornerRadius(48).ClipToBounds().Child(Avatar).CenterHorizontal(),
                UserName,
                TrackButtons.Action(new TextBlock().Text(UiText.Get("profile.open")).FontSize(12).Foreground(ChatBubbleRow.ChatAccent),
                    () => { if (User is { } user) app.Run(() => catalog.OpenUser(user)); }, TrackButtons.Text, 30).CenterHorizontal()),
            new GlassCard { HoverEnabled = false, ShadowEnabled = false }.CornerRadius(24).Padding(0).Child(Tabs),
            MediaTransition, Progress);
    }

    internal void Open()
    {
        if (Columns.DetailsOpen && Data.Recipient != null && PeerId == Data.Recipient.Id) return;
        Search.OpenDetails(); ShowPanel(UiText.Get("chats.info.heading"), Profile);
        if (Data.Recipient is not { } peer) return;
        PeerId = peer.Id; User = peer;
        Avatar.Source = headerAvatar.Source; UserName.Text = peer.Username;
        Tabs.Select(0, animate: false); MediaPill = Tabs;
        Library = new StackPanel().Vertical().Spacing(4);
        MediaTransition.Reset();
        Search.HistoryProgress = Progress; Progress.Text = ""; Progress.IsVisible = false;
        // Body identity is intentionally shared across openings. A request
        // revision must reject late artwork/palettes from a previous binding.
        var account = Data.AccountId; var revision = Revision;
        app.Run(async () =>
        {
            var source = await catalog.Artwork.SharedArtworkAsync(peer.AvatarUrl);
            if (source == null || app.Disposed() || account != Data.AccountId || revision != Revision || PeerId != peer.Id) return;
            Avatar.Source = source;
            var palette = await catalog.Palettes.GetValue(source, image => Task.Run(() => PlayerPalette.FromArtwork(image), app.Lifetime));
            if (!app.Disposed() && account == Data.AccountId && revision == Revision && PeerId == peer.Id) ProfileBackdrop.SetPalette(palette);
        });
        app.Run(() => Search.ScanMediaAsync(peer.Id, () => RenderAsync(ChatInfoTab.Music)));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        ClearPreviews();
        Profile.Dispose();
    }
}
