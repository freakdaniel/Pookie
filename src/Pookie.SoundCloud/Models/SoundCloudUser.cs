using System.Text.Json.Serialization;

namespace Pookie.SoundCloud;

/// <summary>Account profile with optional relationship and subscription metadata.</summary>
public sealed record SoundCloudUser
{
    /// <summary>Numeric account identifier used in profile and relationship requests.</summary>
    public long Id { get; init; }
    /// <summary>Public display name of the account.</summary>
    public string Username { get; init; } = "";
    /// <summary>Profile image address, when supplied.</summary>
    public string? AvatarUrl { get; init; }
    /// <summary>Reported number of followers, or null when omitted.</summary>
    public long? FollowersCount { get; init; }
    /// <summary>Reported number of uploaded tracks, or null when omitted.</summary>
    public long? TrackCount { get; init; }
    /// <summary>Website address of the user's profile.</summary>
    public string? PermalinkUrl { get; init; }
    /// <summary>Optional name provided by the account owner.</summary>
    public string? FullName { get; init; }
    /// <summary>Public profile biography.</summary>
    public string? Description { get; init; }
    /// <summary>City listed on the profile.</summary>
    public string? City { get; init; }
    /// <summary>Country code listed on the profile.</summary>
    public string? CountryCode { get; init; }
    /// <summary>Number of accounts this user follows, when disclosed.</summary>
    public long? FollowingsCount { get; init; }
    /// <summary>Reported number of likes, or null when omitted.</summary>
    public long? LikesCount { get; init; }
    /// <summary>Reported number of playlists, or null when omitted.</summary>
    public long? PlaylistCount { get; init; }
    /// <summary>Verification flag on the top-level profile.</summary>
    public bool Verified { get; init; }
    /// <summary>Optional profile badges, including verification and subscription indicators.</summary>
    public UserBadges? Badges { get; init; }
    /// <summary>Single subscription returned by older profile responses.</summary>
    public CreatorSubscription? CreatorSubscription { get; init; }
    /// <summary>Creator plans when supplied as a collection.</summary>
    public CreatorSubscription[]? CreatorSubscriptions { get; init; }
    /// <summary>Combines top-level and badge verification indicators.</summary>
    [JsonIgnore] public bool IsVerified => Verified || Badges?.Verified == true;
    /// <summary>True if a badge or subscription identifies the Artist Pro tier.</summary>
    [JsonIgnore] public bool HasArtistPro => Badges?.ProUnlimited == true || IsArtistPro(CreatorSubscription) || CreatorSubscriptions?.Any(IsArtistPro) == true;
    private static bool IsArtistPro(CreatorSubscription? subscription) => subscription?.Product?.Id == "creator-pro-unlimited";
    /// <summary>Optional collection of profile images.</summary>
    public UserVisuals? Visuals { get; init; }
    /// <summary>First nonblank profile visual address, or null.</summary>
    [JsonIgnore] public string? BannerUrl => Visuals?.Visuals?.FirstOrDefault(visual => !string.IsNullOrWhiteSpace(visual.VisualUrl))?.VisualUrl;
}

/// <summary>Account badges returned with a user profile.</summary>
/// <param name="Pro">Legacy Pro badge.</param>
/// <param name="ProUnlimited">Unlimited creator plan indicator.</param>
/// <param name="Verified">Account verification badge.</param>
/// <param name="CreatorMidTier">Mid-tier creator plan indicator.</param>
public sealed record UserBadges(bool Pro = false, bool ProUnlimited = false, bool Verified = false, bool CreatorMidTier = false);
/// <summary>Subscription information published by a creator profile.</summary>
/// <param name="Product">Associated subscription product.</param>
public sealed record CreatorSubscription(CreatorProduct? Product);
/// <summary>Identifies a creator subscription tier.</summary>
/// <param name="Id">Identifier assigned by the service.</param>
public sealed record CreatorProduct(string? Id);

/// <summary>External service linked from a SoundCloud profile.</summary>
/// <param name="Url">Destination address for the associated link.</param>
/// <param name="Title">Display title.</param>
/// <param name="Service">Optional service name for the link.</param>
public sealed record UserWebProfile(string Url, string? Title, string? Service);
/// <summary>One profile banner image.</summary>
/// <param name="VisualUrl">Address of the associated image.</param>
public sealed record UserVisual(string? VisualUrl);
/// <summary>Images attached to a user profile.</summary>
/// <param name="Visuals">Images supplied by the service.</param>
public sealed record UserVisuals(UserVisual[]? Visuals);
