using Pookie.Localization;
using System.Collections.Concurrent;
using System.Net;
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
    private readonly RegionalProxyCatalog? tierCatalog;
    private readonly SemaphoreSlim tierSlots = new(4, 4);
    private Uri? lastTierProxy;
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
            discoveryHttp: http, cacheDirectory: fixedProxy == null ? cacheDirectory : null,
            tierCatalog: fixedProxy == null ? new RegionalProxyCatalog(http, [RegionalProxyCatalog.VerifiedFeed]) : null);
        if (cacheDirectory != null)
        {
            var token = pool.lifetime.Token;
            _ = Task.Run(() => RegionalProxyHealth.MonitorAsync(cacheDirectory, async cancellation =>
                fixedProxy ?? (await catalog.GetAsync(cancellation).ConfigureAwait(false)).FirstOrDefault(p => p.MaintainedRelay)?.Address, token));
        }
        return pool;
    }

    internal RegionalPlaybackPool(Func<CancellationToken, Task<IReadOnlyList<RegionalProxyEndpoint>>> candidates,
        Func<CancellationToken, Task<string>> publicClientId, Func<Uri, string, ISoundCloudPlaybackSource> createSource,
        TimeProvider? timeProvider = null, HttpClient? discoveryHttp = null, string? cacheDirectory = null,
        RegionalProxyCatalog? tierCatalog = null)
    {
        this.candidates = candidates; this.publicClientId = publicClientId; this.createSource = createSource;
        clock = timeProvider ?? TimeProvider.System; this.discoveryHttp = discoveryHttp;
        routes = new(clock, cacheDirectory);
        tierRoutes = new(clock, null);
        this.tierCatalog = tierCatalog;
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
        deadline.CancelAfter(TimeSpan.FromSeconds(40));
        var token = deadline.Token;
        var available = 0;
        var attempted = 0;
        var restricted = 0;
        var failed = 0;
        var full = 0;
        await resolution.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var listTask = candidates(token);
            var clientTask = GetPublicClientIdAsync(token);
            await Task.WhenAll(listTask, clientTask).ConfigureAwait(false);
            var catalog = await listTask.ConfigureAwait(false);
            await routes.RestoreAsync(catalog, token).ConfigureAwait(false);
            var (list, leadMs) = routes.Order(catalog, trackId);
            available = list.Length;
            var clientId = await clientTask.ConfigureAwait(false);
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
                cancellationToken.ThrowIfCancellationRequested();
                token.ThrowIfCancellationRequested();
                await routes.RememberAsync(trackId, success.Endpoint, success.Elapsed, token).ConfigureAwait(false);
                lock (tierRoutes) lastTierProxy ??= success.Endpoint.Address;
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
                    attempt.CancelAfter(TimeSpan.FromSeconds(8));
                    ISoundCloudPlaybackSource? source = null;
                    try
                    {
                        Interlocked.Increment(ref attempted);
                        ProbeStarted?.Invoke();
                        var started = clock.GetTimestamp();
                        source = createSource(endpoint.Address, clientId);
                        var playback = await new SoundCloudStreamResolver(source).ResolveAsync(trackId, attempt.Token, protocols).ConfigureAwait(false);
                        if (race.IsCancellationRequested || Interlocked.CompareExchange(ref full, 1, 0) != 0) return null;
                        ProbeCompleted?.Invoke(endpoint.Country, endpoint.Address.Scheme, 200, "full-stream");
                        race.Cancel();
                        return (endpoint, playback, clock.GetElapsedTime(started));
                    }
                    catch (Exception error) when (error is SoundCloudException or HttpRequestException or IOException or OperationCanceledException or System.Text.Json.JsonException)
                    {
                        if (race.IsCancellationRequested) return null;
                        ProbeCompleted?.Invoke(endpoint.Country, endpoint.Address.Scheme, (error as SoundCloudException)?.StatusCode ?? 0,
                            error is SoundCloudException { TrackUnavailable: true } ? "restricted" : error.GetType().Name);
                        // A regional restriction belongs to this track; a network failure belongs to the exit.
                        var trackOnly = error is SoundCloudException { TrackUnavailable: true };
                        if (trackOnly) Interlocked.Increment(ref restricted);
                        else Interlocked.Increment(ref failed);
                        lock (routes) routes.Reject(trackId, endpoint.Address, trackOnly);
                        if (single) return null;
                    }
                    finally { (source as IDisposable)?.Dispose(); }
                }
                return null;
            }
        }
        finally
        {
            resolution.Release();
            AppLog.For("Pookie.RegionalPlayback").Debug(
                "Трек {TrackId}: кандидатов {Candidates}, начато {Attempted}, ограничено {Restricted}, ошибок {Failed}, полных потоков {Full}, отмена {Cancelled}, таймаут {TimedOut}",
                trackId, available, attempted, restricted, failed, full, cancellationToken.IsCancellationRequested, deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested && !lifetime.IsCancellationRequested);
        }
    }

    private async Task<string> GetPublicClientIdAsync(CancellationToken token)
    {
        if (cachedClientId is { } cached && clock.GetUtcNow() < cached.Expires) return cached.Value;
        var id = await publicClientId(token).ConfigureAwait(false);
        cachedClientId = new(id, clock.GetUtcNow().AddMinutes(30));
        return id;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lifetime.Cancel();
        lock (tierRoutes)
        {
            foreach (var connection in idleProfiles) connection.Source.Dispose();
            idleProfiles.Clear();
        }
        VideoSearch.CloseConnection();
        discoveryHttp?.Dispose();
    }
}
