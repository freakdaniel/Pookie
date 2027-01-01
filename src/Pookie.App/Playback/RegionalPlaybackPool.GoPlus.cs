using Pookie.SoundCloud;
using System.Text.Json;
using Pookie.Localization;
using Pookie.Logging;

namespace Pookie.App.Playback;

internal sealed partial class RegionalPlaybackPool
{
    internal async Task<long[]> CheckGoPlusAsync(long[] ids, CancellationToken cancellationToken) =>
        (await CheckTiersAsync(ids, cancellationToken).ConfigureAwait(false)).Paid;

    internal async Task<(long[] Paid, long[] Free)> CheckTiersAsync(long[] ids, CancellationToken cancellationToken)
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
        AppLog.For("Pookie.RegionalPlayback").Debug("Тарифы: всего {Count}, Go+ {Paid}, неизвестно {Unknown}", ids.Length, confirmed.Count, remaining.Count);
        return (ids.Where(confirmed.Contains).ToArray(), ids.Where(id => !remaining.Contains(id) && !confirmed.Contains(id)).ToArray());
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

    private async Task RunMetadataAsync(Func<RegionalPlaybackSource, CancellationToken, Task<MetadataResult>> probe,
        CancellationToken cancellationToken, bool profile = false)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(profile ? 8 : 5));
        var started = clock.GetTimestamp();
        var use = profile ? RegionalUse.Profile : RegionalUse.Tier;
        Interlocked.Increment(ref activeMetadata);
        try
        {
            await OnNetworkAsync(async token =>
            {
                var (catalog, clientId) = await PrepareAsync(token).ConfigureAwait(false);
                await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
                var eligible = catalog.Where(p => SupportsGoPlus(p.Country)).ToArray();
                var endpoints = tierRoutes.Order(eligible, 0, use).List;
                using var race = CancellationTokenSource.CreateLinkedTokenSource(token);
                var preferred = endpoints.FirstOrDefault(e => health.Ready(e.Address));
                var headStart = preferred == null ? Task.CompletedTask : Task.Delay(250, race.Token);
                var options = new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = race.Token };
                try
                {
                    await Parallel.ForEachAsync(endpoints, options, async (endpoint, stop) =>
                    {
                        if (endpoint != preferred) await headStart.ConfigureAwait(false);
                        await tierSlots.WaitAsync(stop).ConfigureAwait(false);
                        ISoundCloudPlaybackSource? source = null;
                        var begin = clock.GetTimestamp();
                        var reused = false;
                        var ok = false;
                        try
                        {
                            lock (sync) if (retryAfter > clock.GetUtcNow()) return;
                            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(stop);
                            attempt.CancelAfter(TimeSpan.FromSeconds(profile ? 5 : 4));
                            source = Rent(endpoint.Address, clientId, out reused);
                            if (source is not RegionalPlaybackSource regional) return;
                            var result = await probe(regional, attempt.Token).ConfigureAwait(false);
                            ok = true;
                            Record(endpoint, use, begin, reused, stop, useful: result != MetadataResult.Miss);
                            if (result == MetadataResult.Complete) race.Cancel();
                            else if (result == MetadataResult.Partial) race.CancelAfter(TimeSpan.FromMilliseconds(350));
                        }
                        catch (Exception ex) when (Recoverable(ex))
                        {
                            if (!stop.IsCancellationRequested && Record(endpoint, use, begin, reused, stop, ex) == "limited")
                                race.Cancel();
                        }
                        finally
                        {
                            Return(endpoint.Address, clientId, source, ok, token);
                            tierSlots.Release();
                        }
                    }).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (race.IsCancellationRequested) { }
                return true;
            }, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
        catch (SoundCloudException ex) when (ex.StatusCode == 429) { }
        finally
        {
            Interlocked.Decrement(ref activeMetadata);
            AppLog.For("Pookie.RegionalPlayback").Debug("use={Use} elapsed_ms={Elapsed:F0} cancelled={Cancelled} timeout={Timeout}",
                use, clock.GetElapsedTime(started).TotalMilliseconds, cancellationToken.IsCancellationRequested,
                deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested);
        }
        cancellationToken.ThrowIfCancellationRequested();
        lifetime.Token.ThrowIfCancellationRequested();
    }

    // An empty country denotes a configured proxy or a maintained relay.
    private static bool SupportsGoPlus(string country) => country is "" or "NL" or "US" or "GB" or "DE" or "FR" or "IE"
        or "CA" or "MX" or "AU" or "NZ" or "IT" or "ES" or "BE" or "CH" or "PT" or "AT" or "SE" or "DK" or "FI"
        or "PR" or "AS" or "GU" or "MP" or "VI" or "GG" or "JE" or "IM" or "GP" or "MQ" or "RE";
}
