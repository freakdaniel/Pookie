using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Binds the active contact and its actions to the conversation header.</summary>
internal sealed class ChatIdentityController(ChatPageContext app, ChatPageShell shell,
    ChatPageLibrary catalog, ChatDataController Data)
{
    internal TextBlock Name = null!;
    internal Image Avatar = null!;
    internal Button Back = null!;
    internal GlassCard Card = null!;
    internal FrameworkElement Identity = null!;
    internal Button Options = null!;
    internal AnimatedContextMenu OptionsMenu = null!;
    private long avatarGeneration;

    internal void Build(ChatInfoController Info, ChatSearchController Search, Action back)
    {
        Name = new TextBlock().Text(UiText.Get("chats.messages.heading")).FontSize(16).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis);
        Back = TrackButtons.Icon(Icons.View("arrow-left", 20), back, TrackButtons.Text, 36).IsVisible(false);
        // The vector placeholder has its own shared raster. A second,
        // per-Image surface can oscillate between the window and glass scales.
        Avatar = Icons.Avatar(38);
        Avatar.Source = Icons.Source("user", TextAppearance.MutedIcon);
        var identity = TrackButtons.Action(new Grid().Columns("38,*").Rows("*").Spacing(10).Children(
            new Border().Width(38).Height(38).CornerRadius(19).ClipToBounds().Child(Avatar).Column(0).CenterVertical(),
            Name.Column(1).Left().CenterVertical()), Info.Open, TrackButtons.Text, 46).Padding(0);
        ((FrameworkElement)identity.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
        ((MaterialTrackButton)identity).SuppressStateLayer();
        var find = TrackButtons.Icon(Icons.View("magnifying-glass", 21, TextAppearance.MutedIcon), Search.OpenThread, TrackButtons.Text, 36);
        shell.Shortcut(find, ShortcutAction.Find, UiText.Get("chats.menu.search"));
        Identity = new Grid().Columns("Auto,*,36,36").Rows("*").Spacing(8).Children(Back.Column(0).CenterVertical(), identity.Column(1).CenterVertical(), find.Column(2).CenterVertical());
        Card = new GlassCard { HoverEnabled = false }.Background(PopupAppearance.Surface).Height(48).CornerRadius(24).Padding(4, 0).MaxWidth(ChatColumns.ReadingWidth).CenterHorizontal().Child(new ChatMessageColumn(Identity).Initialize());
        Options = TrackButtons.Icon(Icons.View("dots-three", 24, TextAppearance.MutedIcon), () => OptionsMenu.Show(Options), TrackButtons.Text, 36)
            .CornerRadius(18).Hint(UiText.Get("chats.conversation.actions"));
        ((Grid)Identity).Add(Options.Column(3).CenterVertical());
        OptionsMenu = ChatOptionsMenu.Attach(Options, () => Data.Recipient, user => app.Run(() => catalog.OpenUser(user)),
            () => app.Run(() => shell.ShowSettings(SettingsSection.Chats)), Search.OpenThread, Info.Open);
    }

    internal void ResetAvatar()
    {
        ++avatarGeneration;
        if (Avatar != null) Avatar.Source = Icons.Source("user", TextAppearance.MutedIcon);
    }

    internal void SetRecipient(SoundCloudUser recipient, bool changed)
    {
        Name.Text = recipient.Username;
        if (changed) app.Run(() => UpdateAvatarAsync(recipient));
    }

    private async Task UpdateAvatarAsync(SoundCloudUser peer)
    {
        var generation = ++avatarGeneration; var revision = Data.Revision;
        Avatar.Source = Icons.Source("user", TextAppearance.MutedIcon);
        var avatar = await catalog.Artwork.SharedArtworkAsync(peer.AvatarUrl);
        if (!app.Disposed() && Data.Revision == revision && generation == avatarGeneration && Data.Recipient?.Id == peer.Id)
            Avatar.Source = avatar is null ? Icons.Source("user", TextAppearance.MutedIcon) : avatar;
    }
}
