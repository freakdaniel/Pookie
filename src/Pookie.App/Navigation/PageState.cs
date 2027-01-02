using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed record UserProfileState(SoundCloudUser User, Dictionary<UserSection, LibraryPage> Sections,
    Dictionary<UserSection, string> Errors, HashSet<UserSection> Loading, UserWebProfile[] Links,
    bool MetadataLoading = true, string MetadataError = "", bool LinksLoaded = false)
{
    /// <summary>Loaded profile comments, or null until the first page arrives</summary>
    public UserCommentPage? Comments { get; init; }
}

// History entries share profile data. Each entry still owns its tab and scroll position.
internal sealed class CachedProfile(UserProfileState state)
{
    internal UserProfileState State = state;
    internal readonly ProfileMusicView Tracks = new(UserSection.Tracks);
    internal readonly ProfileMusicView Likes = new(UserSection.Likes);
    internal ProfileMusicView? Music(UserSection section) => section switch
    {
        UserSection.Tracks => Tracks,
        UserSection.Likes => Likes,
        _ => null
    };
    internal DateTimeOffset MetadataChecked;
    internal long MetadataGeneration = -1;
    internal readonly Dictionary<UserSection, string?> FailedCursors = [];
    internal readonly Dictionary<UserSection, ProfileSectionRead> Reads = [];
}
internal readonly record struct ProfileSectionRead(int Pages, long Revision, DateTimeOffset Checked);

internal sealed record TrackDetailState(SoundCloudTrack Track, TrackCommentPage Comments, TrackPage Related,
    bool CommentsLoading = true, bool RelatedLoading = true, string CommentsError = "", string RelatedError = "", string MetadataError = "")
{
    // A snapshot keeps completed data. Its pending requests belonged to the previous navigation.
    internal TrackDetailState ForHistory() => this with
    {
        CommentsLoading = false,
        RelatedLoading = false,
        SidebarLoading = false,
        MetadataLoading = false,
        SectionLoading = false
    };

    /// <summary>Loaded fan and collection previews, if available</summary>
    public TrackSidebar? Sidebar { get; init; }
    /// <summary>Whether sidebar data is still pending</summary>
    public bool SidebarLoading { get; init; } = true;
    /// <summary>Whether supplementary track metadata is still pending</summary>
    public bool MetadataLoading { get; init; } = true;
    /// <summary>Properties of the original upload when available</summary>
    public TrackUpload? Upload { get; init; }
    /// <summary>Loaded result pages keyed by detail section</summary>
    public IReadOnlyDictionary<TrackSection, LibraryPage> Sections { get; init; } = new Dictionary<TrackSection, LibraryPage>();
    /// <summary>Whether the active section is fetching results</summary>
    public bool SectionLoading { get; init; }
    /// <summary>Error text for the current section, or an empty string</summary>
    public string SectionError { get; init; } = "";
    /// <summary>Selected server order for top-level comments</summary>
    public string CommentSort { get; init; } = "NEWEST";
    /// <summary>Unsent text retained while viewing this track</summary>
    public string CommentDraft { get; init; } = "";
    /// <summary>Optional track offset in milliseconds captured for the current draft</summary>
    public double? CommentTimestamp { get; init; }
}
