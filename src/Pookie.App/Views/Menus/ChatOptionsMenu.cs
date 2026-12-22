using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Resolves the active contact when a conversation command runs.</summary>
internal static class ChatOptionsMenu
{
    internal static AnimatedContextMenu Attach(Button chatOptions, Func<SoundCloudUser?> current,
        Action<SoundCloudUser> profile, Action settings, Action search, Action media)
    {
        var chatOptionsMenu = PopupAppearance.CreateMenu(MenuPlacement.Below, new Point(0, 6));
        var profileCommand = PopupAppearance.MenuCommand("pookie.chat.profile", UiText.Get("chats.menu.contactProfile"), "user-circle");
        var settingsCommand = PopupAppearance.MenuCommand("pookie.chat.settings", UiText.Get("settings.chats.title"), "gear");
        chatOptions.Commands.Register(profileCommand, () => { if (current() is { } recipient) profile(recipient); }, () => current() is { Id: > 0 });
        chatOptions.Commands.Register(settingsCommand, settings);
        var searchCommand = PopupAppearance.MenuCommand("pookie.chat.find", UiText.Get("chats.menu.search"), "magnifying-glass");
        var mediaCommand = PopupAppearance.MenuCommand("pookie.chat.media", UiText.Get("chats.menu.details"), "paperclip");
        chatOptions.Commands.Register(searchCommand, search);
        chatOptions.Commands.Register(mediaCommand, media);
        chatOptionsMenu.Item(searchCommand).Item(mediaCommand).Item(profileCommand).Item(settingsCommand);
        PopupAppearance.Attach(chatOptions, chatOptionsMenu);
        return chatOptionsMenu;
    }
}
