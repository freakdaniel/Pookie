using System.Text.Json.Serialization;

namespace Pookie.Discord;

internal enum PresenceActivityType
{
    /// <summary>Show a listening activity in Discord</summary>
    Listening = 2
}
internal enum PresenceStatusDisplay
{
    /// <summary>Use the activity details as the status line</summary>
    Details = 2
}
internal sealed class PresenceActivity
{
    /// <summary>Activity kind serialized to the Discord client</summary>
    public PresenceActivityType Type { get; init; }
    /// <summary>Selects the activity field used for Discord's status line</summary>
    [JsonPropertyName("status_display_type")] public PresenceStatusDisplay StatusDisplay { get; init; }
    /// <summary>Track title shown in the listening activity</summary>
    public string Details { get; init; } = "";
    /// <summary>Optional link from the track title</summary>
    public string? DetailsUrl { get; init; }
    /// <summary>Artist displayed beneath the track title</summary>
    public string State { get; init; } = "";
    /// <summary>Optional link to the artist profile</summary>
    public string? StateUrl { get; init; }
    /// <summary>Playback interval used for progress display</summary>
    public PresenceTimestamps? Timestamps { get; init; }
    /// <summary>Artwork and application branding for the activity</summary>
    public PresenceAssets Assets { get; init; } = new();
}
internal sealed record PresenceTimestamps([property: JsonIgnore] DateTime? Start, [property: JsonIgnore] DateTime? End)
{
    /// <summary>Playback start in Unix milliseconds</summary>
    [JsonPropertyName("start")] public long? StartMilliseconds => Start is { } time ? new DateTimeOffset(time.ToUniversalTime()).ToUnixTimeMilliseconds() : null;
    /// <summary>Estimated playback end in Unix milliseconds</summary>
    [JsonPropertyName("end")] public long? EndMilliseconds => End is { } time ? new DateTimeOffset(time.ToUniversalTime()).ToUnixTimeMilliseconds() : null;
}
internal sealed class PresenceAssets
{
    /// <summary>Artwork address or registered fallback asset key</summary>
    [JsonPropertyName("large_image")] public string LargeImageKey { get; init; } = "";
    /// <summary>Optional destination for the cover image</summary>
    [JsonPropertyName("large_url")] public string? LargeImageUrl { get; init; }
    /// <summary>Registered application badge asset</summary>
    [JsonPropertyName("small_image")] public string SmallImageKey { get; init; } = "";
    /// <summary>Tooltip for the application badge</summary>
    [JsonPropertyName("small_text")] public string SmallImageText { get; init; } = "";
    /// <summary>Optional destination for the application badge</summary>
    [JsonPropertyName("small_url")] public string? SmallImageUrl { get; init; }
}
internal sealed record PresenceHandshake(int V, string ClientId);
internal sealed record PresenceArguments(int Pid, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] PresenceActivity? Activity);
internal sealed record PresenceRequest(string Cmd, PresenceArguments Args, string Nonce);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(PresenceHandshake))]
[JsonSerializable(typeof(PresenceRequest))]
internal partial class PresenceJson : JsonSerializerContext;
