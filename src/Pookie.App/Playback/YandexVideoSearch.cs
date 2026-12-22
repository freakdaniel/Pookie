using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Pookie.Logging;

namespace Pookie.App.Playback;

// Only the anonymous HTTPS search can use a regional connection. The catalog
// is shared with SoundCloud, but the useful countries and healthy exits differ.
internal sealed partial class YandexVideoSearch(
    Func<CancellationToken, Task<IReadOnlyList<RegionalProxyEndpoint>>>? candidates = null,
    Func<Uri, HttpMessageHandler>? handler = null,
    CancellationToken lifetime = default)
{
    private readonly ConcurrentDictionary<Uri, long> failed = new();
    private sealed record Preferred(RegionalProxyEndpoint Endpoint, HttpClient Client, long Expires);
    private Preferred? preferred;
    private long regionRetryAt, serviceRetryAt;
    internal event Action<string, int>? Attempted;

    internal bool RegionUnavailable => Environment.TickCount64 < Volatile.Read(ref regionRetryAt);
    internal bool CanRetryRegion => RegionUnavailable && !BackingOff && !failed.IsEmpty && !lifetime.IsCancellationRequested;
    internal void CloseConnection() => Interlocked.Exchange(ref preferred, null)?.Client.Dispose();

    internal bool ResetRegion()
    {
        if (Interlocked.Exchange(ref regionRetryAt, 0) == 0) return false;
        CloseConnection();
        warmRoutes = null;
        failed.Clear();
        return true;
    }
    private bool BackingOff => Environment.TickCount64 < Volatile.Read(ref serviceRetryAt);

    private static string SearchUrl(string query) =>
        $"https://api.music.yandex.net/search?text={Uri.EscapeDataString(query)}&type=track&page=0&nocorrect=true";

    private HttpClient Open(RegionalProxyEndpoint endpoint) =>
        new(handler?.Invoke(endpoint.Address) ?? RegionalProxyEndpoint.CreateHandler(endpoint.Address))
            { DefaultRequestVersion = HttpVersion.Version20 };

    internal async Task<JsonDocument?> FindAsync(HttpClient primary, string query, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (BackingOff) return null;
        var url = SearchUrl(query);
        if (!RegionUnavailable)
        {
            var direct = await RequestAsync(primary, url, null, token).ConfigureAwait(false);
            if (direct != null || !RegionUnavailable) return direct;
        }
        if (candidates == null || BackingOff) return null;

        using var race = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime);
        race.CancelAfter(TimeSpan.FromSeconds(9));
        JsonDocument? winner = null;
        try
        {
            // Transfer ownership while in use so a network change cannot
            // dispose the transport underneath an in-flight lookup.
            var recent = Interlocked.Exchange(ref preferred, null);
            if (recent != null)
            {
                if (Environment.TickCount64 < recent.Expires)
                    await TryAsync(recent.Endpoint, recent).ConfigureAwait(false);
                else recent.Client.Dispose();
            }
            if (winner == null && !BackingOff)
            {
                race.Token.ThrowIfCancellationRequested();
                var list = await candidates(race.Token).ConfigureAwait(false);
                var queue = new ConcurrentQueue<RegionalProxyEndpoint>(Order(list));
                async Task WorkerAsync()
                {
                    while (!race.IsCancellationRequested && !BackingOff && queue.TryDequeue(out var endpoint))
                        await TryAsync(endpoint).ConfigureAwait(false);
                }
                await Task.WhenAll(Enumerable.Range(0, Math.Min(4, queue.Count)).Select(_ => WorkerAsync())).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            return winner;
        }
        catch (OperationCanceledException)
        {
            winner?.Dispose();
            token.ThrowIfCancellationRequested();
            return null;
        }

        async Task TryAsync(RegionalProxyEndpoint endpoint, Preferred? existing = null)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(race.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            var client = existing?.Client ?? Open(endpoint);
            var keep = false;
            try
            {
                var result = await RequestAsync(client, url, endpoint, timeout.Token).ConfigureAwait(false);
                if (result != null)
                {
                    if (Interlocked.CompareExchange(ref winner, result, null) != null) { result.Dispose(); return; }
                    var route = existing ?? new Preferred(endpoint, client, Environment.TickCount64 + 600_000);
                    keep = true;
                    Interlocked.Exchange(ref preferred, route)?.Client.Dispose();
                    if (lifetime.IsCancellationRequested || !RegionUnavailable) CloseConnection();
                    race.Cancel();
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                if (race.IsCancellationRequested) return;
                Attempted?.Invoke(endpoint.Country, -1);
            }
            finally { if (!keep) client.Dispose(); }
            if (!race.IsCancellationRequested && !BackingOff)
                failed.TryAdd(endpoint.Address, Environment.TickCount64 + 120_000);
        }
    }

    // Interleave countries. Fast exits in one network can all be unreachable
    // from a VPN. An empty country denotes a fixed user-supplied proxy only.
    private IEnumerable<RegionalProxyEndpoint> Order(IReadOnlyList<RegionalProxyEndpoint> list)
    {
        var now = Environment.TickCount64;
        foreach (var item in failed)
            if (item.Value <= now) failed.TryRemove(item);
        var warm = warmRoutes;
        var eligible = list.Where(p => !p.MaintainedRelay && !failed.ContainsKey(p.Address) && p.Country is
                "" or "RU" or "BY" or "KZ" or "AM" or "AZ" or "GE" or "MD" or "KG" or "TJ" or "TM" or "MN" or "UZ").ToArray();
        var ranked = warm != null && now < warm.Expires
            ? warm.Addresses.Join(eligible, uri => uri, p => p.Address, (_, p) => p) : [];
        var diverse = eligible.GroupBy(p => p.Country)
            .SelectMany(group => group.OrderBy(p => p.Address.Scheme == "https").ThenBy(p => p.LatencyMs)
                .Select((endpoint, index) => (endpoint, index)))
            .OrderBy(p => p.index + (p.endpoint.Country is "" or "RU" or "KG" or "KZ" or "BY" ? 0 : 1))
            .ThenBy(p => p.endpoint.LatencyMs)
            .Select(p => p.endpoint);
        return ranked.Concat(diverse).DistinctBy(p => p.Address.Host).Take(12);
    }

    private async Task<JsonDocument?> RequestAsync(HttpClient client, string url, RegionalProxyEndpoint? endpoint, CancellationToken token)
    {
        try
        {
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (endpoint != null) Attempted?.Invoke(endpoint.Country, (int)response.StatusCode);
            if ((!response.IsSuccessStatusCode && response.Headers.RetryAfter != null) ||
                response.StatusCode is HttpStatusCode.UnavailableForLegalReasons or HttpStatusCode.Forbidden
                or HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter;
                var delay = retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromMinutes(15);
                var seconds = Math.Clamp(delay.TotalSeconds, 1, 86400);
                var until = Environment.TickCount64 + (long)(seconds * 1000);
                // One exit can return 403 while another returns valid metadata
                // for this very request. Do not poison the successful connection.
                if (endpoint != null && retry == null &&
                    response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.UnavailableForLegalReasons)
                    failed[endpoint.Address] = until;
                else if (response.StatusCode == HttpStatusCode.UnavailableForLegalReasons && retry == null)
                    Volatile.Write(ref regionRetryAt, until);
                else Volatile.Write(ref serviceRetryAt, until);
                AppLog.For("Pookie.Canvas").Debug("Поиск видеошотов Яндекса HTTP {Status}, региональный запрос {Regional}",
                    (int)response.StatusCode, endpoint != null);
                return null;
            }
            if (!response.IsSuccessStatusCode) return null;
            await response.Content.LoadIntoBufferAsync(2 * 1024 * 1024, token).ConfigureAwait(false);
            var data = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
            if (data.RootElement.ValueKind == JsonValueKind.Object && data.RootElement.TryGetProperty("result", out var result) &&
                result.ValueKind == JsonValueKind.Object) return data;
            data.Dispose();
        }
        catch (Exception error) when (error is JsonException or IOException or HttpRequestException)
        {
            if (endpoint != null && !token.IsCancellationRequested) Attempted?.Invoke(endpoint.Country, 0);
        }
        return null;
    }
}
