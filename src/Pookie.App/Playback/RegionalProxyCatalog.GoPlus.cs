using System.Net;
using System.Text.Json;

namespace Pookie.App.Playback;

internal sealed partial class RegionalProxyCatalog
{
    internal static readonly Uri VerifiedFeed = new("https://raw.githubusercontent.com/maximilianfeix/free-proxy-list/main/proxies.json");

    // https describes the destination handshake, not the transport to the proxy.
    internal static IReadOnlyList<RegionalProxyEndpoint> ParseVerified(ReadOnlyMemory<byte> bytes)
    {
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
        if (json.RootElement.ValueKind != JsonValueKind.Array) return [];
        var result = new List<RegionalProxyEndpoint>();
        foreach (var row in json.RootElement.EnumerateArray().Take(16384))
        {
            if (row.ValueKind != JsonValueKind.Object ||
                !row.TryGetProperty("https", out var tls) || tls.ValueKind != JsonValueKind.True ||
                Text("ptype") is not ("socks5" or "http") ||
                Text("country") is not { Length: 2 } country ||
                !country.All(char.IsAsciiLetter) || Text("proxy") is not { } address ||
                !IPEndPoint.TryParse(address, out var endpoint) || endpoint.Port == 0 || !IsPublicAddress(endpoint.Address)) continue;
            var uri = new UriBuilder(Text("ptype"), endpoint.Address.ToString(), endpoint.Port).Uri;
            result.Add(new(uri, country.ToUpperInvariant(), Number("latency", 60000), VerifiedUptime: Number("uptime_7d", 100)));

            string? Text(string name) => row.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String
                ? field.GetString() : null;
            double Number(string name, double max) => row.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.Number &&
                field.TryGetDouble(out var value) && value >= 0 && value <= max ? value : 0;
        }
        return result.DistinctBy(p => p.Address).ToArray();
    }
}
