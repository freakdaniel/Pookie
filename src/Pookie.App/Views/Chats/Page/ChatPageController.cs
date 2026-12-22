using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.Localization;
using Pookie.SoundCloud;
using System.Collections.ObjectModel;

namespace Pookie.App;

/// <summary>Composes the chat workspace and owns its window-scoped controllers.</summary>
internal sealed partial class ChatPageController : IDisposable
{
    private readonly ChatPageContext app;
    private readonly ChatPageShell shell;
    private readonly ChatPagePlayback audio;
    private readonly ChatPageLibrary catalog;
    private readonly ChatPageViews views;

    internal readonly ChatComposerController Composer;
    internal readonly ChatSearchController Search;
    internal readonly ChatMusicController Music;
    internal readonly ChatEmojiController Emoji;
    internal readonly ChatInfoController Info;

    internal readonly ChatMessageList Messages = new();
    internal readonly ChatInboxController Inbox;
    internal readonly ChatThreadController Thread;
    internal readonly ChatScrollCoordinator Scroll;
    internal readonly ChatIdentityController Identity;
    internal readonly ChatSelectionController Selection;
    internal readonly ChatQuoteController Quotes;
    internal readonly ChatOverlayController Overlays;
    internal readonly ChatTransferController Transfers;
    internal readonly ChatPreferencesController Preferences;
    internal readonly ChatSessionController Session;

    internal ChatPageController(ChatPageContext app,
        ChatPageShell shell,
        ChatPagePlayback audio,
        ChatPageLibrary catalog,
        ChatPageViews views)
    {
        this.app = app;
        this.shell = shell;
        this.audio = audio;
        this.catalog = catalog;
        this.views = views;
        // The lifetime and rendering callbacks run after all controllers are attached.
        Resources = new(() => app.Disposed() || Session!.Closing);
        Data = CreateChatData();
        Music = CreateMusic();
        Composer = CreateComposer();
        var conversations = new ObservableCollection<ChatConversation>();
        Search = CreateSearch(conversations);
        (Attachments, MediaView, Voice, Viewer) = CreateChatComponents();
        Inbox = new(app, shell, catalog, Data, Music, Composer, Search, Attachments, conversations);
        Identity = new(app, shell, catalog, Data);
        Quotes = new(app, Data, Attachments);
        Emoji = CreateEmojiPicker();
        Info = CreateInfo();
        Selection = new(shell, Data, Attachments, Messages);
        Scroll = new(app, shell, Data, Messages, Inbox, Composer, Search, Attachments, () => Columns, () => Thread!.Refresh());
        Thread = new(app, Data, Inbox, Messages, Scroll, Composer, Info, Search, Attachments, ThreadStatus);
        Transfers = new(app, shell, Data, Messages, Inbox, Emoji, Attachments, () => Columns, ThreadStatus);
        BubbleBindings = CreateBubbleBindings();
        Overlays = new(app, shell, audio, Data, Messages, BubbleBindings, Composer, Emoji, Music, Search, Info, Selection, Viewer, () => Columns);
        Preferences = new(app, shell, Data, Messages, Thread, Scroll, Composer, Quotes, Music, Emoji, Attachments, MediaView,
            () => chatMedia, () => Session!.CancelReads());
        Session = new(app, shell, Data, Messages, Inbox, Thread, Scroll, Identity, Quotes, Composer, Overlays, Emoji,
            Preferences, Resources, Attachments, MediaView, Voice, () => Columns, InboxStatus, ThreadStatus);
    }

    internal readonly ObservableValue<string> InboxStatus = new(""), ThreadStatus = new("");
    internal ChatColumns Columns = null!;
    internal ChatMediaHosting chatMedia = new();
    internal KlipyClient klipy = new();
    internal readonly ChatBubbleBindings BubbleBindings;
    internal readonly ChatDataController Data;

    internal FrameworkElement Build()
    {
        var inbox = Inbox.Build();
        var historyArea = Messages.Build(BubbleBindings, () => Columns.ScrollGutter, Scroll, Search, Composer);
        Composer.Build();
        Identity.Build(Info, Search, () => { Composer.SaveDraft(); Columns.Selected = false; });
        FrameworkElement ReadingChrome(FrameworkElement content) => new ChatMessageColumn(content, () => Columns.ScrollGutter).Initialize()
            .Bind(UIElement.IsVisibleProperty, content, UIElement.IsVisibleProperty);
        var threadStatus = new TextBlock().BindText(ThreadStatus).BindIsVisible(ThreadStatus, value => value.Length > 0)
            .FontSize(12).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap);
        var thread = new DockPanel().LastChildFill().Spacing(12).Children(
            ReadingChrome(Identity.Card).DockTop(),
            ReadingChrome(threadStatus).DockTop(),
            ReadingChrome(Selection.Build()).DockTop(), ReadingChrome(Composer.Card).DockBottom(), historyArea);
        var search = new ChatStage(Search.BuildThreadPopup(Identity.Identity), rightInset: () => Columns.ScrollGutter).Initialize();
        var threadSurface = new ChatStage(new Grid().Columns("*").Rows("*").Children(thread, search),
            centerReadingColumn: false).Initialize();
        var inboxCard = new GlassCard(PopupAppearance.AppBackground).Background(PopupAppearance.Surface)
            .CornerRadius(24).Padding(12).Margin(0, 0, 0, 16).Child(inbox);
        Columns = new ChatColumns(inboxCard, threadSurface, compact => Identity.Back.IsVisible = compact).Initialize();
        Columns.GeometryChanged = Messages.Viewport.InvalidateArrange;
        Columns.SetDetails(Info.Build(Columns, Identity.Avatar));
        Columns.CloseDetails = Info.Close;
        Columns.OverlayHeader = Identity.Card;
        Columns.SizeChanged += _ => Composer.Layout.InvalidateMeasure();
        Session.Attach();
        Composer.Refresh();
        return Columns;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Session.Detach();
        Resources.CancelStarts(renew: false);
        Overlays.Menu.Close(true);
        Emoji.Dispose();
        Composer.SaveDraft();
        Voice.CleanupFiles();
        Scroll.Remember();
        Data.RetireHistory();
        Search.Dispose();
        Session.CancelReads();
        Viewer.Dispose();
        Info.Dispose();
        Scroll.Dispose();
        Voice.Dispose();
        Composer.Dispose();
        foreach (var row in Messages.Rows) row.Clear();
        Data.Polling.Dispose();
        Data.CancelAccount();
        Inbox.Dispose();
        Messages.Loading.Dispose();
        Attachments.Clear(clearSummaries: true);
        Preferences.ClearVisualCache();
        chatMedia.Dispose();
        klipy.Dispose();
    }
}
