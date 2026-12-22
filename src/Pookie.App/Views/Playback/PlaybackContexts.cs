using Pookie.App.Playback;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Builds playback contexts and validates their SoundCloud history identifiers.</summary>
internal static class PlaybackContexts
{
    internal static string? HistoryUrn(LibraryItem? item)
    {
        var urn = item?.Playlist is { } playlist ? string.IsNullOrEmpty(playlist.Urn) ? $"soundcloud:playlists:{playlist.Id}" : playlist.Urn :
            item?.User is { Id: > 0 } user ? $"soundcloud:users:{user.Id}" : null;
        return BrowserRequestCommand.IsHistoryContextUrn(urn) ? urn : null;
    }

    internal static PlaybackContext FromCollection(CollectionDetail detail) => new(detail.Item.Key, detail.Item.Title,
        detail.Item.IsAlbum ? UiText.Get("queue.source.album") : UiText.Get("queue.source.playlist"), detail.Tracks.NextHref,
        Kind: detail.Item.IsAlbum ? PlaybackContextKind.Album : PlaybackContextKind.Playlist,
        ResourceUrn: HistoryUrn(detail.Item));
}
