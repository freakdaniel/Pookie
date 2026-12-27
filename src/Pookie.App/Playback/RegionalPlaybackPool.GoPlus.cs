using System.Text.Json;
using Pookie.Localization;

namespace Pookie.App.Playback;

internal sealed partial class RegionalPlaybackPool
{
    // The overview reads uploads and activity concurrently. Keep one idle connection per page reader.
    private readonly List<(Uri Proxy, string ClientId, RegionalPlaybackSource Source)> idleProfiles = [];

    // Metadata requests have their own route history and never take a playback slot.
    internal async Task<long[]> CheckGoPlusAsync(long[] ids, CancellationToken cancellationToken)
    {
        var remaining = ids.ToHashSet();
        var confirmed = new HashSet<long>();
        var received = false;
        await RunMetadataAsync(async (regional, token) =>
        {
            long[] batch;
            lock (remaining) batch = remaining.ToArray();
            // Reuse a working TLS connection across the page instead of racing proxies per chunk.
            var useful = false;
            foreach (var chunk in batch.Chunk(50))
            {
                var (paid, free) = await regional.GetTiersAsync(chunk, token).ConfigureAwait(false);
                if (paid.Length + free.Length == 0) continue;
                useful = true;
                lock (remaining)
                {
                    confirmed.UnionWith(paid);
                    remaining.ExceptWith(paid);
                    remaining.ExceptWith(free);
                    received = true;
                }
            }
            if (!useful) return MetadataResult.Miss;
            lock (remaining) return remaining.Count == 0 ? MetadataResult.Complete : MetadataResult.Partial;
        }, cancellationToken).ConfigureAwait(false);
        if (!received) throw new HttpRequestException(UiText.Get("audio.region.poolUnavailable"));
        return ids.Where(confirmed.Contains).ToArray();
    }

    internal async Task<JsonElement?> GetProfilePageAsync(Uri uri, int visible, CancellationToken cancellationToken)
    {
        var gate = new object();
        JsonElement? best = null;
        var received = false;
        await RunMetadataAsync(async (regional, token) =>
        {
            using var document = await regional.GetMetadataAsync(uri, token).ConfigureAwait(false);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("collection", out var rows) ||
                rows.ValueKind != JsonValueKind.Array) throw new JsonException();
            var count = rows.GetArrayLength();
            lock (gate)
            {
                received = true;
                if (count <= visible) return MetadataResult.Miss;
                best = root.Clone();
                visible = count;
            }
            return count >= 30 || !root.TryGetProperty("next_href", out var next) || next.ValueKind != JsonValueKind.String
                ? MetadataResult.Complete : MetadataResult.Partial;
        }, cancellationToken, profile: true).ConfigureAwait(false);
        if (!received) throw new HttpRequestException(UiText.Get("audio.region.poolUnavailable"));
        return best;
    }

    private enum MetadataResult
    {
        /// <summary>No additional metadata was available on this route</summary>
        Miss,
        /// <summary>Allow other pending routes a short time to supply missing rows</summary>
        Partial,
        /// <summary>The request is satisfied and other attempts can stop</summary>
        Complete
    }

    private RegionalPlaybackSource? TakeProfileConnection(Uri proxy, string clientId)
    {
        lock (tierRoutes)
        {
            var index = idleProfiles.FindIndex(c => c.Proxy == proxy && c.ClientId == clientId);
            if (index < 0) return null;
            var source = idleProfiles[index].Source;
            idleProfiles.RemoveAt(index);
            return source;
        }
    }

    private void ReturnProfileConnection(Uri proxy, string clientId, RegionalPlaybackSource source)
    {
        lock (tierRoutes)
        {
            if (lifetime.IsCancellationRequested) { source.Dispose(); return; }
            if (idleProfiles.Count == 2)
            {
                idleProfiles[0].Source.Dispose();
                idleProfiles.RemoveAt(0);
            }
            idleProfiles.Add((proxy, clientId, source));
        }
    }

    private async Task RunMetadataAsync(Func<RegionalPlaybackSource, CancellationToken, Task<MetadataResult>> probe,
        CancellationToken cancellationToken, bool profile = false)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(profile ? 8 : 5));
        using var race = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        try
        {
            var list = LoadRoutesAsync(candidates, deadline.Token);
            var verified = tierCatalog == null ? Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>([])
                : LoadRoutesAsync(tierCatalog.GetAsync, deadline.Token);
            var client = GetPublicClientIdAsync(deadline.Token);
            await Task.WhenAll(list, verified, client).ConfigureAwait(false);
            var catalog = (await verified.ConfigureAwait(false)).Concat(await list.ConfigureAwait(false))
                .Where(p => SupportsGoPlus(p.Country)).DistinctBy(p => p.Address).ToArray();
            var clientId = await client.ConfigureAwait(false);
            RegionalProxyEndpoint[] endpoints;
            Uri? warm;
            lock (tierRoutes)
            {
                endpoints = tierRoutes.Order(catalog, 0).List.OrderByDescending(p => p.Address == lastTierProxy).ToArray();
                warm = profile ? endpoints.FirstOrDefault(p => idleProfiles.Any(c => c.Proxy == p.Address && c.ClientId == clientId))?.Address : null;
                if (warm != null) endpoints = endpoints.OrderByDescending(p => p.Address == warm).ToArray();
            }

            var headStart = warm == null ? Task.CompletedTask : Task.Delay(500, race.Token);
            var options = new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = race.Token };
            await Parallel.ForEachAsync(endpoints, options, async (endpoint, token) =>
            {
                if (endpoint.Address != warm) await headStart.ConfigureAwait(false);
                await tierSlots.WaitAsync(token).ConfigureAwait(false);
                IDisposable? source = profile ? TakeProfileConnection(endpoint.Address, clientId) : null;
                var reused = source != null;
                try
                {
                    using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
                    attempt.CancelAfter(TimeSpan.FromSeconds(profile ? 5 : 4));
                    source ??= createSource(endpoint.Address, clientId) as IDisposable;
                    if (source is not RegionalPlaybackSource regional) return;
                    var result = await probe(regional, attempt.Token).ConfigureAwait(false);
                    if (result == MetadataResult.Miss) return;
                    lock (tierRoutes) lastTierProxy = endpoint.Address;
                    if (profile)
                    {
                        ReturnProfileConnection(endpoint.Address, clientId, regional);
                        source = null;
                    }
                    if (result == MetadataResult.Complete || reused) race.Cancel();
                    else race.CancelAfter(TimeSpan.FromMilliseconds(350));
                }
                catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or JsonException)
                {
                    // A stale keep-alive connection is not evidence that the route is down.
                    if (token.IsCancellationRequested || reused) return;
                    lock (tierRoutes)
                    {
                        if (idleProfiles.Any(c => c.Proxy == endpoint.Address)) return;
                        tierRoutes.Reject(0, endpoint.Address, false);
                        if (lastTierProxy == endpoint.Address) lastTierProxy = null;
                    }
                }
                finally { source?.Dispose(); tierSlots.Release(); }
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (race.IsCancellationRequested) { }
        cancellationToken.ThrowIfCancellationRequested();
        lifetime.Token.ThrowIfCancellationRequested();
    }

    // A slow feed must leave time for the exits supplied by the other one.
    private static async Task<IReadOnlyList<RegionalProxyEndpoint>> LoadRoutesAsync(
        Func<CancellationToken, Task<IReadOnlyList<RegionalProxyEndpoint>>> load, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMilliseconds(1500));
        try { return await load(limit.Token).ConfigureAwait(false); }
        catch (Exception e) when (e is HttpRequestException or IOException || e is OperationCanceledException && !token.IsCancellationRequested)
        {
            return [];
        }
    }

    // An empty country denotes a configured proxy or a maintained relay.
    private static bool SupportsGoPlus(string country) => country is "" or "NL" or "US" or "GB" or "DE" or "FR" or "IE"
        or "CA" or "MX" or "AU" or "NZ" or "IT" or "ES" or "BE" or "CH" or "PT" or "AT" or "SE" or "DK" or "FI"
        or "PR" or "AS" or "GU" or "MP" or "VI" or "GG" or "JE" or "IM" or "GP" or "MQ" or "RE";
}
