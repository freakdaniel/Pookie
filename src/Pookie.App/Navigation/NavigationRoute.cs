using Pookie.SoundCloud;

namespace Pookie.App;

internal enum Page { Home, Feed, Search, Track, Chats, Library, LibraryTracks, LibraryPlaylists, LibraryAlbums, LibraryStations, LibraryFollowing, LibraryHistory, LibraryCollection, Settings, UserProfile, LibraryMixes, Studio }
internal enum TrackSection { Overview, Reposts, Albums, Playlists, Related }
internal enum SettingsSection { General, Interface, Playback, Chats, Data, About, Shortcuts }
internal enum UserSection { Overview, Tracks, Albums, Playlists, Reposts, Likes, About, Followers, Following, Comments }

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
    /// <summary>Tests whether another route refers to the same navigation destination.</summary>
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
