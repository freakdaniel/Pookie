
namespace Pookie.Discord;

/// <summary>Playback information used to update Discord activity</summary>
/// <param name="Title">Display title</param>
/// <param name="Artist">Artist credit</param>
/// <param name="Artwork">Address of the cover image, when available</param>
/// <param name="Url">Destination address for the associated link</param>
/// <param name="Position">Playback offset in seconds</param>
/// <param name="Duration">Recording length in seconds</param>
/// <param name="Playing">Whether playback is advancing</param>
/// <param name="ArtistUrl">Link to the artist profile</param>
public sealed record PresenceTrack(string Title, string Artist, string? Artwork, string? Url,
    double Position, double Duration, bool Playing, string? ArtistUrl = null);

/// <summary>Publishes the currently playing track to the local Discord client</summary>
public sealed class PresenceService : IDisposable
{
    // Retain the existing Discord application's registered assets and client identity.
    private const string ApplicationId = "1090770350251458592";
    private readonly PresenceRpcClient client = new(ApplicationId);
    private string? lastTrack;
    private bool enabled = true;
    /// <summary>Initializes the connection to the local Discord client</summary>
    public PresenceService() => client.Initialize();

    /// <summary>Controls activity publishing. Disabling it clears the current activity</summary>
    public bool Enabled
    {
        get => enabled;
        set { enabled = value; if (!value) Clear(); }
    }

    /// <summary>Publishes changed listening activity and clears it when playback is paused or unavailable</summary>
    /// <param name="track">Recording and playback state to publish</param>
    public void Update(PresenceTrack track)
    {
        if (!enabled || !track.Playing) { Clear(); return; }
        var presence = CreatePresence(track, DateTime.UtcNow);
        if (presence == null) { Clear(); return; }
        // Discord does not need a new RPC message on every UI timer tick.
        var identity = $"{track.Url}\n{track.Title}\n{track.Artist}\n{track.ArtistUrl}";
        var expectedStart = presence.Timestamps!.Start!.Value;
        var previousStart = client.CurrentPresence?.Timestamps?.Start;
        if (identity == lastTrack && previousStart != null && Math.Abs((expectedStart - previousStart.Value).TotalSeconds) < 2) return;
        client.SetPresence(presence);
        lastTrack = identity;
    }

    /// <summary>Removes the last published activity and resets duplicate detection</summary>
    public void Clear() { if (lastTrack == null) return; client.ClearPresence(); lastTrack = null; }

    internal static PresenceActivity? CreatePresence(PresenceTrack track, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(track.Title) || !double.IsFinite(track.Duration) || track.Duration <= 0
            || !double.IsFinite(track.Position)) return null;
        var start = now.AddSeconds(-Math.Clamp(track.Position, 0, track.Duration));
        // Field links allow 256 characters. Omit longer URLs so Discord can
        // still accept the activity.
        var fieldUrl = SoundCloudUrl(track.Url, 256);
        var artwork = Uri.TryCreate(track.Artwork, UriKind.Absolute, out var image) && image.Scheme == "https"
            && image.Host.EndsWith(".sndcdn.com", StringComparison.OrdinalIgnoreCase) && image.UserInfo.Length == 0 && image.IsDefaultPort
            ? image.AbsoluteUri : "soundcloud-logo";
        return new PresenceActivity
        {
            Type = PresenceActivityType.Listening,
            StatusDisplay = PresenceStatusDisplay.Details,
            Details = Short(track.Title), State = Short(track.Artist),
            DetailsUrl = fieldUrl,
            StateUrl = SoundCloudUrl(track.ArtistUrl, 256),
            Timestamps = new(start, start.AddSeconds(track.Duration)),
            Assets = new()
            {
                LargeImageKey = artwork, LargeImageUrl = fieldUrl,
                SmallImageKey = "soundcloud-logo", SmallImageText = "SoundCloud", SmallImageUrl = "https://soundcloud.com"
            }
        };
    }
    private static string? SoundCloudUrl(string? url, int maxLength) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https"
        && uri.Host == "soundcloud.com" && uri.UserInfo.Length == 0 && uri.IsDefaultPort
        && uri.AbsoluteUri.Length <= maxLength ? uri.AbsoluteUri : null;

    private static string Short(string text)
    {
        var clean = new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length < 2 ? clean + "⠀⠀" : clean[..Math.Min(clean.Length, 128)];
    }
    /// <inheritdoc/>
    public void Dispose() => client.Dispose();
}
