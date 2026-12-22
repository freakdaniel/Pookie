namespace Pookie.App;

/// <summary>Owns the chat page, composer, search and media overlays for one window.</summary>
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
        Resources = new(() => app.Disposed() || Closing);
        Data = CreateChatData();
        Music = CreateMusic();
        Composer = CreateComposer();
        Search = CreateSearch();
        (Attachments, MediaView, Voice, Viewer) = CreateChatComponents();
        Emoji = CreateEmojiPicker();
        Info = CreateInfo();
        BubbleBindings = CreateBubbleBindings();
        MessageMenu = CreateMessageMenu();
    }

    private ChatComposerController CreateComposer() => new(app, shell, catalog, Data, ThreadStatus, new(
        Voice: () => Voice, Media: () => Attachments, Hosting: () => chatMedia, Klipy: () => klipy,
        MaxHeight: () => Columns.ActualHeight * .4 - 16,
        ResizeStarted: () =>
        {
            if (chatScroll.WasAtBottom || chatScroll.ToBottom || ChatIsAtBottom()) chatScroll.FollowResize();
        },
        ResizeCompleted: () => chatViewport.InvalidateArrange(), EnableOptions: enabled => chatOptions.IsEnabled = enabled,
        RequestBottom: () => RequestChatBottom(),
        RefreshTimeline: RefreshChatTimeline, RenderInbox: RenderChatInbox, RestoreOutbox: RestoreChatOutbox,
        MarkNew: id => chatMessageEntrances.Add(id), OpenGifs: () => Emoji.ToggleAsync(), CloseGifs: () => Emoji.Close(),
        OpenMusicPicker: Music.OpenPickerAsync, OpenMusicUrl: Music.OpenUrlAsync, CloseMessageMenu: () => MessageMenu.Close(),
        MusicCache: Music.Cache, CacheMusic: Music.Remember, ReplyPreview: ChatReplyPreview,
        BindReply: (quote, reply) => BindChatQuote(quote, reply, composer: true),
        JumpToReply: (peer, id) => JumpChatMessageAsync(peer, id, keepDetails: true)));

    private ChatSearchController CreateSearch() => new(app, Data, new(
        Artwork: catalog.Artwork, Items: chatInboxItems, InboxStatus: InboxStatus, ThreadStatus: ThreadStatus,
        FocusComposer: () => Composer.Input.Focus(), RenderInbox: RenderChatInbox, Jump: JumpChatMessageAsync,
        RefreshMedia: () => Info.RefreshAsync()));

    private ChatMusicController CreateMusic() => new(app, Data, audio, catalog, views, new(
        CanAttach: () => Composer.CanAttach(),
        PreparePicker: () => { Composer.CloseAttachMenu(true); Composer.Input.Focus(); },
        InsertLink: url => Composer.InsertMusicLink(url),
        AtBottom: ChatIsAtBottom, RenderInbox: RenderChatInbox));

    private ChatEmojiController CreateEmojiPicker() => new(app, Data, Composer, Voice, Attachments, MediaView, new(
        Bounds: () => Columns.Bounds, CloseMenus: () => { MessageMenu.Close(); shell.Menus.CloseAll(); },
        Klipy: () => klipy));

    private ChatInfoController CreateInfo() => new(app, shell, catalog, views, Data, Search, Music, Attachments, new(
        CaptureAnchor: CaptureChatPanelAnchor, FocusComposer: () => Composer.Input.Focus(),
        Jump: (peer, id) => JumpChatMessageAsync(peer, id), ThreadStatus: ThreadStatus));
}
