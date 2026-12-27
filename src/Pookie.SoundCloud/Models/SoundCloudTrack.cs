using Pookie.Localization;
using System.Text.Json.Serialization;

namespace Pookie.SoundCloud;

/// <summary>Track metadata, playback eligibility and available encodings</summary>
public sealed record SoundCloudTrack
{
    /// <summary>Track visibility reported by the service</summary>
    public string? Sharing { get; init; }
    /// <summary>Whether comments are allowed, or null when unspecified</summary>
    public bool? Commentable { get; init; }
    /// <summary>Numeric track identifier used by the REST API</summary>
    public long Id { get; init; }
    /// <summary>Canonical resource name used by GraphQL and playback history</summary>
    public string Urn { get; init; } = "";
    /// <summary>Track title as supplied by the uploader</summary>
    public string Title { get; init; } = "";
    /// <summary>Reported duration in milliseconds, which may describe a preview</summary>
    public double Duration { get; init; }
    /// <summary>Cover image supplied with track metadata, if present</summary>
    public string? ArtworkUrl { get; init; }
    /// <summary>Location of the sample envelope used for display and gain estimation</summary>
    public string? WaveformUrl { get; init; }
    /// <summary>Optional track artwork and its activation settings</summary>
    public TrackVisuals? Visuals { get; init; }
    /// <summary>First enabled visual starting at the beginning of the track, or null</summary>
    [JsonIgnore] public string? TrackArtUrl => Visuals is { Enabled: true, Visuals: { } visuals }
        ? visuals.FirstOrDefault(visual => visual is { EntryTime: 0 } && !string.IsNullOrWhiteSpace(visual.VisualUrl))?.VisualUrl : null;
    /// <summary>Creation timestamp in the service's original format</summary>
    public string? CreatedAt { get; init; }
    /// <summary>Genre label supplied by the uploader</summary>
    public string? Genre { get; init; }
    /// <summary>Uploader-provided track description, when present</summary>
    public string? Description { get; init; }
    /// <summary>Reported play count, or null when undisclosed</summary>
    public long? PlaybackCount { get; init; }
    /// <summary>Reported number of track likes, when available</summary>
    public long? LikesCount { get; init; }
    /// <summary>Reported number of comments, when available</summary>
    public long? CommentCount { get; init; }
    /// <summary>Reported repost count, when available</summary>
    public long? RepostsCount { get; init; }
    /// <summary>License identifier supplied by the uploader</summary>
    public string? License { get; init; }
    /// <summary>Public-facing track page address</summary>
    public string? PermalinkUrl { get; init; }
    /// <summary>Access classification such as blocked or preview</summary>
    public string? Access { get; init; }
    /// <summary>Service playback policy used to distinguish full streams from previews</summary>
    public string? Policy { get; init; }
    /// <summary>Catalogue tier supplied even on abbreviated playlist entries</summary>
    public string? MonetizationModel { get; init; }
    /// <summary>Whether full playback requires a Go+ listening plan</summary>
    [JsonIgnore] public bool IsGoPlus => MonetizationModel == "SUB_HIGH_TIER";
    /// <summary>Full recording length in milliseconds, or zero when unknown</summary>
    public double FullDuration { get; init; }
    /// <summary>Optional track-specific authorization for playback requests</summary>
    public string? TrackAuthorization { get; init; }
    /// <summary>Uploader profile, when included by the endpoint</summary>
    public SoundCloudUser? User { get; init; }
    /// <summary>Available playback encodings, when expanded by the endpoint</summary>
    public TrackMedia? Media { get; init; }
    /// <summary>Credits supplied by the publisher, when available</summary>
    public PublisherMetadata? PublisherMetadata { get; init; }
    /// <summary>Timeline length in seconds, preferring the full recording over a preview</summary>
    public double DurationSeconds => (FullDuration > 0 ? FullDuration : Duration) / 1000;
    /// <summary>Uploader name with a localized fallback for missing profiles</summary>
    public string Author => User?.Username ?? UiText.Get("track.artist.unknown");
}

/// <summary>Availability and timing of track artwork</summary>
/// <param name="Enabled">Whether track visuals are enabled</param>
/// <param name="Visuals">Images supplied by the service</param>
public sealed record TrackVisuals(bool? Enabled, TrackVisual[]? Visuals);
/// <summary>An image associated with a point on the track timeline</summary>
/// <param name="VisualUrl">Address of the associated image</param>
/// <param name="EntryTime">Timeline offset at which this image becomes active</param>
public sealed record TrackVisual(string? VisualUrl, double? EntryTime = 0);

/// <summary>Recording credits independent of the uploader profile</summary>
public sealed record PublisherMetadata
{
    /// <summary>Artist credit independent of the uploader's username</summary>
    public string? Artist { get; init; }
    /// <summary>Album credit when provided by the publisher</summary>
    public string? AlbumTitle { get; init; }
    /// <summary>International Standard Recording Code for this recording</summary>
    public string? Isrc { get; init; }
}

/// <summary>Available encodings reported for a track</summary>
public sealed record TrackMedia
{
    /// <summary>Candidate encodings, which may include preview-only streams</summary>
    public Transcoding[] Transcodings { get; init; } = [];
}

/// <summary>One encoding exposed by the track media endpoint</summary>
public sealed record Transcoding
{
    /// <summary>API endpoint for resolving this encoding to a temporary media URL</summary>
    public string Url { get; init; } = "";
    /// <summary>Encoding preset name assigned by SoundCloud</summary>
    public string Preset { get; init; } = "";
    /// <summary>Service quality tier, if reported</summary>
    public string? Quality { get; init; }
    /// <summary>True for an excerpt rather than a full recording</summary>
    public bool Snipped { get; init; }
    /// <summary>Transport and media type for this encoding</summary>
    public TranscodingFormat? Format { get; init; }
}

/// <summary>Protocol and audio format of an encoding</summary>
public sealed record TranscodingFormat
{
    /// <summary>Transport identifier used for stream selection</summary>
    public string Protocol { get; init; } = "";
    /// <summary>Audio media type and optional codec information</summary>
    public string MimeType { get; init; } = "";
}

/// <summary>Page of playable or restricted track metadata</summary>
/// <param name="Tracks">Tracks returned by the service</param>
/// <param name="NextHref">Continuation link or cursor, or null at the end</param>
public sealed record TrackPage(SoundCloudTrack[] Tracks, string? NextHref);
