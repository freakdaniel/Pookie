using Pookie.Localization;

namespace Pookie.App.Playback;

internal sealed partial class RegionalPlaybackPool
{
    // Metadata requests have their own route history and never take a playback slot.
    internal async Task<long[]> CheckGoPlusAsync(long[] ids, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var remaining = ids.ToHashSet();
        var confirmed = new HashSet<long>();
        var received = false;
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
            lock (tierRoutes)
                endpoints = tierRoutes.Order(catalog, 0).List.OrderByDescending(p => p.Address == lastTierProxy).ToArray();

            var options = new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = race.Token };
            await Parallel.ForEachAsync(endpoints, options, async (endpoint, token) =>
            {
                await tierSlots.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    long[] batch;
                    lock (remaining) batch = remaining.ToArray();
                    if (batch.Length == 0) return;
                    using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
                    attempt.CancelAfter(TimeSpan.FromSeconds(4));
                    using var source = createSource(endpoint.Address, clientId) as IDisposable;
                    if (source is not RegionalPlaybackSource regional) return;
                    // Reuse a working TLS connection across the page instead of racing proxies per chunk.
                    var useful = false;
                    foreach (var chunk in batch.Chunk(50))
                    {
                        var (paid, free) = await regional.GetTiersAsync(chunk, attempt.Token).ConfigureAwait(false);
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
                    if (!useful) return;
                    lock (tierRoutes) lastTierProxy = endpoint.Address;
                    bool complete;
                    lock (remaining) complete = remaining.Count == 0;
                    if (complete) race.Cancel();
                    else race.CancelAfter(TimeSpan.FromMilliseconds(350));
                }
                catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or System.Text.Json.JsonException)
                {
                    if (token.IsCancellationRequested) return;
                    lock (tierRoutes)
                    {
                        tierRoutes.Reject(0, endpoint.Address, false);
                        if (lastTierProxy == endpoint.Address) lastTierProxy = null;
                    }
                }
                finally { tierSlots.Release(); }
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (race.IsCancellationRequested) { }
        cancellationToken.ThrowIfCancellationRequested();
        lifetime.Token.ThrowIfCancellationRequested();
        if (!received) throw new HttpRequestException(UiText.Get("audio.region.poolUnavailable"));
        return ids.Where(confirmed.Contains).ToArray();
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
