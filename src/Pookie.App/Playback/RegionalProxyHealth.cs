using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Pookie.Logging;
using Pookie.SoundCloud;

namespace Pookie.App.Playback;

internal enum RegionalUse
{
    /// <summary>Anonymous API availability check</summary>
    Health,
    /// <summary>Recording subscription tier lookup</summary>
    Tier,
    /// <summary>Public profile page retrieval</summary>
    Profile,
    /// <summary>Playback source resolution</summary>
    Playback
}

// Only fingerprints are persisted. A catalog, never the history file, supplies destinations.
internal sealed partial class RegionalProxyHealth(TimeProvider clock, string? directory)
{
    internal sealed record Sample(DateTimeOffset Updated, DateTimeOffset Success, double Latency, double Jitter,
        double Reliability, int Failures, string Outcome, DateTimeOffset Retry, RegionalUse LastUse,
        DateTimeOffset Tier, DateTimeOffset Profile, DateTimeOffset Playback);
    [JsonSerializable(typeof(Dictionary<string, Sample>))]
    private sealed partial class CacheJson : JsonSerializerContext;

    private readonly Dictionary<Uri, Sample> current = [];
    private readonly Dictionary<string, Sample> history = [];
    private readonly string? path = directory == null ? null : Path.Combine(directory, "regional-health.json");
    private readonly Lock sync = new();
    private readonly SemaphoreSlim writer = new(1, 1);
    private bool dirty;
    private int scheduled;
    private static string Key(Uri uri) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));
    internal static string Label(Uri uri) => Key(uri)[..12];

    internal async Task LoadAsync(CancellationToken token)
    {
        if (path == null) return;
        try
        {
            if (new FileInfo(path) is not { Exists: true, Length: <= 524288 }) return;
            var bytes = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
            var records = JsonSerializer.Deserialize(bytes, CacheJson.Default.DictionaryStringSample);
            var now = clock.GetUtcNow();
            if (records == null) return;
            lock (sync)
                foreach (var (key, value) in records.Take(512))
                    if (key.Length == 64 && key.All(char.IsAsciiHexDigit) && value != null &&
                        value.Updated <= now && now - value.Updated < TimeSpan.FromDays(7) &&
                        value.Failures is >= 0 and <= 16 && value.Reliability is >= 0 and <= 1 &&
                        value.Latency >= 0 && value.Jitter >= 0 && value.Success <= now && value.Retry <= now.AddHours(1))
                        history[key] = value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { Report(ex); }
    }

    private void ScheduleSave()
    {
        if (path == null || Interlocked.Exchange(ref scheduled, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            Volatile.Write(ref scheduled, 0);
            await SaveAsync(CancellationToken.None).ConfigureAwait(false);
        });
    }

    internal async Task SaveAsync(CancellationToken token)
    {
        if (path == null) return;
        await writer.WaitAsync(token).ConfigureAwait(false);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Dictionary<string, Sample> snapshot;
            lock (sync)
            {
                if (!dirty) return;
                snapshot = history.Where(p => clock.GetUtcNow() - p.Value.Updated < TimeSpan.FromDays(7))
                    .OrderByDescending(p => p.Value.Updated).Take(512).ToDictionary();
                dirty = false;
            }
            Directory.CreateDirectory(directory!);
            try
            {
                await File.WriteAllBytesAsync(temp, JsonSerializer.SerializeToUtf8Bytes(snapshot, CacheJson.Default.DictionaryStringSample), token).ConfigureAwait(false);
                File.Move(temp, path, true);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (sync) dirty = true;
            Report(ex);
        }
        finally { writer.Release(); }
    }

    private static void Report(Exception ex) =>
        AppLog.For("Pookie.RegionalPlayback").Debug("Статистика подключений недоступна: {ErrorType}", ex.GetType().Name);

    internal void Match(IReadOnlyList<RegionalProxyEndpoint> list)
    {
        lock (sync)
        {
            if (history.Count == 0) return;
            foreach (var endpoint in list)
                if (endpoint.Address.UserInfo.Length == 0 && history.TryGetValue(Key(endpoint.Address), out var sample))
                    current.TryAdd(endpoint.Address, sample);
        }
    }

    internal static string Outcome(Exception ex) => ex switch
    {
        SoundCloudException { TrackUnavailable: true } => "restricted",
        SoundCloudException { StatusCode: 429 } or HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests } => "limited",
        SoundCloudException { StatusCode: >= 500 } or HttpRequestException { StatusCode: >= System.Net.HttpStatusCode.InternalServerError } => "server",
        OperationCanceledException or TimeoutException => "timeout",
        HttpRequestException { InnerException: SocketException { SocketErrorCode: SocketError.ConnectionRefused } } => "refused",
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => "tls",
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => "dns",
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.ProxyAuthenticationRequired } => "denied",
        HttpRequestException { StatusCode: not null } or SoundCloudException => "api",
        JsonException => "response",
        _ => "connection"
    };

    internal void Observe(Uri uri, RegionalUse use, TimeSpan elapsed, string outcome)
    {
        if (outcome is "restricted" or "limited" or "server" or "api" or "miss") return;
        lock (sync)
        {
            var now = clock.GetUtcNow();
            current.TryGetValue(uri, out var old);
            var success = outcome == "ok";
            var failures = success ? 0 : Math.Min(16, (old?.Failures ?? 0) + 1);
            var cooldown = success ? 0 : Math.Min(1800, (outcome == "refused" ? 120 : 30) << (failures - 1));
            var ms = elapsed.TotalMilliseconds;
            var latency = old?.Latency ?? 0;
            var jitter = old?.Jitter ?? 0;
            if (success)
            {
                jitter = latency == 0 ? 0 : .7 * jitter + .3 * Math.Abs(ms - latency);
                latency = latency == 0 ? ms : .7 * latency + .3 * ms;
            }
            var value = new Sample(now, success ? now : old?.Success ?? default, latency, jitter,
                .7 * (old?.Reliability ?? .5) + (success ? .3 : 0), failures, outcome, now.AddSeconds(cooldown), use,
                success && use == RegionalUse.Tier ? now : old?.Tier ?? default,
                success && use == RegionalUse.Profile ? now : old?.Profile ?? default,
                success && use == RegionalUse.Playback ? now : old?.Playback ?? default);
            if (current.Count >= 1024) current.Remove(current.MinBy(p => p.Value.Updated).Key);
            current[uri] = value;
            if (path == null || uri.UserInfo.Length != 0) return;
            var key = Key(uri);
            if (history.Count >= 512 && !history.ContainsKey(key)) history.Remove(history.MinBy(p => p.Value.Updated).Key);
            history[key] = value;
            dirty = true;
            ScheduleSave();
        }
    }

    internal bool Ready(Uri address)
    {
        lock (sync) return current.TryGetValue(address, out var item) && item.Failures == 0 &&
            clock.GetUtcNow() - item.Success < TimeSpan.FromMinutes(10);
    }

    internal void NetworkChanged()
    {
        lock (sync)
        {
            current.Clear();
            history.Clear();
            dirty = true;
            ScheduleSave();
        }
    }

    internal (HashSet<Uri> Cooling, Dictionary<Uri, double> Rank) Snapshot(RegionalUse use)
    {
        var now = clock.GetUtcNow();
        var cooling = new HashSet<Uri>();
        var rank = new Dictionary<Uri, double>();
        lock (sync)
        {
            foreach (var (uri, sample) in current)
            {
                if (sample.Retry > now) { cooling.Add(uri); continue; }
                if (now - sample.Updated >= TimeSpan.FromDays(7)) continue;
                var relevant = use switch
                {
                    RegionalUse.Playback => sample.Playback,
                    RegionalUse.Profile => sample.Profile,
                    RegionalUse.Tier => sample.Tier,
                    _ => sample.Success
                };
                var score = (sample.Reliability - .5) * 4 - Math.Min(1, (sample.Latency + sample.Jitter) / 4000);
                if (now - sample.Success < TimeSpan.FromMinutes(10)) score += 2;
                if (now - relevant < TimeSpan.FromMinutes(10)) score += 2;
                rank[uri] = score * Math.Exp(-(now - sample.Updated).TotalHours / 24);
            }
        }
        return (cooling, rank);
    }
}
