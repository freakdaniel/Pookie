using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using static Pookie.SoundCloud.SoundCloudRequests;

namespace Pookie.SoundCloud;

/// <summary>Compiles a validated host command into a page instruction. The page supplies live session data</summary>
public sealed class BrowserRequestPlan
{
    private readonly BrowserRequestCommand command;

    /// <summary>Serialized instruction for the WebView, containing no caller-selected HTTP method or script</summary>
    public string Instruction { get; }

    /// <summary>True when a fresh playlist or track snapshot must be checked before writing</summary>
    public bool RequiresSnapshot => command.Operation is "playlist-add" or "playlist-edit" or "play-history" or "play-event";

    /// <summary>Validates the operation and builds only the fields needed by its browser adapter</summary>
    /// <exception cref="ArgumentException">The command is invalid or has incompatible payloads</exception>
    /// <param name="command">Browser request to process</param>
    public BrowserRequestPlan(BrowserRequestCommand command)
    {
        if (!command.IsValid()) throw new ArgumentException("Invalid browser request.", nameof(command));
        // These arrays are owned by the UI and can change before the page responds.
        if (command.Edit is { Update: { } update } edit)
        {
            var frozen = update with
            {
                TrackIds = update.TrackIds?.ToArray(),
                ExpectedTrackIds = update.ExpectedTrackIds?.ToArray()
            };
            command = command with { Edit = edit with { Update = frozen } };
        }
        this.command = command;
        Instruction = JsonSerializer.Serialize(Prepare(command), BrowserInstructionJson.Default.BrowserInstruction);
    }

    private static BrowserInstruction Prepare(BrowserRequestCommand c)
    {
        var request = new BrowserInstruction(c.Id, c.Operation, BrowserOperationPolicy.IsWrite(c));
        return c.Operation switch
        {
            "me" or "liked-ids" or "cancel" => request,
            "session-update" => request with { Session = c.Session!.BrowserSnapshot() },
            "audio" => request with { Audio = c.Audio },
            "api-get" => request with { Url = c.Url },
            "like" => request with { Path = LikePath(c.UserId, c.TrackId, false), Method = Toggle(c.Liked) },
            "playlist-like" => request with { Path = LikePath(c.UserId, c.PlaylistId, true), Method = Toggle(c.Liked) },
            "repost" => request with { Path = RepostPath(c.TrackId, false), Method = Toggle(c.Reposted) },
            "playlist-repost" => request with { Path = RepostPath(c.PlaylistId, true), Method = Toggle(c.Reposted) },
            "follow" or "follow-signature" => request with
            {
                UserId = c.UserId, ArtistId = c.ArtistId, Path = FollowPath(c.ArtistId),
                Method = c.Following ? "POST" : "DELETE"
            },
            "studio-upload" => request with { UserId = c.UserId, Studio = c.Studio },
            "artist-insights" => request with { Body = Text(ArtistInsightsBody()) },
            "track-read" => request with { Body = Text(TrackBody(c.Detail!, includeNullCursor: true)) },
            "comment-write" => request with { Body = Text(CommentBody(c.Comment!)) },
            "chat" => PrepareChat(request, c.Chat!),
            "playlist-create" => request with { UserId = c.Playlist!.UserId, Body = Text(CreatePlaylistBody(c.Playlist)) },
            "playlist-add" => request with { PlaylistId = c.PlaylistId, UserId = c.UserId, Kind = "add" },
            "playlist-edit" => request with
            {
                PlaylistId = c.Edit!.PlaylistId, UserId = c.Edit.UserId, Kind = c.Edit.Kind, Artwork = c.Edit.Artwork
            },
            "play-event" => request with { TrackId = c.TrackId },
            "play-history" => request with { TrackId = c.TrackId, Body = Text(PlaybackReport.History(c.TrackId, c.ContextUrn)) },
            _ => throw new ArgumentException("Unknown browser operation.")
        };
    }

    private static string Text(byte[] body) => Encoding.UTF8.GetString(body);
    private static string Toggle(bool enabled) => enabled ? "PUT" : "DELETE";

    private static BrowserInstruction PrepareChat(BrowserInstruction request, ChatRequest chat) => request with
    {
        Kind = chat.Kind, UserId = chat.UserId, Method = ChatMethod(chat).Method,
        Path = chat.Cursor == null ? ChatPath(chat) : new Uri(chat.Cursor).PathAndQuery,
        Body = ChatBody(chat) is { } body ? Text(body) : null
    };

    /// <summary>Builds the mutation from the fresh response for this command, preserving the original track order</summary>
    /// <returns>JSON for the next request, or null when the operation needs no body</returns>
    /// <exception cref="InvalidDataException">The snapshot does not match the requested resource or expected order</exception>
    /// <param name="snapshot">Current resource state used to validate the change</param>
    /// <exception cref="InvalidOperationException">The operation does not accept a snapshot</exception>
    public string? PrepareMutation(JsonElement snapshot)
    {
        if (!RequiresSnapshot) throw new InvalidOperationException("This operation does not accept a snapshot.");
        if (snapshot.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
        if (command.Operation is "play-history" or "play-event")
            return Text(PlaybackReport.FromTrack(snapshot, command.TrackId).Event(command.ContextUrn));

        var edit = command.Edit;
        if (!Matches(snapshot, edit?.PlaylistId ?? command.PlaylistId) ||
            !snapshot.TryGetProperty("user", out var owner) || !Matches(owner, edit?.UserId ?? command.UserId) ||
            snapshot.TryGetProperty(edit == null ? "is_album" : "is_system_playlist", out var readOnly) &&
            readOnly.ValueKind is not (JsonValueKind.False or JsonValueKind.Null))
            throw new InvalidDataException();

        if (edit?.Kind == "reset-secret" && (!snapshot.TryGetProperty("sharing", out var sharing) || sharing.GetString() != "private"))
            throw new InvalidDataException();

        var update = edit?.Update;
        if (edit != null && edit.Kind != "remove" && update?.TrackIds == null && update?.ExpectedTrackIds == null)
            return update == null ? null : Text(PlaylistEditBody(update, null));

        snapshot.TryGetProperty("tracks", out var tracks);
        var order = ReadPlaylistOrder(snapshot, tracks);
        if (edit == null)
        {
            if (order.Contains(command.TrackId)) return null;
            if (order.Count >= 500) throw new InvalidDataException();
            order.Add(command.TrackId);
            return Text(PlaylistEditBody(null, order));
        }
        if (update?.ExpectedTrackIds is { } expected && !order.SequenceEqual(expected)) throw new InvalidDataException();
        return Text(PlaylistEditBody(update, edit.Kind == "remove" ? order.Where(id => id != edit.TrackId) : update?.TrackIds));
    }

    private static bool Matches(JsonElement resource, long expected) =>
        resource.ValueKind == JsonValueKind.Object && resource.TryGetProperty("id", out var id) &&
        id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var actual) && actual == expected;
}

internal sealed record BrowserInstruction(string Id, string Operation, bool Write)
{
    /// <summary>Reports the operation without the URL, body or credentials</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => $"Browser instruction ({Operation})";

    [JsonInclude] internal StudioUploadRequest? Studio { get; init; }
    [JsonInclude] internal string? Kind { get; init; }
    [JsonInclude] internal string? Path { get; init; }
    [JsonInclude] internal string? Url { get; init; }
    [JsonInclude] internal string? Method { get; init; }
    [JsonInclude] internal string? Body { get; init; }
    [JsonInclude] internal string? Artwork { get; init; }
    [JsonInclude] internal long? UserId { get; init; }
    [JsonInclude] internal long? ArtistId { get; init; }
    [JsonInclude] internal long? TrackId { get; init; }
    [JsonInclude] internal long? PlaylistId { get; init; }
    [JsonInclude] internal WebSession? Session { get; init; }
    [JsonInclude] internal BrowserAudioCommand? Audio { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(BrowserInstruction))]
internal sealed partial class BrowserInstructionJson : JsonSerializerContext;
