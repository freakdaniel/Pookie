using System.Text.Json;
using Pookie.App.Browser;
using Pookie.SoundCloud;

// Drive the actual WebView bridge from the Node VM without requiring an OS window.
if (args is ["manifest", var source])
{
    Console.WriteLine(BrowserRequestBridge.PrepareManifest(Console.In.ReadToEnd(), source));
    return;
}

const string origin = "https://soundcloud.com";
const string pairing = "fixture";
var bridge = new BrowserRequestBridge();
var inputJson = new SoundCloudJson(new JsonSerializerOptions(SoundCloudJson.Default.Options)
{
    UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
});
Console.WriteLine(JsonSerializer.Serialize(bridge.Install(null, origin, false)));
while (Console.ReadLine() is { } line)
{
    using var input = JsonDocument.Parse(line);
    var root = input.RootElement;
    string? script = null;
    if (root.TryGetProperty("command", out var value))
    {
        if (ParseCommand(value.GetRawText()) is { } command)
            script = bridge.Dispatch(command, origin);
    }
    else
    {
        var message = BrowserRequestProtocol.Parse(root.GetProperty("message").GetRawText(), origin, origin, pairing)
            ?? throw new InvalidDataException("Invalid fixture message.");
        bridge.Handle(message, origin, out script);
    }
    Console.WriteLine(JsonSerializer.Serialize(script));
}

BrowserRequestCommand? ParseCommand(string line)
{
    if (line.Length > BrowserRequestCommand.MaxLength) return null;
    try
    {
        var command = JsonSerializer.Deserialize(line, inputJson.BrowserRequestCommand);
        return command?.IsValid() == true ? command : null;
    }
    catch (JsonException) { return null; }
}
