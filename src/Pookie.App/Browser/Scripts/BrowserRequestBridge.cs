using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Pookie.SoundCloud;
using Pookie.Audio;

namespace Pookie.App.Browser;

/// <summary>Pairs a page's pre-write snapshot with the validated command that requested it.</summary>
internal sealed class BrowserRequestBridge
{
    // Separate from the event pairing value. Page scripts cannot submit a prepared
    // body through the host entry point simply by knowing the operation name.
    private readonly string dispatchKey = Guid.NewGuid().ToString("N");

    internal string Install(WebSession? account, string origin, bool? includeAudio = null) =>
        BrowserRequestScript.Read(account, origin, includeAudio, dispatchKey);

    private sealed class Pending(BrowserRequestPlan plan, string? manifestUrl)
    {
        internal readonly BrowserRequestPlan Plan = plan;
        internal readonly string? ManifestUrl = manifestUrl;
        internal readonly StringBuilder Text = new();
        internal int Next;
    }

    private readonly ConcurrentDictionary<string, Pending> snapshots = new();

    private static readonly SoundCloudJson Input = new(new JsonSerializerOptions(SoundCloudJson.Default.Options)
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    });

    internal static BrowserRequestCommand? ParseCommand(string line)
    {
        if (line.Length > BrowserRequestCommand.MaxLength) return null;
        try
        {
            var command = JsonSerializer.Deserialize(line, Input.BrowserRequestCommand);
            return command?.IsValid() == true ? command : null;
        }
        catch (JsonException) { return null; }
    }

    internal string Dispatch(BrowserRequestCommand command, string origin)
    {
        var plan = new BrowserRequestPlan(command);
        var manifestUrl = command.Audio is { Action: "start" } audio ? audio.Source : null;
        if ((plan.RequiresSnapshot || manifestUrl != null) && !snapshots.TryAdd(command.Id, new(plan, manifestUrl)))
            throw new InvalidOperationException("Duplicate browser request.");
        return Guard(origin) + "window.__pookieRequest?.(" + plan.Instruction + "," + BrowserScript.Quote(dispatchKey) + ");";
    }

    internal void Forget(string id) => snapshots.TryRemove(id, out _);

    // Consume private intermediate responses locally. Only the final result goes to the caller.
    internal bool Handle(BrowserRequestEvent message, string origin, out string? reply)
    {
        reply = null;
        if (message.Kind == "complete") Forget(message.RequestId);
        if (message.Kind is not ("snapshot-chunk" or "snapshot-end")) return false;
        if (!snapshots.TryGetValue(message.RequestId, out var item)) return true;

        var valid = message.ChunkIndex == item.Next && message.Chunk is { Length: > 0 and <= 1024 } &&
            item.Text.Length + message.Chunk.Length <= 2 * 1024 * 1024 && item.Next < 4096;
        if (valid)
        {
            item.Text.Append(message.Chunk);
            item.Next++;
            if (message.Kind == "snapshot-chunk") return true;
        }
        // A second snapshot can never authorize a second write.
        if (!snapshots.TryRemove(message.RequestId, out _)) return true;
        string? body = null;
        if (valid)
        {
            try
            {
                if (item.ManifestUrl != null)
                    body = PrepareManifest(item.Text.ToString(), item.ManifestUrl);
                else
                {
                    using var document = JsonDocument.Parse(item.Text.ToString());
                    body = item.Plan.PrepareMutation(document.RootElement);
                }
            }
            catch (Exception error) when (error is JsonException or InvalidDataException or InvalidOperationException
                or SoundCloudException or FormatException or ArgumentException or OverflowException)
            {
                valid = false;
            }
        }
        reply = Guard(origin) + "window.__pookiePrepared?.(" + BrowserScript.Quote(message.RequestId) + "," +
            (valid ? "true" : "false") + "," + (body == null ? "null" : BrowserScript.Quote(body)) + "," + BrowserScript.Quote(dispatchKey) + ");";
        return true;
    }

    // The WebView still owns media downloads, caching and playback. Only the
    // manifest text crosses the bridge, never media bytes or license responses.
    internal static string PrepareManifest(string text, string source)
    {
        if (Encoding.UTF8.GetByteCount(text) > 1024 * 1024) throw new InvalidDataException();
        var playlist = ProtectedHlsPlaylist.ParseBrowser(text, new Uri(source), SoundCloudWebClient.IsPlaybackUri);
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("init", playlist.Initialization.AbsoluteUri);
            json.WriteBase64String("initData", playlist.InitData);
            json.WriteNumber("duration", playlist.Duration);
            json.WriteStartArray("segments");
            foreach (var segment in playlist.Segments)
            {
                if (json.BytesCommitted + json.BytesPending > 8 * 1024 * 1024) throw new InvalidDataException();
                json.WriteStartObject();
                json.WriteString("url", segment.Uri.AbsoluteUri);
                json.WriteNumber("start", segment.Start);
                json.WriteNumber("duration", segment.Duration);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private static string Guard(string origin) =>
        "if(window===window.top && location.origin===" + BrowserScript.Quote(origin) + ") ";
}
