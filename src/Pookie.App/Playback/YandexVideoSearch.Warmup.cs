using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Pookie.Logging;

namespace Pookie.App.Playback;

internal sealed partial class YandexVideoSearch
{
    private sealed record Routes(Uri[] Addresses, long Expires);
    private volatile Routes? warmRoutes;
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(10);

    internal async Task MonitorAsync(HttpClient primary, string directory)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), lifetime).ConfigureAwait(false);
            while (!lifetime.IsCancellationRequested)
            {
                try { await WarmAsync(primary, directory).ConfigureAwait(false); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or HttpRequestException ||
                    error is OperationCanceledException && !lifetime.IsCancellationRequested)
                {
                    AppLog.For("Pookie.Canvas").Debug("Проверка подключений: {ErrorType}", error.GetType().Name);
                }
                await Task.Delay(RefreshInterval, lifetime).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (lifetime.IsCancellationRequested) { }
    }

    internal async Task WarmAsync(HttpClient primary, string directory)
    {
        if (candidates == null || BackingOff) return;
        // Never send a listening history or account data to test regional availability.
        var url = SearchUrl("music");
        if (!RegionUnavailable)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            using var direct = await RequestAsync(primary, url, null, timeout.Token).ConfigureAwait(false);
            if (!RegionUnavailable || BackingOff) return;
        }

        var list = await candidates(lifetime).ConfigureAwait(false);
        var path = Path.Combine(directory, "canvas-routes");
        if (warmRoutes == null) await RestoreAsync(path, list).ConfigureAwait(false);
        var working = new List<Preferred>();
        try
        {
            // Three checks at a time, at most the normal twelve candidates. Publish
            // each batch so a foreground lookup never has to wait for the full pool.
            foreach (var batch in Order(list).Chunk(3))
            {
                if (!RegionUnavailable || BackingOff || working.Count >= 3) break;
                await Task.WhenAll(batch.Select(CheckAsync)).ConfigureAwait(false);
                lifetime.ThrowIfCancellationRequested();
                if (!RegionUnavailable || BackingOff) return;
                working.Sort((a, b) => a.Endpoint.LatencyMs.CompareTo(b.Endpoint.LatencyMs));
                warmRoutes = new(working.Select(p => p.Endpoint.Address).ToArray(), Environment.TickCount64 + 600_000);
            }
            if (working.Count == 0 || !RegionUnavailable || BackingOff) return;
            var best = working[0];
            AppLog.For("Pookie.Canvas").Debug("Доступных подключений для видео: {Count}, лучшее {LatencyMs} мс",
                working.Count, (int)best.Endpoint.LatencyMs);
            var ranked = working.Select(p => p.Endpoint).Where(Cacheable).Select(Fingerprint).ToArray();
            // Transfer the open HTTPS connection only if playback has not already
            // established one. The foreground owns it from this point on.
            var previous = Volatile.Read(ref preferred);
            if ((previous == null || previous.Expires <= Environment.TickCount64) &&
                Interlocked.CompareExchange(ref preferred, best, previous) == previous)
            {
                working.RemoveAt(0);
                previous?.Client.Dispose();
                if (lifetime.IsCancellationRequested || !RegionUnavailable) CloseConnection();
            }
            if (ranked.Length == 0) return;
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllLinesAsync(temp, ranked, lifetime).ConfigureAwait(false);
                lifetime.ThrowIfCancellationRequested();
                File.Move(temp, path, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
        finally { foreach (var item in working) item.Client.Dispose(); }

        async Task CheckAsync(RegionalProxyEndpoint endpoint)
        {
            if (BackingOff || !RegionUnavailable) return;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            var client = Open(endpoint);
            var keep = false;
            try
            {
                var started = Stopwatch.GetTimestamp();
                using var result = await RequestAsync(client, url, endpoint, timeout.Token).ConfigureAwait(false);
                if (result != null)
                {
                    var measured = endpoint with { LatencyMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds };
                    lock (working) working.Add(new(measured, client, Environment.TickCount64 + 600_000));
                    keep = true;
                }
            }
            catch (OperationCanceledException) when (!lifetime.IsCancellationRequested) { }
            finally { if (!keep) client.Dispose(); }
            if (!keep && !BackingOff && RegionUnavailable && endpoint.Country.Length != 0)
                failed.TryAdd(endpoint.Address, Environment.TickCount64 + 120_000);
        }
    }

    private static bool Cacheable(RegionalProxyEndpoint endpoint) =>
        endpoint.Country.Length != 0 && endpoint.Address.UserInfo.Length == 0 && !endpoint.MaintainedRelay;

    private static string Fingerprint(RegionalProxyEndpoint endpoint) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint.Address.AbsoluteUri)));

    private async Task RestoreAsync(string path, IReadOnlyList<RegionalProxyEndpoint> list)
    {
        // Only use the saved order for fresh probes of independently listed exits.
        // No addresses, credentials or search terms are loaded from disk.
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 512) return;
            var age = DateTime.UtcNow - file.LastWriteTimeUtc;
            if (age < TimeSpan.Zero || age >= RefreshInterval) return;
            var hashes = await File.ReadAllLinesAsync(path, lifetime).ConfigureAwait(false);
            var addresses = hashes.Join(list.Where(Cacheable), hash => hash, Fingerprint, (_, p) => p.Address).Take(5).ToArray();
            if (addresses.Length > 0) warmRoutes = new(addresses, Environment.TickCount64 + (long)(RefreshInterval - age).TotalMilliseconds);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
