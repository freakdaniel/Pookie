using Pookie.SoundCloud;

namespace Pookie.App;

internal enum Page
{
    /// <summary>Personalized home shelves</summary>
    Home,
    /// <summary>Activity from followed accounts</summary>
    Feed,
    /// <summary>Search results</summary>
    Search,
    /// <summary>Individual recording and comments</summary>
    Track,
    /// <summary>Direct messages</summary>
    Chats,
    /// <summary>Library overview</summary>
    Library,
    /// <summary>Saved tracks</summary>
    LibraryTracks,
    /// <summary>Saved playlists</summary>
    LibraryPlaylists,
    /// <summary>Saved albums</summary>
    LibraryAlbums,
    /// <summary>Saved stations</summary>
    LibraryStations,
    /// <summary>Followed profiles</summary>
    LibraryFollowing,
    /// <summary>Listening history</summary>
    LibraryHistory,
    /// <summary>Contents of a library collection</summary>
    LibraryCollection,
    /// <summary>Application preferences</summary>
    Settings,
    /// <summary>Public profile</summary>
    UserProfile,
    /// <summary>Personal mixes</summary>
    LibraryMixes,
    /// <summary>Creator dashboard and uploads</summary>
    Studio
}
internal enum TrackSection
{
    /// <summary>Track details and comments</summary>
    Overview,
    /// <summary>Accounts that reposted the track</summary>
    Reposts,
    /// <summary>Albums containing the recording</summary>
    Albums,
    /// <summary>Playlists containing the recording</summary>
    Playlists,
    /// <summary>Similar recordings</summary>
    Related
}
internal enum SettingsSection
{
    /// <summary>General preferences</summary>
    General,
    /// <summary>Appearance and layout</summary>
    Interface,
    /// <summary>Audio and player behavior</summary>
    Playback,
    /// <summary>Messaging preferences</summary>
    Chats,
    /// <summary>Local data management</summary>
    Data,
    /// <summary>Application and version information</summary>
    About,
    /// <summary>Keyboard bindings</summary>
    Shortcuts
}
internal enum UserSection
{
    /// <summary>Profile highlights</summary>
    Overview,
    /// <summary>Uploaded tracks</summary>
    Tracks,
    /// <summary>Released albums</summary>
    Albums,
    /// <summary>Published playlists</summary>
    Playlists,
    /// <summary>Reposted items</summary>
    Reposts,
    /// <summary>Liked items</summary>
    Likes,
    /// <summary>Profile biography and links</summary>
    About,
    /// <summary>Accounts following this profile</summary>
    Followers,
    /// <summary>Accounts this profile follows</summary>
    Following,
    /// <summary>Comments by this account</summary>
    Comments
}

internal sealed record ChartOrigin(CollectionDetail Chart, string? Filter);

// A collection's identity and a search's query belong to the route, not just its page type.
internal sealed record NavigationRoute(Page Page, string? Search = null, LibraryItem? Item = null,
    SearchSection Section = SearchSection.All, SoundCloudTrack? Track = null,
    TrackSection TrackSection = TrackSection.Overview, SettingsSection SettingsSection = SettingsSection.General,
    UserSection UserSection = UserSection.Overview)
{
    internal static bool IsCollectionPage(Page value) => value is Page.LibraryPlaylists or Page.LibraryAlbums or
        Page.LibraryStations or Page.LibraryFollowing or Page.LibraryHistory or Page.LibraryCollection or Page.LibraryMixes;

    internal ChartOrigin? OriginChart { get; init; }
    /// <summary>Tests whether another route refers to the same navigation destination</summary>
    /// <param name="other">Value to compare with this instance</param>
    /// <returns>True if both routes identify the same destination</returns>
    public bool Matches(NavigationRoute other) =>
        Page == other.Page && Search == other.Search && Item?.Key == other.Item?.Key &&
        Section == other.Section && Track?.Id == other.Track?.Id &&
        OriginChart?.Chart.Item.Key == other.OriginChart?.Chart.Item.Key && OriginChart?.Filter == other.OriginChart?.Filter &&
        TrackSection == other.TrackSection && SettingsSection == other.SettingsSection && UserSection == other.UserSection;
}

internal sealed record StudioSnapshot(SoundCloudUser Owner, LibraryPage Tracks, ArtistInsights? Insights);

internal sealed record NavigationSnapshot(TrackPage Tracks, string Heading, string Eyebrow, string Status,
    LibrarySnapshot Library, double Scroll, LibraryPage? SearchResults, TrackDetailState? Detail, CachedProfile? UserProfile,
    bool FeedReposts);
