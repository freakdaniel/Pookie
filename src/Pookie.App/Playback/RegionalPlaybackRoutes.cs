using System.Net;
using System.Security.Cryptography;
using System.Text;
using Pookie.Logging;

namespace Pookie.App.Playback;

// Playback preferences require a full stream. General health only ranks the remaining routes.
internal sealed class RegionalPlaybackRoutes(TimeProvider clock, string? directory, RegionalProxyHealth health)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Retry = TimeSpan.FromMinutes(2);
    private readonly Dictionary<Uri, (RegionalProxyEndpoint Endpoint, DateTimeOffset Until, int LeadMs)> healthy = [];
    private readonly Dictionary<long, (Uri Address, DateTimeOffset Until)> preferred = [];
    private readonly Dictionary<(long Track, Uri Address), DateTimeOffset> restricted = [];
    private readonly string? path = directory == null ? null : Path.Combine(directory, "regional-stream-route");
    private bool restored;
    private Uri? saved;

    internal void Reset()
    {
        healthy.Clear();
        preferred.Clear();
        restricted.Clear();
        restored = true;
        saved = null;
    }

    internal async Task RestoreAsync(IReadOnlyList<RegionalProxyEndpoint> list, CancellationToken token)
    {
        if (restored || path == null || list.Count == 0) return;
        try
        {
            // The cache can only reorder addresses independently discovered by
            // this run. Never accept a destination, track ID or credentials from disk.
            if (new FileInfo(path) is { Exists: true, Length: 40 })
            {
                var bytes = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
                var now = clock.GetUtcNow();
                if (bytes.Length == 40)
                {
                    var written = BitConverter.ToInt64(bytes);
                    if (written <= now.UtcTicks && written > (now - Lifetime).UtcTicks)
                    {
                        foreach (var endpoint in list)
                        {
                            if (endpoint.Address.UserInfo.Length != 0 ||
                                !bytes.AsSpan(8).SequenceEqual(Fingerprint(endpoint.Address))) continue;
                            saved = endpoint.Address;
                            healthy[saved] = (endpoint, new DateTimeOffset(written, TimeSpan.Zero) + Lifetime, 350);
                            break;
                        }
                    }
                }
            }
            restored = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Report(error); }
    }

    internal (RegionalProxyEndpoint[] List, int LeadMs) Order(IReadOnlyList<RegionalProxyEndpoint> list, long track, RegionalUse use = RegionalUse.Playback)
    {
        var now = clock.GetUtcNow();
        foreach (var (key, value) in healthy) if (value.Until <= now) healthy.Remove(key);
        foreach (var (key, value) in preferred) if (value.Until <= now) preferred.Remove(key);
        var (cooling, rank) = health.Snapshot(use);
        foreach (var (key, until) in restricted) if (until <= now) restricted.Remove(key);

        bool Available(RegionalProxyEndpoint endpoint) =>
            !cooling.Contains(endpoint.Address) && !restricted.ContainsKey((track, endpoint.Address));
        preferred.TryGetValue(track, out var hint);
        var warm = healthy.Values.Where(item => Available(item.Endpoint))
            .OrderByDescending(item => item.Endpoint.Address == hint.Address)
            .ThenByDescending(item => item.Until).Select(item => item.Endpoint);
        // Keep the last working exit through a temporary feed outage. Rotate
        // countries before a second subnet, and keep same-subnet backups last.
        var candidates = list.Where(Available).OrderByDescending(p => p.MaintainedRelay)
            .ThenBy(p => p.Address.Scheme == "https").ThenBy(p => p.LatencyMs).ToArray();
        var diverse = candidates.GroupBy(p => p.Country)
            .SelectMany(group => group.DistinctBy(p => Network(p.Address))
                .Select((endpoint, index) => (endpoint, index)))
            .OrderBy(item => item.index).ThenBy(item => CountryPriority(item.endpoint.Country))
            .ThenBy(item => item.endpoint.LatencyMs).Select(item => item.endpoint);
        var verified = candidates.Where(p => p.VerifiedUptime.HasValue)
            .OrderByDescending(p => p.VerifiedUptime).ThenBy(p => p.LatencyMs);
        // Keep room for independent feeds even when one feed lists hundreds of verified proxies.
        // Preserve the first four reliability-ranked metadata candidates on cold starts.
        var initial = use is RegionalUse.Tier or RegionalUse.Profile ? verified.Take(4) : [];
        var mixed = verified.Zip(diverse, (a, b) => new[] { a, b }).SelectMany(pair => pair);
        var proven = candidates.Where(p => rank.GetValueOrDefault(p.Address) > 0)
            .OrderByDescending(p => rank[p.Address]);
        var result = warm.Concat(proven).Concat(candidates.Where(p => p.MaintainedRelay))
            .Concat(initial).Concat(mixed).Concat(verified).Concat(diverse).Concat(candidates)
            .DistinctBy(endpoint => endpoint.Address).Take(24).ToArray();
        return (result, result.Length > 0 && healthy.TryGetValue(result[0].Address, out var first) ? first.LeadMs : 0);
    }

    private static string Network(Uri address)
    {
        if (!IPAddress.TryParse(address.Host, out var ip)) return address.Host;
        var bytes = ip.GetAddressBytes();
        return Convert.ToHexString(bytes.AsSpan(0, bytes.Length == 4 ? 3 : 6));
    }

    private static int CountryPriority(string country) => country switch
    {
        "SE" or "FI" or "NO" or "DK" => 0,
        "NL" or "DE" or "GB" or "US" or "FR" => 1,
        _ => 2
    };

    internal void Reject(long track, Uri address, bool trackOnly)
    {
        var now = clock.GetUtcNow();
        if (trackOnly)
        {
            if (restricted.Count >= 1024) restricted.Remove(restricted.MinBy(p => p.Value).Key);
            restricted[(track, address)] = now + Retry;
            if (preferred.TryGetValue(track, out var item) && item.Address == address) preferred.Remove(track);
            return;
        }

        healthy.Remove(address);
        foreach (var (key, value) in preferred) if (value.Address == address) preferred.Remove(key);
        if (saved != address || path == null) return;
        saved = null;
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Report(error); }
    }

    internal async Task RememberAsync(long track, RegionalProxyEndpoint endpoint, TimeSpan elapsed, CancellationToken token)
    {
        var now = clock.GetUtcNow();
        var address = endpoint.Address;
        if (preferred.Count >= 128 && !preferred.ContainsKey(track)) preferred.Remove(preferred.MinBy(p => p.Value.Until).Key);
        preferred[track] = (address, now + Lifetime);
        healthy[address] = (endpoint, now + Lifetime, (int)Math.Clamp(elapsed.TotalMilliseconds * .5, 150, 500));
        if (path == null || address.UserInfo.Length != 0) return;
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory!);
            try
            {
                byte[] bytes = [.. BitConverter.GetBytes(now.UtcTicks), .. Fingerprint(address)];
                await File.WriteAllBytesAsync(temp, bytes, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                File.Move(temp, path, overwrite: true);
                saved = address;
            }
            finally { File.Delete(temp); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Report(error); }
    }

    private static byte[] Fingerprint(Uri address) => SHA256.HashData(Encoding.UTF8.GetBytes(address.AbsoluteUri));

    private static void Report(Exception error) =>
        AppLog.For("Pookie.RegionalPlayback").Debug("Кеш регионального подключения недоступен: {ErrorType}", error.GetType().Name);
}
