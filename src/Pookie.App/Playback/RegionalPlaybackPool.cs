using Pookie.Localization;
using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using Pookie.Logging;
using Pookie.SoundCloud;

namespace Pookie.App.Playback;

internal sealed partial class RegionalPlaybackPool : ISoundCloudPlaybackResolver, IDisposable
{
    private readonly Func<CancellationToken, Task<IReadOnlyList<RegionalProxyEndpoint>>> candidates;
    private readonly Func<CancellationToken, Task<string>> publicClientId;
    private readonly Func<Uri, string, ISoundCloudPlaybackSource> createSource;
    private readonly TimeProvider clock;
    private readonly HttpClient? discoveryHttp;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim resolution = new(1, 1);
    private readonly RegionalPlaybackRoutes routes;
    private readonly RegionalPlaybackRoutes tierRoutes;
    private readonly SemaphoreSlim tierSlots = new(4, 4);
    private CancellationToken playbackNetwork;
    private sealed record ClientId(string Value, DateTimeOffset Expires);
    private volatile ClientId? cachedClientId;
    internal event Action<string, string, int, string>? ProbeCompleted;
    internal event Action? ProbeStarted;
    internal YandexVideoSearch VideoSearch { get; }

    internal static RegionalPlaybackPool? FromEnvironment(bool enabledByDefault = true, string? cacheDirectory = null)
    {
        var configured = Environment.GetEnvironmentVariable("POOKIE_REGIONAL_PROXY");
        if (string.Equals(configured, "off", StringComparison.OrdinalIgnoreCase) || !enabledByDefault && string.IsNullOrWhiteSpace(configured)) return null;
        Uri? fixedProxy = string.IsNullOrWhiteSpace(configured) ? null : new(configured, UriKind.Absolute);
        if (fixedProxy != null) { using var validation = new RegionalPlaybackSource(fixedProxy); }
        // Discovery has no connection to the account transport, even if the app uses a proxy.
        var http = new HttpClient(new HttpClientHandler { UseProxy = false, UseCookies = false, AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(10) };
        var catalog = new RegionalProxyCatalog(http);
        var pool = new RegionalPlaybackPool(fixedProxy == null ? catalog.GetAsync : _ => Task.FromResult<IReadOnlyList<RegionalProxyEndpoint>>([new(fixedProxy, "", 0)]),
            token => new SoundCloudWebClient(http).GetClientIdAsync(token), (proxy, clientId) => new RegionalPlaybackSource(proxy, clientId),
            discoveryHttp: http, cacheDirectory: fixedProxy == null ? cacheDirectory : null, persistHealth: true);
        if (cacheDirectory != null) pool.StartMonitoring();
        return pool;
    }

    internal RegionalPlaybackPool(Func<CancellationToken, Task<IReadOnlyList<RegionalProxyEndpoint>>> candidates,
        Func<CancellationToken, Task<string>> publicClientId, Func<Uri, string, ISoundCloudPlaybackSource> createSource,
        TimeProvider? timeProvider = null, HttpClient? discoveryHttp = null, string? cacheDirectory = null, bool persistHealth = false)
    {
        this.candidates = candidates; this.publicClientId = publicClientId; this.createSource = createSource;
        clock = timeProvider ?? TimeProvider.System; this.discoveryHttp = discoveryHttp;
        health = new(clock, persistHealth ? cacheDirectory : null);
        routes = new(clock, cacheDirectory, health);
        tierRoutes = new(clock, null, health);
        playbackNetwork = network.Token;
        VideoSearch = new YandexVideoSearch(candidates, lifetime: lifetime.Token);
    }

    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">No playable source could be resolved for this track</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested</exception>
    /// <exception cref="ArgumentOutOfRangeException">The track identifier is not positive</exception>
    public async Task<ResolvedPlayback> ResolveAsync(long trackId, CancellationToken cancellationToken = default, string[]? protocols = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(trackId);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        Interlocked.Increment(ref activePlayback);
        try
        {
            return await OnNetworkAsync(token => ResolveCoreAsync(trackId, token, protocols), deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !lifetime.IsCancellationRequested)
        {
            AppLog.For("Pookie.RegionalPlayback").Debug("Трек {TrackId}: истекло время поиска", trackId);
            throw new SoundCloudException(UiText.Get("audio.region.poolUnavailable"));
        }
        finally { Interlocked.Decrement(ref activePlayback); }
    }

    private async Task<ResolvedPlayback> ResolveCoreAsync(long trackId, CancellationToken token, string[]? protocols)
    {
        var start = clock.GetTimestamp();
        var available = 0;
        var attempted = 0;
        var restricted = 0;
        var failed = 0;
        var full = 0;
        await resolution.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var (catalog, clientId) = await PrepareAsync(token).ConfigureAwait(false);
            lock (sync)
            {
                token.ThrowIfCancellationRequested();
                if (playbackNetwork != network.Token)
                {
                    routes.Reset();
                    playbackNetwork = network.Token;
                }
            }
            await routes.RestoreAsync(catalog, token).ConfigureAwait(false);
            var (list, leadMs) = routes.Order(catalog, trackId);
            available = list.Length;
            AppLog.For("Pookie.RegionalPlayback").Debug("Трек {TrackId}: начинаем проверку подключений, отобрано {Candidates}", trackId, available);
            using var race = CancellationTokenSource.CreateLinkedTokenSource(token);
            var pending = new ConcurrentQueue<RegionalProxyEndpoint>(list);
            // Give the last verified route a head start. A quick failure releases
            // the other workers immediately, a slow exit cannot monopolize playback.
            var workers = new List<Task<(RegionalProxyEndpoint Endpoint, ResolvedPlayback Playback, TimeSpan Elapsed)?>>();
            if (leadMs > 0)
            {
                var preferred = WorkerAsync(single: true);
                workers.Add(preferred);
                if (list.Length > 1 && !preferred.IsCompleted)
                    await Task.WhenAny(preferred, Task.Delay(leadMs, race.Token)).ConfigureAwait(false);
            }
            var slots = 4 - workers.Count(task => !task.IsCompleted);
            for (var i = 0; i < slots && !pending.IsEmpty && !race.IsCancellationRequested; i++)
                workers.Add(WorkerAsync());
            while (workers.Count > 0)
            {
                var completed = await Task.WhenAny(workers).ConfigureAwait(false);
                workers.Remove(completed);
                var found = await completed.ConfigureAwait(false);
                if (found is not { } success) continue;
                race.Cancel();
                await Task.WhenAll(workers).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                await routes.RememberAsync(trackId, success.Endpoint, success.Elapsed, token).ConfigureAwait(false);
                AppLog.For("Pookie.RegionalPlayback").Debug("Полный поток трека {TrackId} найден через анонимное региональное соединение", trackId);
                return success.Playback with { UsedRegionalSource = true };
            }
            token.ThrowIfCancellationRequested();
            throw new SoundCloudException(UiText.Get("audio.region.poolUnavailable"));

            async Task<(RegionalProxyEndpoint Endpoint, ResolvedPlayback Playback, TimeSpan Elapsed)?> WorkerAsync(bool single = false)
            {
                while (!race.IsCancellationRequested && pending.TryDequeue(out var endpoint))
                {
                    using var attempt = CancellationTokenSource.CreateLinkedTokenSource(race.Token);
                    attempt.CancelAfter(TimeSpan.FromSeconds(5));
                    ISoundCloudPlaybackSource? source = null;
                    var started = clock.GetTimestamp();
                    var reused = false;
                    var reusable = false;
                    lock (sync) if (retryAfter > clock.GetUtcNow()) return null;
                    try
                    {
                        Interlocked.Increment(ref attempted);
                        ProbeStarted?.Invoke();
                        source = Rent(endpoint.Address, clientId, out reused);
                        var playback = await new SoundCloudStreamResolver(source).ResolveAsync(trackId, attempt.Token, protocols).ConfigureAwait(false);
                        if (race.IsCancellationRequested || Interlocked.CompareExchange(ref full, 1, 0) != 0) return null;
                        reusable = true;
                        Record(endpoint, RegionalUse.Playback, started, reused, token, track: trackId);
                        ProbeCompleted?.Invoke(endpoint.Country, endpoint.Address.Scheme, 200, "full-stream");
                        race.Cancel();
                        return (endpoint, playback, clock.GetElapsedTime(started));
                    }
                    catch (Exception error) when (Recoverable(error))
                    {
                        if (race.IsCancellationRequested) return null;
                        var reason = Record(endpoint, RegionalUse.Playback, started, reused, race.Token, error, trackId);
                        ProbeCompleted?.Invoke(endpoint.Country, endpoint.Address.Scheme, (error as SoundCloudException)?.StatusCode ?? 0, reason);
                        if (reason == "restricted") Interlocked.Increment(ref restricted);
                        else Interlocked.Increment(ref failed);
                        if (reason is "limited" or "server" or "cancelled") return null;
                        if (reason != "api" && (!reused || reason == "restricted"))
                            lock (routes) routes.Reject(trackId, endpoint.Address, reason == "restricted");
                        if (single) return null;
                    }
                    finally { Return(endpoint.Address, clientId, source, reusable, token); }
                }
                return null;
            }
        }
        finally
        {
            resolution.Release();
            AppLog.For("Pookie.RegionalPlayback").Debug(
                "Трек {TrackId}: кандидатов {Candidates}, начато {Attempted}, ограничено {Restricted}, ошибок {Failed}, полных потоков {Full}, отмена {Cancelled}, elapsed_ms={Elapsed:F0}",
                trackId, available, attempted, restricted, failed, full, token.IsCancellationRequested, clock.GetElapsedTime(start).TotalMilliseconds);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (subscribed) NetworkChange.NetworkAddressChanged -= AddressChanged;
        lifetime.Cancel();
        lock (sync) CloseIdle();
        _ = Task.Run(() => health.SaveAsync(CancellationToken.None));
        VideoSearch.CloseConnection();
        discoveryHttp?.Dispose();
    }
}
