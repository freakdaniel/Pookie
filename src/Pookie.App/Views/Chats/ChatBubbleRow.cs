using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Animation;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Renders and recycles one message, including delivery, replies, media and reactions.</summary>
internal sealed class ChatBubbleRow : IDisposable
{
    internal static readonly Color ChatAccent = Color.FromRgb(128, 196, 249);
    internal static readonly Color ChatOutgoingColor = Color.FromRgb(37, 75, 108);
    internal static readonly Color ChatIncomingColor = Color.FromRgb(41, 41, 46);

    internal Border Root { get; }
    internal readonly Border Bubble;
    internal readonly GlassCard DateBadge;
    private readonly TextBlock date = new TextBlock().FontSize(12).SemiBold();
    internal readonly ChatMessageMotion Motion = new();
    internal ChatMessage? Message;
    internal string? ItemKey;
    internal readonly ChatBubbleContent Content;
    internal readonly Border Footer;
    internal readonly ChatMessageText Body = new() { FontSize = 14, FontWeight = FontWeight.Normal, TextWrapping = TextWrapping.Wrap };
    internal readonly TextBlock Time = new TextBlock().Bottom().FontSize(10).Foreground(Color.FromRgb(171, 189, 204));
    internal readonly TextBlock Checks = new TextBlock().Text("✓").FontSize(11).Foreground(ChatAccent);
    internal readonly LoadingSpinner Spinner = new LoadingSpinner().Width(12).Height(12).IsActive(false);
    internal readonly Button Error;
    internal readonly Button Open;
    private readonly Grid deliveryIcon;
    private readonly Button quote;
    private readonly ChatMessageFrame frame;
    internal readonly ChatQuoteView Quote = new(ChatAccent);
    internal readonly ChatReactionStrip Reactions;
    internal readonly StackPanel Attachments = new StackPanel().Vertical().Spacing(8);
    internal Image MusicBackdrop = null!;
    private Border? musicContent;
    internal CancellationTokenSource? Load;
    internal bool MediaLoading, MediaResolved, FollowMediaResize;
    internal string? MediaKey;
    internal int MediaGeneration;
    internal bool Bound;
    private readonly ChatRowCommands commands;
    private readonly ChatBubbleBindings bindings;
    private readonly ChatBubbleData data;
    private readonly ChatMessageActions actions;
    private readonly AnimationClock highlight = new(TimeSpan.FromMilliseconds(900), Easing.Linear);
    private readonly TextBlock openLabel = new TextBlock().Text("↓").FontSize(20);
    internal ChatBubbleRow(ChatBubbleBindings bindings)
    {
        this.bindings = bindings;
        data = bindings.Data;
        actions = bindings.Actions;
        Reactions = new(emoji => { if (Message is { } message) actions.React(message, emoji); });
        Body.CopyText = actions.Copy;
        Body.SelectionClick = () =>
        {
            if (data.Selected.Count == 0 || Message == null) return false;
            actions.Select(Message);
            return true;
        };
        Body.OpenMusic = bindings.OpenMusic;
        Error = TrackButtons.Action(new TextBlock().Text("!").FontSize(12).Bold().Foreground(Color.FromRgb(255, 132, 132)),
            actions.Retry, TrackButtons.Text, 20).Padding(4, 0).IsVisible(false);
        Open = TrackButtons.Action(openLabel, () => bindings.OpenMedia(this), TrackButtons.Tonal, 34).CenterHorizontal();
        deliveryIcon = new Grid().Columns("*").Rows("*").Width(14).Height(14)
            .Children(Spinner.Center(), Checks.CenterHorizontal().Bottom().Margin(0, 0, 0, 1), Error.Width(14).Height(14).Padding(0).Center());
        var footer = new StackPanel().Horizontal().Spacing(2).Right().Children(Time, deliveryIcon);
        Footer = new Border().BorderThickness(0).Child(footer).IsHitTestVisible(false);
        Content = new ChatBubbleContent(Attachments, Body, Open, Footer, Reactions).Initialize();
        Reactions.Changing = () => { bindings.CaptureAnchor(); Content.AnimateMediaChange(); };
        Content.ResizeTick = () => { if (Bound && FollowMediaResize) bindings.FollowResize(); };
        Bubble = new Border().BorderThickness(0).CornerRadius(18).Padding(10, 6).Child(Content).MaxWidth(520).Left();
        Footer.Transitions = [Transition.Create(UIElement.OpacityProperty, 140)];
        Bubble.MouseEnter += _ => RefreshMediaFooter();
        Bubble.MouseLeave += _ => RefreshMediaFooter();
        DateBadge = new GlassCard { HoverEnabled = false, ShadowEnabled = false }.Background(Color.FromArgb(222, 48, 51, 56)).CornerRadius(14).Padding(12, 5)
            .Margin(0, 8, 0, 12).Child(date).CenterHorizontal();
        quote = TrackButtons.Action(Quote, () =>
        {
            if (ReplyReference() is { } reply) bindings.Jump(reply);
        }, TrackButtons.Text, 42).Padding(0).CornerRadius(4).MaxWidth(520).IsVisible(false);
        ((FrameworkElement)quote.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
        frame = new ChatMessageFrame(quote, Bubble).Initialize();
        Motion.Content = new StackPanel().Vertical().Children(DateBadge, frame);
        Root = new Border().Background(Color.Transparent).Padding(0).Child(Motion);
        commands = new ChatRowCommands(this, bindings);
    }

    internal void Bind(ChatMessage message)
    {
        // Delivery updates can reuse media already bound to this message.
        if (Message?.SenderId == message.SenderId && Message.ClientContent == message.ClientContent &&
            (Message.Body == message.Body || Message.Id == message.Id && actions.Outgoing(message)?.HasMedia == true))
        {
            Bound = true;
            Message = message;
            Time.Text = ChatPresentation.Time(message.SentAt);
            RefreshMessageState();
            return;
        }

        Clear();
        Message = message;
        Bound = true;
        var own = message.SenderId == data.CurrentUser();
        Bubble.HorizontalAlignment = HorizontalAlignment.Stretch;
        Bubble.Background = own ? ChatOutgoingColor : ChatIncomingColor;
        Time.Text = ChatPresentation.Time(message.SentAt);
        Time.Foreground = own ? Color.FromRgb(174, 199, 219) : TextAppearance.Secondary;
        var local = actions.Outgoing(message);
        var media = ChatMediaReference.Parse(message.Body) != null || local?.HasMedia == true;
        var projection = data.Project(message);
        Body.IsVisible = !media && projection.Text.Length > 0;
        Body.Text = media ? "" : projection.Text;
        Open.IsVisible = false;
        openLabel.Text = "↓";
        openLabel.FontSize = 20;
        if (ChatEnvelopeHosting.IsReference(message.Body) && projection.EventId == null)
        {
            openLabel.Text = UiText.Get("chats.message.load");
            openLabel.FontSize = 12;
            Open.IsVisible = true;
        }
        else if (media) bindings.BindMedia(this);
        else bindings.BindMusic(this);
        RefreshMessageState();
        if (data.TakeEntrance(message.Id)) Motion.Reveal();
    }

    private void RefreshMessageState()
    {
        RefreshDate();
        RefreshDelivery();
        RefreshExtensions();
        commands.Refresh();
    }

    private Color SelectionColor => data.Selected.Contains(Message?.Id ?? "")
        ? Color.FromArgb(35, 128, 196, 249) : Color.Transparent;

    internal void Highlight()
    {
        highlight.Stop();
        highlight.TickCallback = t =>
        {
            if (Bound) Root.Background = Color.FromArgb((byte)(75 * (1 - t)), 128, 196, 249);
        };
        highlight.CompletedCallback = () => Root.Background = SelectionColor;
        highlight.Start();
    }

    private ChatReplyReference? ReplyReference() => Message == null ? null : data.Reply(Message);

    internal void RefreshExtensions()
    {
        if (Message == null) return;
        RefreshQuote();
        var own = Message.SenderId == data.Account();
        frame.HorizontalAlignment = own ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Reactions.Set(Message.Id, data.Chips(Message.Id), data.Avatar, Bound && bindings.Window().IsActive);
        var (previous, next) = data.Group(Message);
        Root.Margin = new Thickness(0, previous ? 2 : 8, 0, 0);
        var corners = own
            ? new CornerRadius(18, previous ? 6 : 18, next ? 6 : 18, 18)
            : new CornerRadius(previous ? 6 : 18, 18, 18, next ? 6 : 18);
        frame.SetAppearance(own ? ChatOutgoingColor : ChatIncomingColor, corners);
        Bubble.NonUniformCornerRadius = quote.IsVisible
            ? new CornerRadius(0, 0, corners.BottomRight, corners.BottomLeft) : corners;
        Root.Background = SelectionColor;
    }

    internal void RefreshQuote()
    {
        var reply = ReplyReference();
        quote.IsVisible = reply != null;
        if (reply != null) bindings.BindQuote(Quote, reply);
    }

    internal void RefreshDate()
    {
        if (Message == null) return;
        date.Text = ChatPresentation.Day(Message.SentAt);
        DateBadge.IsVisible = data.StartsDay(Message);
    }

    internal void RefreshDelivery()
    {
        var own = Message?.SenderId == data.CurrentUser();
        deliveryIcon.IsVisible = own;
        var outgoing = actions.Outgoing(Message);
        var state = outgoing?.State ?? ChatDelivery.Sent;
        Spinner.IsVisible = Spinner.IsActive = own && state == ChatDelivery.Sending;
        Checks.IsVisible = own && state == ChatDelivery.Sent;
        Error.IsVisible = own && state == ChatDelivery.Failed;
        Error.Hint(outgoing?.Error ?? UiText.Get("chats.send.retry"));
        Footer.IsHitTestVisible = Error.IsVisible;
        RefreshMediaFooter();
    }

    internal void SetPhotoLayout(Size? size, bool video = false)
    {
        Content.SetPhoto(size, video);
        Bubble.Padding = new Thickness(0);
        Bubble.ClipToBounds = true;
        Bubble.Background = Color.Transparent;
        Content.CaptionBackground = Content.PhotoOnly ? Color.Transparent : Message?.SenderId == data.CurrentUser() ? ChatOutgoingColor : ChatIncomingColor;
        Footer.Padding = Content.PhotoOnly ? new Thickness(6, 2) : new Thickness(0);
        Footer.CornerRadius = 10;
        Footer.Background = Content.PhotoOnly ? Color.FromArgb(155, 0, 0, 0) : Color.Transparent;
        Time.Foreground = Content.PhotoOnly ? Color.FromArgb(235, 255, 255, 255) : Message?.SenderId == data.CurrentUser() ? Color.FromRgb(174, 199, 219) : TextAppearance.Secondary;
        RefreshMediaFooter();
    }

    internal void SetMusicLayout(bool compact = false)
    {
        Bubble.Child = null;
        MusicBackdrop = new Image().StretchMode(compact ? Stretch.Fill : Stretch.UniformToFill).IsHitTestVisible(false);
        MusicBackdrop.Opacity = 0;
        MusicBackdrop.Transitions = [Transition.Create(UIElement.OpacityProperty, 260)];
        var hasCaption = Body.IsVisible;
        musicContent = new Border().Padding(12).Child(Content);
        Bubble.Child = new ChatMusicSurface(musicContent, MusicBackdrop, Content).Initialize();
        Bubble.Background = PopupAppearance.Raised;
        Bubble.Padding = new Thickness(0);
        Bubble.ClipToBounds = true;
        Bubble.MaxWidth = compact ? 484 : 584;
        Time.Foreground = hasCaption && Message?.SenderId == data.CurrentUser() ? Color.FromRgb(174, 199, 219) : TextAppearance.Secondary;
        Content.CaptionBackground = hasCaption ? Message?.SenderId == data.CurrentUser() ? ChatOutgoingColor : ChatIncomingColor : Color.Transparent;
        Content.SetMusic();
    }

    internal void SetCompactMusicLayout()
    {
        SetMusicLayout(compact: true);
    }

    internal void ShowMusicBackdrop(ImageSource? source)
    { if (source == null) return; MusicBackdrop.Source = source; MusicBackdrop.Opacity = 1; }
    internal void RefreshMediaFooter()
    {
        Footer.IsVisible = !MediaLoading || Spinner.IsVisible || Error.IsVisible;
        Footer.Opacity = 1;
    }

    internal void ResetMediaLayout()
    {
        if (musicContent != null)
        {
            musicContent.Child = null;
        Bubble.Child = null;
        Bubble.Child = Content;
        musicContent = null;
            MusicBackdrop.Source = null;
        }
        Content.Reset();
        MediaLoading = false;
        Footer.IsVisible = true;
        Bubble.MaxWidth = 520;
        Bubble.Padding = new Thickness(10, 6);
        Bubble.ClipToBounds = false;
        Bubble.Background = Message?.SenderId == data.CurrentUser() ? ChatOutgoingColor : ChatIncomingColor;
        Footer.Background = Color.Transparent;
        Footer.Padding = new Thickness(0);
        Footer.Opacity = 1;
    }

    internal void Clear()
    {
        Quote.BeginBinding();
        Quote.Set("", "", null);
        quote.IsVisible = false;
        highlight.Stop();
        Bound = false;
        DateBadge.Opacity = 1;
        Content.StopResize();
        Reactions.Reset();
        ItemKey = null;
        MediaKey = null;
        MediaResolved = FollowMediaResize = false;
        ++MediaGeneration;
        Load?.Cancel();
        Load?.Dispose();
        Load = null;
        Motion.Finish();
        Spinner.IsActive = false;
        bindings.StopAnimations(Attachments);
        Attachments.Clear();
        Attachments.IsVisible = false;
        Message = null;
        Body.Text = "";
        Open.IsEnabled = true;
        ResetMediaLayout();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Clear();
        commands.Dispose();
    }
}
