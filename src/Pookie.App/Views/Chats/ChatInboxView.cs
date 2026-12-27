using System.Collections.ObjectModel;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal enum ChatDelivery
{
    /// <summary>Awaiting confirmation</summary>
    Sending,
    /// <summary>Delivery confirmed</summary>
    Sent,
    /// <summary>Delivery failed</summary>
    Failed
}
internal readonly record struct InboxContent(string Text, bool Accent = false, IImageSource? Thumbnail = null, string? Glyph = null);
internal readonly record struct InboxPreview(bool Pinned, bool Selected, string Unread, DateTimeOffset? Time,
    bool OwnMessage, ChatDelivery? Delivery, InboxContent Content);

/// <summary>Recyclable conversation rows shared by the inbox and people search</summary>
internal sealed class ChatInboxView(Color accent, Color mutedIcon, Func<ChatConversation, InboxPreview> describe,
    Action<SoundCloudUser> select, Action<long> pinPeer, Action<string?, Action<ImageSource>> loadAvatar)
{
    private readonly Dictionary<Button, ChatConversation> bindings = [];
    internal IReadOnlyDictionary<Button, ChatConversation> Bindings => bindings;
    internal sealed record ChatInboxVisual(TextBlock Time, TextBlock Checks, Image Thumbnail, Border ThumbnailFrame, Image PreviewIcon, TextBlock Preview, Border Unread, TextBlock UnreadText)
    { internal long AvatarPeer; internal string? AvatarUrl, PreviewGlyph; }
    internal System.Runtime.CompilerServices.ConditionalWeakTable<Button, ChatInboxVisual> Visuals { get; } = new();

    internal ItemsControl CreateList(ObservableCollection<ChatConversation> items)
    {
        var list = new ItemsControl { PookieUseViewportWidth = true }
            .Items(Array.Empty<ChatConversation>(), c => c.Id).ItemsLayout(new RowsLayout { ItemHeight = 82 })
            .Background(Color.Transparent).BorderThickness(0).Padding(0).ItemPadding(new Thickness(0, 0, 0, 6));
        list.ItemTemplate = ChatConversationTemplate();
        list.ItemsSource = ItemsView.Create(items, c => c.Recipient.Username, c => c.Id);
        return list;
    }

    internal void Refresh()
    {
        foreach (var (button, conversation) in bindings) Render(button, describe(conversation));
    }

    internal void Select(long peer)
    {
        foreach (var (button, conversation) in bindings)
        {
            var variant = conversation.Recipient.Id == peer ? TrackButtons.Tonal : TrackButtons.Text;
            if (button.StyleName != variant) TrackButtons.SnapNextChange(button);
            TrackButtons.SetVariant(button, variant);
        }
    }

    private void Render(Button button, InboxPreview data)
    {
        if (!Visuals.TryGetValue(button, out var view)) return;
        view.UnreadText.Text = data.Unread;
        view.Unread.IsVisible = data.Unread.Length > 0;
        view.Time.Text = data.Time is { } time ? ChatPresentation.InboxTime(time, DateTimeOffset.Now) : "";
        view.Checks.IsVisible = data.OwnMessage;
        view.Checks.Text = data.Delivery switch { ChatDelivery.Sending => "◷", ChatDelivery.Failed => "!", _ => "✓" };
        view.Checks.Foreground = data.Delivery == ChatDelivery.Failed ? Color.FromRgb(255, 132, 132) : accent;
        var content = data.Content;
        view.Preview.Text = content.Text;
        view.Preview.Foreground = content.Accent ? accent : TextAppearance.Secondary;
        view.Thumbnail.Source = content.Thumbnail;
        view.ThumbnailFrame.IsVisible = content.Thumbnail != null;
        view.PreviewGlyph = content.Glyph;
        view.PreviewIcon.Source = content.Glyph == null ? null : Icons.Source(content.Glyph, view.Preview.Foreground);
        view.PreviewIcon.IsVisible = content.Glyph != null;
    }

    private DelegateTemplate<ChatConversation> ChatConversationTemplate() => new DelegateTemplate<ChatConversation>(context =>
    {
        var avatar = Icons.Avatar(46);
        var name = new TextBlock().FontSize(14).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis);
        var preview = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary).TextTrimming(TextTrimming.CharacterEllipsis);
        var time = new TextBlock().FontSize(11).Foreground(TextAppearance.Secondary).Right();
        var checks = new TextBlock().FontSize(12).Foreground(accent).Text("✓");
        var thumbnail = new Image().Width(28).Height(28).StretchMode(Stretch.UniformToFill);
        var previewIcon = new Image { VectorCacheMode = ImageVectorCacheMode.Direct }.Width(14).Height(14).Margin(0, 0, 5, 0).CenterVertical().IsVisible(false);
        var thumbnailFrame = new Border().Width(28).Height(28).Margin(0, 0, 7, 0).CornerRadius(5).ClipToBounds().Child(thumbnail).IsVisible(false);
        var unreadText = new TextBlock().FontSize(11).Foreground(Color.White).Center();
        var unread = new Border().MinWidth(20).Height(20).Padding(5, 0).CornerRadius(10).Background(Color.FromRgb(59, 134, 192)).CenterVertical().Child(unreadText);
        Button button = null!;
        button = TrackButtons.Action(new Grid().Columns("46,*").Rows("Auto").Spacing(12).Children(
            new Border().Width(46).Height(46).CenterVertical().CornerRadius(23).ClipToBounds().Child(avatar).Column(0),
            new Grid().Columns("*").Rows("Auto,28").Spacing(5).Column(1).CenterVertical().Children(
                new Grid().Columns("*,Auto,Auto").Rows("Auto").Spacing(5).Row(0).Children(name.Column(0), checks.Column(1), time.Column(2)),
                new Grid().Columns("*,Auto").Rows("28").Spacing(7).Row(1).Children(
                    new Grid().Columns("Auto,Auto,*").Rows("28").Children(thumbnailFrame.Column(0), previewIcon.Column(1), preview.Column(2).CenterVertical()).Column(0), unread.Column(1)))),
            () => { if (bindings.TryGetValue(button!, out var conversation)) select(conversation.Recipient); }, TrackButtons.Text, 76).Padding(10, 0).CornerRadius(18);
        ((FrameworkElement)button.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
        var pin = new Command("chat.pin", UiText.Get("chats.actions.togglePin"));
        button.Commands.Register(pin, () =>
        {
            if (bindings.TryGetValue(button, out var dialog)) pinPeer(dialog.Recipient.Id);
        });
        PopupAppearance.Attach(button, PopupAppearance.CreateMenu().Item(pin));
        context.Register("button", button); context.Register("avatar", avatar); context.Register("name", name); context.Register("preview", preview); context.Register("unread", unread);
        Visuals.Add(button, new(time, checks, thumbnail, thumbnailFrame, previewIcon, preview, unread, unreadText));
        return button;
    }, (_, conversation, _, context) =>
    {
        var button = context.Get<Button>("button"); bindings[button] = conversation;
        var data = describe(conversation);
        context.Get<TextBlock>("name").Text = (data.Pinned ? "• " : "") + conversation.Recipient.Username;
        Render(button, data);
        TrackButtons.SetVariant(button, data.Selected ? TrackButtons.Tonal : TrackButtons.Text);
        var avatar = context.Get<Image>("avatar");
        var visual = Visuals.GetValue(button, _ => throw new InvalidOperationException());
        if (visual.AvatarPeer == conversation.Recipient.Id && visual.AvatarUrl == conversation.Recipient.AvatarUrl && avatar.Source != null) return;
        visual.AvatarPeer = conversation.Recipient.Id; visual.AvatarUrl = conversation.Recipient.AvatarUrl;
        avatar.Source = Icons.Source("user", mutedIcon);
        loadAvatar(conversation.Recipient.AvatarUrl, source =>
        {
            // The same element can be rebound while an older avatar is still loading.
            if (bindings.GetValueOrDefault(button)?.Id == conversation.Id &&
                visual.AvatarUrl == conversation.Recipient.AvatarUrl) avatar.Source = source;
        });
    }, (_, _, _, context) => { var button = context.Get<Button>("button"); bindings.Remove(button);  });
}
