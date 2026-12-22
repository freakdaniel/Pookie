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
Console.WriteLine(JsonSerializer.Serialize(bridge.Install(null, origin, false)));
while (Console.ReadLine() is { } line)
{
    using var input = JsonDocument.Parse(line);
    var root = input.RootElement;
    string? script = null;
    if (root.TryGetProperty("command", out var value))
    {
        if (BrowserRequestBridge.ParseCommand(value.GetRawText()) is { } command)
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
