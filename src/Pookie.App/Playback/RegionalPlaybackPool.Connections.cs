using System.Net.NetworkInformation;
using System.Text.Json;
using Pookie.Logging;
using Pookie.SoundCloud;

namespace Pookie.App.Playback;

internal sealed partial class RegionalPlaybackPool
{
    private readonly RegionalProxyHealth health;
    private readonly Lock sync = new();
    private readonly List<(Uri Proxy, string ClientId, RegionalPlaybackSource Source, DateTimeOffset Until)> idle = [];
    private readonly SemaphoreSlim wake = new(0, 1);
    private CancellationTokenSource network = new();
    private DateTimeOffset stableAfter;
    private DateTimeOffset retryAfter;
    private Task<string>? discovering;
    private Task historyReady = Task.CompletedTask;
    private IReadOnlyList<RegionalProxyEndpoint>? matched;
    private bool subscribed;
    private int activePlayback;
    private int activeMetadata;

    private void StartMonitoring()
    {
        historyReady = Task.Run(() => health.LoadAsync(lifetime.Token));
        try
        {
            NetworkChange.NetworkAddressChanged += AddressChanged;
            subscribed = true;
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
            AppLog.For("Pookie.RegionalPlayback").Debug("Мониторинг сети недоступен: {ErrorType}", ex.GetType().Name);
        }
        _ = Task.Run(MonitorAsync);
    }

    private void AddressChanged(object? sender, EventArgs args) => ResetNetwork();

    internal void ResetNetwork()
    {
        CancellationTokenSource previous;
        lock (sync)
        {
            if (lifetime.IsCancellationRequested) return;
            previous = network;
            network = new();
            stableAfter = clock.GetUtcNow().AddMilliseconds(750);
            discovering = null;
            cachedClientId = null;
            CloseIdle();
            health.NetworkChanged();
            if (wake.CurrentCount == 0) wake.Release();
        }
        previous.Cancel();
        previous.Dispose();
        AppLog.For("Pookie.RegionalPlayback").Debug("Сеть изменилась, проверяем подключения заново");
    }

    private async Task<T> OnNetworkAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken token)
    {
        var attempts = 0;
        while (true)
        {
            CancellationToken epoch;
            TimeSpan delay;
            lock (sync)
            {
                epoch = network.Token;
                delay = stableAfter - clock.GetUtcNow();
                if (retryAfter > clock.GetUtcNow()) throw new SoundCloudException("HTTP 429", 429) { RetryAfterUtc = retryAfter };
            }
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(epoch, token);
            try
            {
                if (delay > TimeSpan.Zero) await Task.Delay(delay, linked.Token).ConfigureAwait(false);
                linked.Token.ThrowIfCancellationRequested();
                attempts++;
                var result = await operation(linked.Token).ConfigureAwait(false);
                linked.Token.ThrowIfCancellationRequested();
                return result;
            }
            catch (Exception ex) when (epoch.IsCancellationRequested && !token.IsCancellationRequested &&
                ex is OperationCanceledException or HttpRequestException or SoundCloudException or IOException)
            {
                if (attempts >= 3) throw new HttpRequestException("Network changed repeatedly.");
            }
        }
    }

    private void CloseIdle()
    {
        foreach (var item in idle) item.Source.Dispose();
        idle.Clear();
    }

    private ISoundCloudPlaybackSource Rent(Uri address, string id, out bool reused)
    {
        lock (sync)
        {
            for (var i = idle.Count - 1; i >= 0; i--)
            {
                var item = idle[i];
                if (item.Until <= clock.GetUtcNow() || item.ClientId != id)
                {
                    idle.RemoveAt(i);
                    item.Source.Dispose();
                }
                else if (item.Proxy == address)
                {
                    idle.RemoveAt(i);
                    reused = true;
                    return item.Source;
                }
            }
        }
        reused = false;
        return createSource(address, id);
    }

    private void Return(Uri address, string id, ISoundCloudPlaybackSource? source, bool reusable, CancellationToken token)
    {
        if (reusable && source is RegionalPlaybackSource client)
        {
            lock (sync)
            {
                if (!lifetime.IsCancellationRequested && !token.IsCancellationRequested)
                {
                    if (idle.Count >= 5)
                    {
                        idle[0].Source.Dispose();
                        idle.RemoveAt(0);
                    }
                    idle.Add((address, id, client, clock.GetUtcNow().AddMinutes(2)));
                    return;
                }
            }
        }
        (source as IDisposable)?.Dispose();
    }

    private async Task<(IReadOnlyList<RegionalProxyEndpoint> Catalog, string Id)> PrepareAsync(CancellationToken token)
    {
        var list = candidates(token);
        var client = GetPublicClientIdAsync(token);
        await Task.WhenAll(list, client, historyReady).WaitAsync(token).ConfigureAwait(false);
        var catalog = await list.ConfigureAwait(false);
        lock (sync)
        {
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(matched, catalog))
            {
                health.Match(catalog);
                matched = catalog;
            }
        }
        return (catalog, await client.ConfigureAwait(false));
    }

    private async Task<string> GetPublicClientIdAsync(CancellationToken token)
    {
        Task<string> pending;
        lock (sync)
        {
            if (cachedClientId is { } cached && clock.GetUtcNow() < cached.Expires) return cached.Value;
            if (discovering == null || discovering.IsCompleted) discovering = DiscoverAsync(network.Token);
            pending = discovering;
        }
        return await pending.WaitAsync(token).ConfigureAwait(false);
    }

    private async Task<string> DiscoverAsync(CancellationToken epoch)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(epoch, lifetime.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(6));
        var id = await publicClientId(limit.Token).ConfigureAwait(false);
        lock (sync)
        {
            limit.Token.ThrowIfCancellationRequested();
            cachedClientId = new(id, clock.GetUtcNow().AddMinutes(30));
        }
        return id;
    }

    private static bool Recoverable(Exception ex) =>
        ex is HttpRequestException or IOException or OperationCanceledException or JsonException or SoundCloudException or TimeoutException;

    private string Record(RegionalProxyEndpoint endpoint, RegionalUse use, long started, bool reused,
        CancellationToken token, Exception? error = null, long track = 0, bool useful = true)
    {
        var elapsed = clock.GetElapsedTime(started);
        var outcome = error == null ? useful ? "ok" : "miss" : RegionalProxyHealth.Outcome(error);
        var status = error is HttpRequestException http ? (int?)http.StatusCode : (error as SoundCloudException)?.StatusCode;
        lock (sync)
        {
            if (token.IsCancellationRequested) return "cancelled";
            if (outcome == "limited")
            {
                var until = (error as SoundCloudException)?.RetryAfterUtc ?? clock.GetUtcNow().AddSeconds(30);
                if (until > retryAfter) retryAfter = until;
            }
            if (!reused || error == null) health.Observe(endpoint.Address, use, elapsed, outcome);
        }
        AppLog.For("Pookie.RegionalPlayback").Debug(
            "route={Route} use={Use} track={Track} reused={Reused} elapsed_ms={Elapsed:F0} outcome={Outcome} http={Status} error={Error}",
            RegionalProxyHealth.Label(endpoint.Address), use, track, reused, elapsed.TotalMilliseconds, outcome,
            status, error?.GetType().Name);
        return outcome;
    }

    private async Task MonitorAsync()
    {
        var token = lifetime.Token;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
            while (!token.IsCancellationRequested)
            {
                var delay = TimeSpan.FromMinutes(10);
                try
                {
                    if (!NetworkInterface.GetIsNetworkAvailable()) delay = TimeSpan.FromMinutes(1);
                    else if (ForegroundBusy) delay = TimeSpan.FromSeconds(10);
                    else
                    {
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                        timeout.CancelAfter(TimeSpan.FromSeconds(12));
                        if (!await OnNetworkAsync(WarmAsync, timeout.Token).ConfigureAwait(false)) delay = TimeSpan.FromMinutes(2);
                    }
                }
                catch (Exception ex) when (Recoverable(ex) && !token.IsCancellationRequested)
                {
                    delay = TimeSpan.FromMinutes(2);
                    AppLog.For("Pookie.RegionalPlayback").Debug("Проверка пула: {ErrorType}", ex.GetType().Name);
                }
                await health.SaveAsync(CancellationToken.None).ConfigureAwait(false);
                await wake.WaitAsync(delay, token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (token.IsCancellationRequested && (Recoverable(ex) || ex is ObjectDisposedException)) { }
    }

    private bool ForegroundBusy => Volatile.Read(ref activePlayback) > 0 || Volatile.Read(ref activeMetadata) > 0;

    internal async Task<bool> WarmAsync(CancellationToken token)
    {
        var (catalog, id) = await PrepareAsync(token).ConfigureAwait(false);
        var endpoints = tierRoutes.Order(catalog, 0, RegionalUse.Health).List
            .OrderByDescending(e => SupportsGoPlus(e.Country)).ToArray();
        var ready = endpoints.Count(p => health.Ready(p.Address));
        if (ready >= 3) return true;
        var options = new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = token };
        await Parallel.ForEachAsync(endpoints.Where(p => !health.Ready(p.Address)).Take(8), options, async (endpoint, stop) =>
        {
            if (ForegroundBusy || Volatile.Read(ref ready) >= 3) return;
            lock (sync) if (retryAfter > clock.GetUtcNow()) return;
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(stop);
            attempt.CancelAfter(TimeSpan.FromSeconds(2));
            var started = clock.GetTimestamp();
            ISoundCloudPlaybackSource? source = null;
            var ok = false;
            var reused = false;
            try
            {
                source = Rent(endpoint.Address, id, out reused);
                if (source is not RegionalPlaybackSource regional) return;
                ok = await regional.CheckConnectionAsync(attempt.Token).ConfigureAwait(false);
                Record(endpoint, RegionalUse.Health, started, reused, stop, useful: ok);
                if (ok) Interlocked.Increment(ref ready);
            }
            catch (Exception ex) when (Recoverable(ex))
            {
                Record(endpoint, RegionalUse.Health, started, reused, stop, ex);
            }
            finally { Return(endpoint.Address, id, source, ok, stop); }
        }).ConfigureAwait(false);
        return ready >= 3;
    }
}
