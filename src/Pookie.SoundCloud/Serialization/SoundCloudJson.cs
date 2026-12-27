using System.Text.Json.Serialization;

namespace Pookie.SoundCloud;

/// <summary>Source-generated JSON metadata for API models and browser messages</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(Dictionary<long, long>))]
[JsonSerializable(typeof(System.Text.Json.JsonElement))]
[JsonSerializable(typeof(System.Text.Json.JsonElement[]))]
[JsonSerializable(typeof(SoundCloudPlaylist))]
[JsonSerializable(typeof(SoundCloudTrack))]
[JsonSerializable(typeof(SoundCloudUser))]
[JsonSerializable(typeof(SoundCloudComment))]
[JsonSerializable(typeof(WebSession))]
[JsonSerializable(typeof(BrowserRequestCommand))]
[JsonSerializable(typeof(TrackReadRequest))]
[JsonSerializable(typeof(CommentWriteRequest))]
[JsonSerializable(typeof(ChatRequest))]
[JsonSerializable(typeof(BrowserRequestEvent))]
public partial class SoundCloudJson : JsonSerializerContext;
