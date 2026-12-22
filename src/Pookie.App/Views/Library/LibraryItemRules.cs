using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Identifies library content and updates membership in a collection.</summary>
internal static class LibraryItemRules
{
    internal static bool IsLibrary(Page value) => value is Page.Library or Page.LibraryTracks || NavigationRoute.IsCollectionPage(value);
    internal static bool IsSystemCollection(LibraryItem? item) => item?.Playlist?.IsSystemMix == true;
    internal static LibraryItem ForUser(SoundCloudUser user) => new("user:" + user.Id, user.Username, UiText.Get("header.profile"), user.AvatarUrl, User: user);

    internal static LibraryPage ChangeMembership(LibraryPage page, LibraryItem item, bool included)
    {
        bool Matches(LibraryItem other) => item.Playlist is { Id: > 0 } playlist
            ? other.Playlist?.Id == playlist.Id : other.Key == item.Key;
        if (!included && !page.Items.Any(Matches)) return page;
        var remaining = page.Items.Where(other => !Matches(other));
        return page with { Items = (included ? remaining.Prepend(item) : remaining).ToArray() };
    }
}
