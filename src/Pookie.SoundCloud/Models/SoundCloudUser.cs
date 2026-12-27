using System.Text.Json.Serialization;

namespace Pookie.SoundCloud;

/// <summary>Account profile with optional relationship and subscription metadata</summary>
public sealed record SoundCloudUser
{
    /// <summary>Numeric account identifier used in profile and relationship requests</summary>
    public long Id { get; init; }
    /// <summary>Public display name of the account</summary>
    public string Username { get; init; } = "";
    /// <summary>Profile image address, when supplied</summary>
    public string? AvatarUrl { get; init; }
    /// <summary>Reported number of followers, or null when omitted</summary>
    public long? FollowersCount { get; init; }
    /// <summary>Reported number of uploaded tracks, or null when omitted</summary>
    public long? TrackCount { get; init; }
    /// <summary>Website address of the user's profile</summary>
    public string? PermalinkUrl { get; init; }
    /// <summary>Optional name provided by the account owner</summary>
    public string? FullName { get; init; }
    /// <summary>Public profile biography</summary>
    public string? Description { get; init; }
    /// <summary>City listed on the profile</summary>
    public string? City { get; init; }
    /// <summary>Country code listed on the profile</summary>
    public string? CountryCode { get; init; }
    /// <summary>Number of accounts this user follows, when disclosed</summary>
    public long? FollowingsCount { get; init; }
    /// <summary>Reported number of likes, or null when omitted</summary>
    public long? LikesCount { get; init; }
    /// <summary>Reported number of playlists, or null when omitted</summary>
    public long? PlaylistCount { get; init; }
    /// <summary>Audio upload allowance when supplied for the signed-in account</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UploadQuota? Quota { get; init; }
    private static readonly UploadQuota ArtistProQuota = new(UnlimitedUploadDurationQuota: true);
    /// <summary>Artist Pro has unlimited upload time even when the profile omits the quota flags</summary>
    [JsonIgnore] public UploadQuota? EffectiveUploadQuota => HasArtistPro ? ArtistProQuota : Quota;
    /// <summary>Verification flag on the top-level profile</summary>
    public bool Verified { get; init; }
    /// <summary>Optional profile badges, including verification and subscription indicators</summary>
    public UserBadges? Badges { get; init; }
    /// <summary>Single subscription returned by older profile responses</summary>
    public CreatorSubscription? CreatorSubscription { get; init; }
    /// <summary>Creator plans when supplied as a collection</summary>
    public CreatorSubscription[]? CreatorSubscriptions { get; init; }
    /// <summary>Combines top-level and badge verification indicators</summary>
    [JsonIgnore] public bool IsVerified => Verified || Badges?.Verified == true;
    /// <summary>True if a badge or subscription identifies the Artist Pro tier</summary>
    [JsonIgnore] public bool HasArtistPro => Badges?.ProUnlimited == true || IsArtistPro(CreatorSubscription) || CreatorSubscriptions?.Any(IsArtistPro) == true;
    /// <summary>Listener plan returned for the signed-in account</summary>
    public ConsumerSubscription? ConsumerSubscription { get; init; }
    /// <summary>Whether the listener plan includes the SoundCloud Go+ catalogue</summary>
    [JsonIgnore] public bool HasGoPlus => ConsumerSubscription?.Product?.Id is "consumer-high-tier" or "consumer-high-dj-tier";

    private static bool IsArtistPro(CreatorSubscription? subscription) => subscription?.Product?.Id == "creator-pro-unlimited";
    /// <summary>Optional collection of profile images</summary>
    public UserVisuals? Visuals { get; init; }
    /// <summary>First nonblank profile visual address, or null</summary>
    [JsonIgnore] public string? BannerUrl => Visuals?.Visuals?.FirstOrDefault(visual => !string.IsNullOrWhiteSpace(visual.VisualUrl))?.VisualUrl;
}

/// <summary>Duration allowance for new uploads, independent of the number of tracks allowed</summary>
/// <param name="UploadSecondsLeft">Remaining audio duration in seconds</param>
/// <param name="UnlimitedUploadDurationQuota">Whether the duration limit is lifted</param>
/// <param name="UnlimitedUploadQuota">Fallback for accounts reporting only an overall limit</param>
/// <param name="UploadSecondsUsed">Audio duration already counted against the allowance</param>
public sealed record UploadQuota(int? UploadSecondsLeft = null, bool? UnlimitedUploadDurationQuota = null,
    bool? UnlimitedUploadQuota = null, int? UploadSecondsUsed = null)
{
    /// <summary>Share of the duration allowance used, or null when the total is unknown</summary>
    [JsonIgnore] public double? UsedFraction => this switch
    {
        { UnlimitedDuration: true } => 0,
        { UploadSecondsLeft: <= 0 } => 1,
        { UploadSecondsLeft: int left, UploadSecondsUsed: >= 0 and int used } => used / ((double)left + used),
        _ => null
    };

    /// <summary>Whether SoundCloud explicitly reports no duration limit</summary>
    [JsonIgnore] public bool UnlimitedDuration => UnlimitedUploadDurationQuota ?? UnlimitedUploadQuota ?? false;
}

/// <summary>Account badges returned with a user profile</summary>
/// <param name="Pro">Legacy Pro badge</param>
/// <param name="ProUnlimited">Unlimited creator plan indicator</param>
/// <param name="Verified">Account verification badge</param>
/// <param name="CreatorMidTier">Mid-tier creator plan indicator</param>
public sealed record UserBadges(bool Pro = false, bool ProUnlimited = false, bool Verified = false, bool CreatorMidTier = false);
/// <summary>Listener subscription reported by the account endpoint</summary>
/// <param name="Product">Current listening tier</param>
public sealed record ConsumerSubscription(ConsumerProduct? Product);
/// <summary>Identifies a listening tier</summary>
/// <param name="Id">Identifier assigned by SoundCloud</param>
public sealed record ConsumerProduct(string? Id);

/// <summary>Subscription information published by a creator profile</summary>
/// <param name="Product">Associated subscription product</param>
public sealed record CreatorSubscription(CreatorProduct? Product);
/// <summary>Identifies a creator subscription tier</summary>
/// <param name="Id">Identifier assigned by the service</param>
public sealed record CreatorProduct(string? Id);

/// <summary>External service linked from a SoundCloud profile</summary>
/// <param name="Url">Destination address for the associated link</param>
/// <param name="Title">Display title</param>
/// <param name="Service">Optional service name for the link</param>
public sealed record UserWebProfile(string Url, string? Title, string? Service);
/// <summary>One profile banner image</summary>
/// <param name="VisualUrl">Address of the associated image</param>
public sealed record UserVisual(string? VisualUrl);
/// <summary>Images attached to a user profile</summary>
/// <param name="Visuals">Images supplied by the service</param>
public sealed record UserVisuals(UserVisual[]? Visuals);
