using Pookie.Localization;

namespace Pookie.SoundCloud;

/// <summary>Display entry for a track, playlist or account</summary>
/// <param name="Key">Stable identity used to reconcile displayed entries</param>
/// <param name="Title">Display title</param>
/// <param name="Subtitle">Secondary label, possibly containing localized counts</param>
/// <param name="ArtworkUrl">Optional cover image URL</param>
/// <param name="Track">Associated track metadata</param>
/// <param name="Playlist">Associated playlist metadata</param>
/// <param name="User">Associated profile when available</param>
public sealed record LibraryItem(string Key, string Title, string Subtitle, string? ArtworkUrl,
    SoundCloudTrack? Track = null, SoundCloudPlaylist? Playlist = null, SoundCloudUser? User = null)
{
    /// <summary>Refreshes any generated title for the current language</summary>
    public string Title { get => UiText.Refresh(field); init; } = Title;
    /// <summary>Refreshes localized counts and artist fallbacks for the current language</summary>
    public string Subtitle { get => UiText.Refresh(field); init; } = Subtitle;
    /// <summary>Optional feed action associated with this item</summary>
    public string? ActivityType { get; init; }
    /// <summary>Original timestamp of the associated feed activity</summary>
    public string? ActivityAt { get; init; }
    /// <summary>Marks results found through a lyric phrase</summary>
    public bool MatchedByLyrics { get; init; }
    /// <summary>Recognizes albums, EPs, singles and compilations from playlist metadata</summary>
    public bool IsAlbum => Playlist is { IsAlbum: true } || Playlist?.PlaylistType?.ToLowerInvariant() is "album" or "ep" or "single" or "compilation";
    /// <summary>Creates a stable track entry with the uploader avatar as an artwork fallback</summary>
    /// <param name="track">Recording to represent in the library</param>
    /// <returns>Library entry representing the recording</returns>
    public static LibraryItem FromTrack(SoundCloudTrack track) => new("track:" + track.Id, track.Title, track.Author, track.ArtworkUrl ?? track.User?.AvatarUrl, Track: track);
}
/// <summary>Resolved collection metadata and track page</summary>
/// <param name="Item">Library item represented by this entry</param>
/// <param name="Tracks">Tracks returned by the service</param>
public sealed record CollectionDetail(LibraryItem Item, TrackPage Tracks);

/// <summary>Mixed library or search results with pagination information</summary>
/// <param name="Items">Results in display order</param>
/// <param name="NextHref">Continuation link or cursor, or null at the end</param>
public sealed record LibraryPage(LibraryItem[] Items, string? NextHref)
{
    /// <summary>Whether a failed regional read may have left entries missing from this profile page</summary>
    public bool RegionalLookupFailed { get; init; }
}
