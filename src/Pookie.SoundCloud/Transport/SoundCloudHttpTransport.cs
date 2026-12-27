using Pookie.Localization;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Pookie.SoundCloud;

/// <summary>Result of one observed request without its body or credentials</summary>
/// <param name="Method">HTTP method</param>
/// <param name="Path">Observed request path</param>
/// <param name="Status">HTTP status observed for this request</param>
/// <param name="BrowserRecovery">Whether the request involved browser recovery</param>
public sealed record SoundCloudHttpObservation(string Method, string Path, int Status, bool BrowserRecovery = false)
{
    /// <summary>Origin host when supplied by the observer</summary>
    public string? Host { get; init; }
    /// <summary>Process-local operation number shared by retries and recovery events</summary>
    public long OperationId { get; init; }
    /// <summary>Elapsed milliseconds for this HTTP attempt, excluding the concurrency queue</summary>
    public long DurationMs { get; init; }
    /// <summary>Fixed outcome category, without exception text or response data</summary>
    public string Outcome { get; init; } = "response";
}
/// <summary>Progress of an operation requiring browser verification</summary>
public enum SoundCloudRecoveryStage
{
    /// <summary>Website verification has started</summary>
    PreparingSession,
    /// <summary>The website session is ready for another request</summary>
    SessionPrepared,
    /// <summary>Retrying the request using the prepared session</summary>
    NativeRetry,
    /// <summary>The native retry succeeded</summary>
    NativeAccepted,
    /// <summary>The native retry was rejected</summary>
    NativeRejected,
    /// <summary>Execution moved to the browser</summary>
    BrowserOperation,
    /// <summary>The browser finished the requested operation</summary>
    BrowserCompleted,
    /// <summary>Recovery stopped without a confirmed result</summary>
    Failed,
    /// <summary>Recovery was cancelled before it finished</summary>
    Cancelled
}
/// <summary>Progress of a request through session recovery</summary>
/// <param name="Method">HTTP method</param>
/// <param name="Path">Observed request path</param>
/// <param name="Stage">Current processing stage</param>
public sealed record SoundCloudRecoveryObservation(string Method, string Path, SoundCloudRecoveryStage Stage)
{
    /// <summary>Process-local number of the operation being recovered</summary>
    public long OperationId { get; init; }
    /// <summary>Elapsed milliseconds since the start of the operation</summary>
    public long ElapsedMs { get; init; }
}

/// <summary>Executes native requests and coordinates browser verification when needed</summary>
/// <param name="http">HTTP client used for service requests</param>
/// <param name="session">Supplies the current session at request time</param>
/// <param name="verification">Optional browser adapter for website checks</param>
/// <param name="timeProvider">Optional clock for time-dependent behavior</param>
public sealed partial class SoundCloudHttpTransport(HttpClient http, Func<WebSession> session,
    ISoundCloudBrowserTransport? verification = null, TimeProvider? timeProvider = null) : ISoundCloudTransport, IDisposable
{
    /// <inheritdoc/>
    public SoundCloudTransportCapabilities Capabilities =>
        (SoundCloudTransportCapabilities.All & ~(SoundCloudTransportCapabilities.FollowSigning | SoundCloudTransportCapabilities.Following)) |
        (verification?.Supports(SoundCloudTransportCapabilities.FollowSigning) == true
            ? SoundCloudTransportCapabilities.FollowSigning | SoundCloudTransportCapabilities.Following : SoundCloudTransportCapabilities.None);
    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">The follow request requires a signature from the browser</exception>
    public Task<string> GetFollowSignatureAsync(long userId, long artistId, CancellationToken cancellationToken = default)
    {
        if (verification == null) throw new SoundCloudException(UiText.Get("soundcloud.follow.browserRequired"));
        verification.Require(SoundCloudTransportCapabilities.FollowSigning);
        return verification.GetFollowSignatureAsync(userId, artistId, cancellationToken);
    }
    private const int MaxResponseBytes = 2 * 1024 * 1024;
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim concurrency = new(4, 4);
    private readonly SemaphoreSlim recovery = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly ConcurrentDictionary<string, PendingRead> reads = new();
    private static long nextOperation;
    private long retryAfterTicks;

    private readonly record struct Operation(long Id, long Start)
    {
        internal static Operation Begin() => new(Interlocked.Increment(ref nextOperation), Stopwatch.GetTimestamp());
        internal long ElapsedMs => (long)Stopwatch.GetElapsedTime(Start).TotalMilliseconds;
    }

    private void ReportRecovery(Operation operation, string method, string path, SoundCloudRecoveryStage stage) =>
        RecoveryObserved?.Invoke(new(method, path, stage) { OperationId = operation.Id, ElapsedMs = operation.ElapsedMs });
    private bool verified;
    private string? verifiedProtection;
    private string? verifiedToken;
    private string? verifiedRequest;
    private bool prepared;
    private string? preparedProtection;
    private string? preparedToken;
    private long preparationGeneration;
    /// <summary>Raised for HTTP results with the request method, path and status</summary>
    public event Action<SoundCloudHttpObservation>? Observed;
    /// <summary>Raised as verification progresses through preparation, retry or browser execution</summary>
    public event Action<SoundCloudRecoveryObservation>? RecoveryObserved;
    /// <summary>Signals that consumers should re-read the current session</summary>
    public event Action? SessionChanged;

    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">The URL is outside the permitted API endpoints</exception>
    /// <exception cref="OperationCanceledException">The request or transport lifetime was canceled</exception>
    public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lifetime.Token.ThrowIfCancellationRequested();
        var account = Account();
        if (!(BrowserRequestCommand.IsReadUrl(uri.AbsoluteUri)))
            throw new SoundCloudException(UiText.Get("soundcloud.api.externalUrl"));
        var key = account.ClientId + "\n" + account.AccessToken + "\n" + uri.AbsoluteUri;
        while (true)
        {
            var candidate = new PendingRead(stop => ReadAsync(uri, account, stop), lifetime.Token);
            var read = reads.GetOrAdd(key, candidate);
            if (!ReferenceEquals(read, candidate)) candidate.Stop.Dispose();
            lock (read)
            {
                if (read.Retired) { reads.TryRemove(new(key, read)); continue; }
                read.Waiters++;
            }
            try { return JsonDocument.Parse(await read.Value.Value.WaitAsync(cancellationToken).ConfigureAwait(false)); }
            finally
            {
                bool last;
                lock (read) { last = --read.Waiters == 0; if (last) read.Retired = true; }
                if (last)
                {
                    reads.TryRemove(new(key, read));
                    read.Stop.Cancel();
                    _ = read.Value.Value.ContinueWith(_ => read.Stop.Dispose(), CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                }
            }
        }
    }

    private sealed class PendingRead
    {
        /// <summary>Cancels the shared read when its lifetime ends</summary>
        public readonly CancellationTokenSource Stop;
        /// <summary>Starts the shared read on first access</summary>
        public readonly Lazy<Task<byte[]>> Value;
        /// <summary>Number of callers awaiting the shared result</summary>
        public int Waiters;
        /// <summary>Whether this read has stopped accepting callers</summary>
        public bool Retired;
        /// <summary>Creates a deferred read linked to the transport lifetime</summary>
        /// <param name="operation">Asynchronous producer shared by concurrent readers</param>
        /// <param name="lifetime">Cancels pending work when the transport shuts down</param>
        public PendingRead(Func<CancellationToken, Task<byte[]>> operation, CancellationToken lifetime)
        {
            Stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            Value = new(() => operation(Stop.Token));
        }
    }

    private async Task<byte[]> ReadAsync(Uri uri, WebSession account, CancellationToken token)
    {
        using var document = await ExecuteAsync(HttpMethod.Get, uri, null,
            verification == null ? null : ct => verification.GetJsonAsync(uri, ct), token, expectedAccount: account).ConfigureAwait(false);
        // Keep explicit GET /me reads live. Their verified result also satisfies the
        // identity check for the first inbox poll or listen with the same token.
        if (uri.PathAndQuery == "/me" && document.RootElement.ValueKind == JsonValueKind.Object &&
            document.RootElement.TryGetProperty("id", out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt64(out var id) && id is > 0 and <= 9007199254740991 &&
            (account.VerifiedUserId == null || account.VerifiedUserId == id))
        {
            lock (identityGate)
            {
                var current = Account();
                if (account.Equals(current) && account.AccessToken == current.AccessToken &&
                    (current.VerifiedUserId == null || current.VerifiedUserId == id))
                {
                    identityToken = account.AccessToken;
                    identity = Task.FromResult(id);
                }
            }
        }
        return JsonSerializer.SerializeToUtf8Bytes(document.RootElement, SoundCloudJson.Default.JsonElement);
    }

    private WebSession Account()
    {
        var account = session();
        if (!account.IsValid()) throw new SoundCloudException(UiText.Get("auth.session.invalidSignIn"));
        return account;
    }

    private async Task<JsonDocument> ExecuteAsync(HttpMethod method, Uri uri, byte[]? body,
        Func<CancellationToken, Task<JsonDocument>>? verify, CancellationToken token, string contentType = "application/json", bool expectJson = true,
        Action<System.Text.Json.JsonElement>? validate = null, WebSession? expectedAccount = null, Operation? operation = null,
        Func<WebSession, byte[]>? sessionBody = null)
    {
        var trace = operation ?? Operation.Begin();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        var stop = cancellation.Token;
        var account = expectedAccount ?? Account();
        if (!account.Equals(Account())) throw new SoundCloudException(UiText.Get("auth.session.changed"));
        var protection = account.DataDomeClientId;
        var accessToken = account.AccessToken;
        var generation = Interlocked.Read(ref preparationGeneration);
        try { return await SendAsync(method, uri, body, contentType, expectJson, account, validate, trace, sessionBody, stop).ConfigureAwait(false); }
        catch (SoundCloudException error) when (error.StatusCode == 401 && !error.RequiresBrowserVerification &&
            account.VerifiedUserId != null && verification is ISoundCloudSessionVerifier verifier)
        {
            await recovery.WaitAsync(stop).ConfigureAwait(false);
            try
            {
                var current = Account();
                EnsureSameAccount(current);
                if (current.AccessToken == accessToken)
                {
                    Report(SoundCloudRecoveryStage.PreparingSession);
                    await verifier.PrepareSessionAsync(stop).ConfigureAwait(false);
                    Report(SoundCloudRecoveryStage.SessionPrepared);
                    current = Account();
                    EnsureSameAccount(current);
                    if (current.AccessToken == accessToken) throw;
                }
                Report(SoundCloudRecoveryStage.NativeRetry);
                var result = await SendAsync(method, uri, body, contentType, expectJson, current, validate, trace, sessionBody, stop).ConfigureAwait(false);
                Report(SoundCloudRecoveryStage.NativeAccepted);
                return result;
            }
            catch (OperationCanceledException) { Report(SoundCloudRecoveryStage.Cancelled); throw; }
            catch { Report(SoundCloudRecoveryStage.Failed); throw; }
            finally { recovery.Release(); }

            void EnsureSameAccount(WebSession current)
            {
                if (account.VerifiedUserId != current.VerifiedUserId || !(account with { AccessToken = current.AccessToken }).Equals(current))
                    throw new SoundCloudException(UiText.Get("auth.session.changed"));
            }
        }
        catch (SoundCloudException error) when (error.RequiresBrowserVerification &&
            (verify != null || verification is ISoundCloudSessionVerifier))
        {
            // The native connection's block does not establish the browser's state.
            // The live website must perform its own check before executing the action.
            var rejection = error;
            await recovery.WaitAsync(stop).ConfigureAwait(false);
            try
            {
                stop.ThrowIfCancellationRequested();
                // A concurrent check may already have supplied a new cookie. Only
                // explicit protection denials are replayed; network failures aren't.
                var current = Account();
                if (!account.Equals(current))
                    throw new SoundCloudException(UiText.Get("auth.session.changed"));
                if (protection != current.DataDomeClientId || accessToken != current.AccessToken || generation != Interlocked.Read(ref preparationGeneration))
                {
                    var resumed = await RetryNativeAsync().ConfigureAwait(false);
                    if (resumed != null) return resumed;
                }
                var requestKey = method.Method + " " + uri.GetLeftPart(UriPartial.Path);
                if (verified && verifiedProtection == Account().DataDomeClientId && verifiedToken == Account().AccessToken && verifiedRequest == requestKey)
                    throw new SoundCloudException(UiText.Get("auth.session.browserCheckRejected"), rejection.StatusCode, requiresBrowserVerification: true)
                        { ChallengeKind = rejection.ChallengeKind };
                current = Account();
                if (verification is ISoundCloudSessionVerifier preparer &&
                    (!prepared || preparedProtection != current.DataDomeClientId || preparedToken != current.AccessToken))
                {
                    Report(SoundCloudRecoveryStage.PreparingSession);
                    await preparer.PrepareSessionAsync(stop).ConfigureAwait(false);
                    stop.ThrowIfCancellationRequested();
                    current = Account();
                    if (!account.Equals(current)) throw new SoundCloudException(UiText.Get("auth.session.changed"));
                    prepared = true; preparedProtection = current.DataDomeClientId; preparedToken = current.AccessToken;
                    Interlocked.Increment(ref preparationGeneration);
                    Report(SoundCloudRecoveryStage.SessionPrepared);
                    var resumed = await RetryNativeAsync().ConfigureAwait(false);
                    if (resumed != null) return resumed;
                }
                if (verify == null) throw rejection;
                Report(SoundCloudRecoveryStage.BrowserOperation);
                Observed?.Invoke(new(method.Method, uri.AbsolutePath, rejection.StatusCode, BrowserRecovery: true) { Host = uri.Host, OperationId = trace.Id, Outcome = "handoff" });
                var result = await verify(stop).ConfigureAwait(false);
                verified = true; verifiedProtection = Account().DataDomeClientId; verifiedToken = Account().AccessToken; verifiedRequest = requestKey;
                // The browser has now completed the operation. Never replay that
                // mutation natively: only subsequent requests start with HTTP.
                Report(SoundCloudRecoveryStage.BrowserCompleted);
                return result;
            }
            // Multi-step writes decide which remaining step can be sent in the browser.
            catch (SoundCloudException denial) when (operation.HasValue && verify == null &&
                denial.RequiresBrowserVerification && denial.ChallengeKind != SoundCloudChallengeKind.HardBlock)
            { throw; }
            catch (OperationCanceledException) { Report(SoundCloudRecoveryStage.Cancelled); throw; }
            catch { Report(SoundCloudRecoveryStage.Failed); throw; }
            finally { recovery.Release(); }

            async Task<JsonDocument?> RetryNativeAsync()
            {
                Report(SoundCloudRecoveryStage.NativeRetry);
                try
                {
                    var result = await SendAsync(method, uri, body, contentType, expectJson, account, validate, trace, sessionBody, stop).ConfigureAwait(false);
                    Report(SoundCloudRecoveryStage.NativeAccepted);
                    return result;
                }
                catch (SoundCloudException next) when (next.RequiresBrowserVerification)
                { rejection = next; Report(SoundCloudRecoveryStage.NativeRejected); return null; }
            }
        }

        void Report(SoundCloudRecoveryStage stage) => ReportRecovery(trace, method.Method, uri.AbsolutePath, stage);
    }

    private async Task<JsonDocument> SendAsync(HttpMethod method, Uri uri, byte[]? body, string contentType, bool expectJson, WebSession expected,
        Action<JsonElement>? validate, Operation trace, Func<WebSession, byte[]>? sessionBody, CancellationToken token)
    {
        if (!(SoundCloudWebClient.IsApiUri(uri) || IsGraphUri(uri)) || uri.Fragment.Length != 0)
            throw new SoundCloudException(UiText.Get("soundcloud.api.externalUrl"));
        CheckCooldown();
        await concurrency.WaitAsync(token).ConfigureAwait(false);
        long started = 0;
        var status = 0;
        var outcome = "success";
        try
        {
            CheckCooldown();
            var account = Account();
            if (!expected.Equals(account)) throw new SoundCloudException(UiText.Get("auth.session.changed"));
            var sentProtection = account.DataDomeClientId;
            using var request = new HttpRequestMessage(method, WithContext(uri, account))
                { Version = HttpVersion.Version20, VersionPolicy = HttpVersionPolicy.RequestVersionOrLower };
            request.Headers.Authorization = new("OAuth", account.AccessToken);
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.UserAgent.ParseAdd(account.UserAgent);

            request.Headers.Referrer = new("https://soundcloud.com/");
            request.Headers.Add("Origin", "https://soundcloud.com");
            if (sentProtection is { } protectionCookie) request.Headers.Add("x-datadome-clientid", protectionCookie);

            if (IsGraphUri(uri))
            {
                request.Headers.Add("apollographql-client-name", "webi");
            }
            // A refreshed session must supply both the header and the authenticated event body.
            if (sessionBody != null) body = sessionBody(account);
            if (body != null)
            {
                request.Content = new ByteArrayContent(body);
                request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            }
            started = Stopwatch.GetTimestamp();
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            status = (int)response.StatusCode;
            foreach (var header in new[] { "Set-Cookie", "x-set-cookie" })
                if (response.Headers.TryGetValues(header, out var cookies))
                    foreach (var cookie in cookies)
                        if (cookie.StartsWith("datadome=", StringComparison.OrdinalIgnoreCase))
                            UpdateProtectionFromResponse(account, cookie[9..].Split(';', 2)[0], sentProtection);
            var bytes = await ReadBoundedAsync(response.Content, token).ConfigureAwait(false);
            var challenge = Challenge(response, bytes, request.RequestUri);
            if (challenge != null)
                throw new SoundCloudException(challenge == SoundCloudChallengeKind.HardBlock
                    ? UiText.Get("soundcloud.access.blockedWithoutCaptcha")
                    : UiText.Get("soundcloud.auth.verificationRequired"), (int)response.StatusCode, requiresBrowserVerification: true)
                    { ChallengeKind = challenge.Value };
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var until = response.Headers.RetryAfter?.Date ?? clock.GetUtcNow() + (response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(30));
                var ticks = Math.Max(until.UtcTicks, clock.GetUtcNow().AddSeconds(1).UtcTicks);
                long previous;
                do { previous = Interlocked.Read(ref retryAfterTicks); }
                while (ticks > previous && Interlocked.CompareExchange(ref retryAfterTicks, ticks, previous) != previous);
                throw RateLimited();
            }

            if (!response.IsSuccessStatusCode)
                throw new SoundCloudException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => UiText.Get("soundcloud.auth.requestUnauthorized"),
                    HttpStatusCode.Forbidden => UiText.Get("soundcloud.access.resourceDenied"),
                    HttpStatusCode.NotFound => UiText.Get("soundcloud.resource.notFound"),
                    _ => UiText.Get("soundcloud.request.failed")
                }, (int)response.StatusCode);
            var document = JsonDocument.Parse(!expectJson || bytes.Length == 0 ? "{}"u8.ToArray() : bytes);
            try { validate?.Invoke(document.RootElement); return document; }
            catch { document.Dispose(); throw; }
        }
        catch (OperationCanceledException) { outcome = token.IsCancellationRequested ? "cancelled" : "timeout"; throw; }
        catch (SoundCloudException error) { outcome = error.RequiresBrowserVerification ? "verification" : "rejected"; throw; }
        catch (HttpRequestException) { outcome = "network"; throw; }
        catch { outcome = "failed"; throw; }
        finally
        {
            concurrency.Release();
            if (started != 0)
                Observed?.Invoke(new(method.Method, uri.AbsolutePath, status)
                {
                    Host = uri.Host, OperationId = trace.Id, Outcome = outcome,
                    DurationMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds
                });
        }
    }

    private void UpdateProtectionFromResponse(WebSession owner, string value, string? sentProtection)
    {
        var current = Account();
        if (!owner.Equals(current)) return;
        var changed = current.TryUpdateDataDomeClientId(value, sentProtection);
        if (!ReferenceEquals(owner, current)) owner.TryUpdateDataDomeClientId(value, sentProtection);
        if (changed) SessionChanged?.Invoke();
    }

    private void CheckCooldown()
    {
        if (Interlocked.Read(ref retryAfterTicks) > clock.GetUtcNow().UtcTicks) throw RateLimited();
    }

    private SoundCloudException RateLimited() => new(UiText.Get("soundcloud.request.rateLimited"), 429)
        { RetryAfterUtc = new DateTimeOffset(Interlocked.Read(ref retryAfterTicks), TimeSpan.Zero) };

    private static Uri WithContext(Uri uri, WebSession account)
    {
        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Where(static part =>
            !part.StartsWith("client_id=", StringComparison.OrdinalIgnoreCase) &&
            !part.StartsWith("app_version=", StringComparison.OrdinalIgnoreCase) &&
            !part.StartsWith("app_locale=", StringComparison.OrdinalIgnoreCase))
            .Append("client_id=" + Uri.EscapeDataString(account.ClientId));

        if (account.AppVersion is { } version) query = query.Append("app_version=" + Uri.EscapeDataString(version));
        if (account.AppLocale is { } locale) query = query.Append("app_locale=" + Uri.EscapeDataString(locale));

        return new UriBuilder(uri) { Query = string.Join('&', query) }.Uri;
    }

    private static bool IsGraphUri(Uri uri) => uri.Scheme == "https" && uri.Host == "graph.soundcloud.com" &&
        uri.Port == 443 && uri.UserInfo == "" && uri.AbsolutePath == "/graphql";

    internal static SoundCloudChallengeKind? Challenge(HttpResponseMessage response, byte[] bytes, Uri? requestUri = null)
    {
        foreach (var header in new[] { "X-DD-B", "X-SF-CC-X-dd-b" })
            if (response.Headers.TryGetValues(header, out var values))
            {
                if (!int.TryParse(values.FirstOrDefault(), out var value)) return SoundCloudChallengeKind.Unknown;
                return (value & 255) switch
                {
                    1 => SoundCloudChallengeKind.Captcha, 2 => SoundCloudChallengeKind.HardBlock,
                    3 => (value & 256) != 0 ? SoundCloudChallengeKind.InvisibleDeviceCheck : SoundCloudChallengeKind.DeviceCheck,
                    4 => SoundCloudChallengeKind.Redirect, _ => SoundCloudChallengeKind.Unknown
                };
            }
        if (response.Headers.Location is { IsAbsoluteUri: true } location && IsChallengeUri(location))
            return SoundCloudChallengeKind.Redirect;
        if (response.Headers.Location is { } redirect && (requestUri ?? response.RequestMessage?.RequestUri) is { } original &&
            IsChallengeUri(new Uri(original, redirect))) return SoundCloudChallengeKind.Redirect;
        if (response.StatusCode != HttpStatusCode.Forbidden || bytes.Length == 0) return null;
        try
        {
            using var json = JsonDocument.Parse(bytes);
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("url", out var url) &&
                url.ValueKind == JsonValueKind.String && Uri.TryCreate(url.GetString(), UriKind.Absolute, out var target) && IsChallengeUri(target)
                ? SoundCloudChallengeKind.Unknown : null;
        }
        catch (JsonException) { return null; } // A plain HTML denial is not proof of a challenge.
    }

    private static bool IsChallengeUri(Uri uri) => uri.Scheme == "https" && uri.Port == 443 && uri.UserInfo == "" &&
        (uri.Host == "captcha-delivery.com" || uri.Host.EndsWith(".captcha-delivery.com", StringComparison.OrdinalIgnoreCase));

    private static async Task<byte[]> ReadBoundedAsync(HttpContent content, CancellationToken token)
    {
        if (content.Headers.ContentLength > MaxResponseBytes) throw new SoundCloudException(UiText.Get("soundcloud.response.tooLarge"));
        await using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int count;
        while ((count = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            if (output.Length + count > MaxResponseBytes) throw new SoundCloudException(UiText.Get("soundcloud.response.tooLarge"));
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    private static Uri Api(string path) => new("https://api-v2.soundcloud.com" + path);
    /// <inheritdoc/>
    public void Dispose() { lifetime.Cancel(); }
}
