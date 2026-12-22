using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed record ChatComposerBindings(
    Func<ChatVoiceController> Voice, Func<ChatMediaController> Media,
    Func<ChatMediaHosting> Hosting, Func<KlipyClient> Klipy,
    Func<double> MaxHeight, Action ResizeStarted, Action ResizeCompleted, Action<bool> EnableOptions,
    Action RequestBottom,
    Action RefreshTimeline, Action RenderInbox, Action RestoreOutbox, Action<string> MarkNew,
    Func<Task> OpenGifs, Action CloseGifs, Func<Task> OpenMusicPicker, Func<string, Task> OpenMusicUrl, Action CloseMessageMenu,
    IReadOnlyDictionary<string, LibraryItem> MusicCache, Action<string, LibraryItem> CacheMusic,
    Func<ChatMessage, long, string> ReplyPreview, Action<ChatQuoteView, ChatReplyReference> BindReply,
    Func<long, string, Task> JumpToReply);

/// <summary>Owns message editing, attachments and delivery for the selected conversation.</summary>
internal sealed partial class ChatComposerController : IDisposable
{
    private readonly ChatPageContext app;
    private readonly ChatPageShell shell;
    private readonly ChatPageLibrary catalog;
    private readonly ChatDataController Data;
    private readonly ChatComposerBindings ui;
    private readonly ObservableValue<string> ThreadStatus;
    private ChatVoiceController Voice => ui.Voice();
    private ChatMediaController Attachments => ui.Media();

    internal MultiLineTextBox Input = null!;
    internal ChatComposerLayout Layout = null!;
    internal GlassCard Card = null!;
    internal Button SendButton = null!, AttachButton = null!, EmojiButton = null!;
    private readonly ChatComposerGlyph SendGlyph = new();
    private TextBlock AttachmentLabel = null!;
    internal Image AttachmentPreview = null!;
    internal Grid AttachmentStrip = null!;
    internal ChatEmojiEditor? EmojiEditor;
    internal bool Sending { get; private set; }
    private bool renderingDraft;
    private DispatcherTimer draftTimer = null!;

    internal ChatComposerController(ChatPageContext app, ChatPageShell shell, ChatPageLibrary catalog,
        ChatDataController data, ObservableValue<string> status, ChatComposerBindings ui)
    {
        this.app = app;
        this.shell = shell;
        this.catalog = catalog;
        Data = data;
        ThreadStatus = status;
        this.ui = ui;
    }

    internal void Build()
    {
        Input = new MultiLineTextBox().Placeholder(UiText.Get("share.tabs.message")).Wrap(true).MaxLength(ChatRequest.MaxBodyLength).Background(Color.Transparent).BorderThickness(0).Padding(10, 4, 8, 4).FontSize(14);
        Input.OnTextChanged(text =>
        {
            if (renderingDraft) return;
            if (Data.Recipient != null) Data.Inbox.SetDraft(Data.Recipient.Id, text);
            draftTimer.Stop(); if (app.Settings().ChatSaveDrafts) draftTimer.Start(); Refresh();
        });
        Input.OnKeyDown(e =>
        {
            if (ChatComposerPolicy.ShouldSend(e.Key, e.Modifiers, app.Settings().ChatSendOnEnter))
            { e.Handled = true; app.Run(SendAsync); }
            if (e.Key == Key.Escape) { e.Handled = true; app.Window().FocusManager.ClearFocus(); }
        });
        InitializeChatMusicEditor();
        EmojiEditor = new(Input);
        AttachButton = TrackButtons.Icon(Icons.View("paperclip", 22), () => app.Run(() => PickChatFilesAsync()), TrackButtons.Text, 40);
        EmojiButton = TrackButtons.Icon(Icons.View("smiley", 23), () => app.Run(ui.OpenGifs), TrackButtons.Text, 40);
        SendButton = TrackButtons.Icon(Icons.View("paper-plane-tilt", 21, TrackButtons.OnPrimary), () => app.Run(Voice.ActivateSendAsync), TrackButtons.Filled, 40).Hint(UiText.Get("chats.send.ctrlEnter"));
        SendButton.Content = SendGlyph;
        AttachmentLabel = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary).TextTrimming(TextTrimming.CharacterEllipsis);
        var clearAttachments = TrackButtons.Icon(Icons.View("x", 16), ClearAttachments, TrackButtons.Text, 28);
        AttachmentPreview = new Image().Width(44).Height(44).StretchMode(Stretch.UniformToFill);
        var attached = new Grid().Columns("44,*,28").Rows("44").Spacing(10).Children(
            new Border().CornerRadius(8).ClipToBounds().Background(Color.FromArgb(18, 255, 255, 255)).Child(AttachmentPreview).Column(0),
            AttachmentLabel.Column(1).CenterVertical(), clearAttachments.Column(2).CenterVertical());
        attached.IsVisible = false;
        AttachmentStrip = attached;
        Layout = new(Input, attached, AttachButton, EmojiButton, SendButton, Voice.CreateView(), BuildReply(),
            ui.MaxHeight, () => Card.Background);
        Surface = new(Layout)
        {
            // Completion follows the animation clock. Summed physical rounding at
            // fractional DPI can leave the final height more than one DIP from the
            // logical row height; comparing that geometry never hid the old reply.
            ResizeCompleted = () => { Layout.CompleteReplyTransition(); ui.ResizeCompleted(); },
            ResizeStarted = ui.ResizeStarted
        };
        Card = new GlassCard().Background(PopupAppearance.Surface).CornerRadius(24).Padding(4).Margin(0, 0, 0, 16).MaxWidth(ChatColumns.ReadingWidth).CenterHorizontal().Child(Surface);
        Input.GotFocus += RefreshSurface;
        Input.LostFocus += RefreshSurface;
        draftTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(700));
        draftTimer.Tick += () => { draftTimer.Stop(); SaveDraft(); };
    }

    internal void Refresh()
    {
        var available = !app.Demo && app.User() != null && app.Api.Session != null && Data.Recipient != null && !Sending;
        var pending = Data.Recipient != null && Data.Pending.ContainsKey(Data.Recipient.Id);
        Voice.SetAvailable(available && !pending);
        Card.IsVisible = Data.Recipient != null;
        ui.EnableOptions(Data.Recipient != null);
        var recording = Voice.Recording;
        var empty = Input.Text.Trim().Length == 0 && AttachmentDraft.Files.Length == 0 && AttachmentDraft.Gif == null && Voice.Draft == null;
        Input.IsEnabled = available && !pending && !recording && !Voice.Busy;
        AttachButton.IsEnabled = EmojiButton.IsEnabled = available && !pending && !Importing && !recording && !Voice.Busy;
        if (!EmojiButton.IsVisible) { EmojiButton.IsVisible = true; Layout.InvalidateMeasure(); }
        SendButton.Hint(app.Settings().ChatSendOnEnter ? UiText.Get("chats.send.enter") : UiText.Get("chats.send.ctrlEnter"));
        if (recording) SendButton.Hint(UiText.Get("chats.voice.finish"));
        else if (empty) SendButton.Hint(UiText.Get("chats.voice.recordHint"));
        if (!Voice.Busy || recording) SendGlyph.Show(recording ? "check" : empty ? "microphone" : "paper-plane-tilt");
        SendButton.IsEnabled = available && !pending && !Importing && !(Data.ThreadBusy && Data.Messages.Count == 0) &&
            Input.Text.Length <= ChatRequest.MaxBodyLength && !Voice.Busy;
        RefreshSurface();
        RefreshChatMusicComposer();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Input.GotFocus -= RefreshSurface;
        Input.LostFocus -= RefreshSurface;
        EmojiEditor?.Dispose();
        draftTimer.Dispose();
        MusicRecognizeTimer.Dispose();
        MusicEditor?.Dispose();
        AttachInteraction.Dispose();
        AttachmentDraft.Dispose();
    }
}
