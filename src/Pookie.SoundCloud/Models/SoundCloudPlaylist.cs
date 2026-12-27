using System.Text.Json.Serialization;

namespace Pookie.SoundCloud;

/// <summary>Playlist metadata and the currently loaded track order</summary>
public sealed record SoundCloudPlaylist
{
    /// <summary>Numeric playlist ID when available. System mixes may use a URN instead</summary>
    public long Id { get; init; }
    /// <summary>Resource name identifying an ordinary or system playlist</summary>
    public string Urn { get; init; } = "";
    /// <summary>Full display title from playlist metadata</summary>
    public string Title { get; init; } = "";
    /// <summary>Explicit playlist cover when supplied</summary>
    public string? ArtworkUrl { get; init; }
    /// <summary>Service-generated fallback cover, when present</summary>
    public string? CalculatedArtworkUrl { get; init; }
    [JsonIgnore] internal bool FromRegionalProfile { get; init; }
    [JsonIgnore] internal bool ArtworkFieldMissing { get; init; }
    [JsonIgnore] internal bool UsesTrackArtwork => IsAlbum || PlaylistType?.ToLowerInvariant() is "album" or "ep" or "single" or "compilation" ||
        IsSystemPlaylist || Urn.StartsWith("soundcloud:system-playlists:", StringComparison.Ordinal);
    /// <summary>Condensed title for compact views</summary>
    public string? ShortTitle { get; init; }
    /// <summary>Short description supplied for previews</summary>
    public string? ShortDescription { get; init; }
    /// <summary>Account for which a personalized collection was generated</summary>
    public SoundCloudUser? MadeFor { get; init; }
    /// <summary>Website address used to construct share links</summary>
    public string? PermalinkUrl { get; init; }
    /// <summary>URL slug without the host or parent path</summary>
    public string? Permalink { get; init; }
    /// <summary>Service classification distinguishing sets such as albums and playlists</summary>
    public string? SetType { get; init; }
    /// <summary>Formatted release date when supplied as a single value</summary>
    public string? ReleaseDate { get; init; }
    /// <summary>Day component of a separately specified release date</summary>
    public int? ReleaseDay { get; init; }
    /// <summary>Month component of a separately specified release date</summary>
    public int? ReleaseMonth { get; init; }
    /// <summary>Year component of a separately specified release date</summary>
    public int? ReleaseYear { get; init; }
    /// <summary>Optional external purchase link</summary>
    public string? PurchaseUrl { get; init; }
    /// <summary>Record label credited for the release</summary>
    public string? LabelName { get; init; }
    /// <summary>License identifier for the collection</summary>
    public string? License { get; init; }
    /// <summary>Release category, such as a single, EP or compilation</summary>
    public string? PlaylistType { get; init; }
    /// <summary>Album flag reported by the service</summary>
    public bool IsAlbum { get; init; }
    /// <summary>Public link state for system mixes, or null when unknown</summary>
    public bool? IsPublic { get; init; }
    /// <summary>True when either the system flag or the URN identifies a generated mix</summary>
    [JsonIgnore] public bool IsSystemMix => IsSystemPlaylist || Urn?.StartsWith("soundcloud:system-playlists:", StringComparison.Ordinal) == true;
    /// <summary>Explicit system playlist flag from the API</summary>
    public bool IsSystemPlaylist { get; init; }
    /// <summary>Total reported size, which may exceed the number of loaded entries</summary>
    public int TrackCount { get; init; }
    /// <summary>Aggregate duration in milliseconds</summary>
    public double Duration { get; init; }
    /// <summary>Full description from playlist metadata</summary>
    public string? Description { get; init; }
    /// <summary>Visibility mode of an ordinary playlist</summary>
    public string? Sharing { get; init; }
    /// <summary>Private sharing token. Exclude from diagnostics</summary>
    public string? SecretToken { get; init; }
    /// <summary>API resource address, which may carry private sharing information</summary>
    public string? Uri { get; init; }
    /// <summary>True when the sharing mode explicitly specifies private visibility</summary>
    [JsonIgnore] public bool IsPrivate => string.Equals(Sharing, "private", StringComparison.OrdinalIgnoreCase);
    /// <summary>Playlist genre label</summary>
    public string? Genre { get; init; }
    /// <summary>Individual tags when supplied as an array</summary>
    public string[] Tags { get; init; } = [];
    /// <summary>Editable tag string preserving the service's quoting</summary>
    public string? TagList { get; init; }
    /// <summary>Creation timestamp as returned by the service</summary>
    public string? CreatedAt { get; init; }
    /// <summary>Last modification timestamp as returned by the service</summary>
    public string? LastModified { get; init; }
    /// <summary>Playlist owner, when supplied</summary>
    public SoundCloudUser? User { get; init; }
    /// <summary>Loaded entries in playlist order, possibly a partial preview</summary>
    public SoundCloudTrack[] Tracks { get; init; } = [];
    /// <summary>True after the complete track order has been enumerated, including an empty playlist</summary>
    [JsonIgnore] public bool TrackPagesComplete { get; init; }
}
