using System.Net;
using System.Text.Json;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.SoundCloud.Tests;

public sealed class SessionRecoveryTests
{
    private static WebSession Session() => new("webid", "fixture-token", "Fixture/1") { DataDomeClientId = "initial" };
    private static HttpResponseMessage Reply(int status = 204, int? challenge = null)
    {
        var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent("{}") };
        if (challenge != null) response.Headers.Add("X-DD-B", challenge.Value.ToString());
        return response;
    }

    [Theory]
    [InlineData("/me/play-history", 2, 0, 1, 0)]
    [InlineData("/me", 1, 1, 0, 0)]
    [InlineData("/me", 2, 1, 0, 1)]
    public async Task HistoryResumesAtTheFirstUnacknowledgedWrite(string reject, int refusals,
        int expectedEntries, int fullFallback, int eventFallback)
    {
        var browser = new Browser(_ => Task.CompletedTask);
        int accepted = 0, attempts = 0;
        using var http = new HttpClient(new Handler((request, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(path == "/me" ? """{"id":7}""" : """{"id":42,"user_id":9,"duration":60000}""") });
            if (path == reject && ++attempts <= refusals) return Task.FromResult(Reply(403, 259));
            if (path == "/me/play-history") accepted++;
            return Task.FromResult(Reply());
        }));
        using var native = new SoundCloudHttpTransport(http, Session, browser);
        var stages = new List<SoundCloudRecoveryObservation>();
        native.RecoveryObserved += stages.Add;
        await native.RecordPlaybackAsync(42, "soundcloud:playlists:11");
        Assert.Equal(expectedEntries, accepted);
        Assert.Equal(1, browser.Preparations);
        Assert.Equal(fullFallback, browser.FullHistory);
        Assert.Equal(eventFallback, browser.Events);
        Assert.Equal(2, attempts);
        Assert.Single(stages.Select(s => s.OperationId).Distinct());
        Assert.DoesNotContain(stages, s => s.Stage == SoundCloudRecoveryStage.Failed);
        Assert.Equal(refusals == 2 ? SoundCloudRecoveryStage.BrowserCompleted : SoundCloudRecoveryStage.NativeAccepted, stages[^1].Stage);
    }

    [Fact]
    public async Task PlayEventUsesTheRefreshedSessionWithoutRepeatingHistory()
    {
        var account = Session() with { VerifiedUserId = 7, SessionId = Guid.NewGuid().ToString("N") };
        var browser = new Browser(_ => { account = account with { AccessToken = "rotated-token" }; return Task.CompletedTask; });
        var history = 0;
        var events = new List<string>();
        using var http = new HttpClient(new Handler(async (request, token) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get)
                return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(path == "/me" ? """{"id":7}""" : """{"id":42,"user_id":9,"duration":60000}""") };
            if (path == "/me/play-history") { history++; return Reply(); }
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var credential = body.RootElement.GetProperty("auth_token").GetString()!;
            Assert.Equal(request.Headers.Authorization!.Parameter, credential);
            events.Add(credential);
            return Reply(events.Count == 1 ? 401 : 201);
        }));
        using var native = new SoundCloudHttpTransport(http, () => account, browser);
        await native.RecordPlaybackAsync(42);
        Assert.Equal(1, history);
        Assert.Equal(["fixture-token", "rotated-token"], events);
        Assert.Equal(1, browser.Preparations);
        Assert.Equal(0, browser.FullHistory + browser.Events);
    }

    [Fact]
    public async Task LostPlayEventResponseDoesNotReplayEitherWrite()
    {
        var browser = new Browser(_ => Task.CompletedTask);
        var posts = new List<string>();
        using var http = new HttpClient(new Handler((request, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(path == "/me" ? """{"id":7}""" : """{"id":42,"user_id":9,"duration":60000}""") });
            posts.Add(path);
            if (path == "/me") throw new HttpRequestException("Acknowledgement lost");
            return Task.FromResult(Reply());
        }));
        using var native = new SoundCloudHttpTransport(http, Session, browser);
        var attempts = new List<SoundCloudHttpObservation>();
        native.Observed += attempts.Add;
        await Assert.ThrowsAsync<HttpRequestException>(() => native.RecordPlaybackAsync(42));
        Assert.Equal(["/me/play-history", "/me"], posts);
        Assert.Equal(0, browser.FullHistory + browser.Events + browser.Preparations);
        Assert.Equal("network", attempts[^1].Outcome);
        Assert.Equal(0, attempts[^1].Status);
        Assert.Equal(attempts[^2].OperationId, attempts[^1].OperationId);
    }

    [Fact]
    public async Task DiagnosticsCorrelateRetriesWithoutCountingBrowserHandoffAsANativeAttempt()
    {
        var browser = new Browser(_ => Task.CompletedTask);
        using var http = new HttpClient(new Handler((_, _) => Task.FromResult(Reply(403, 259))));
        using var native = new SoundCloudHttpTransport(http, Session, browser);
        var requests = new List<SoundCloudHttpObservation>();
        var stages = new List<SoundCloudRecoveryObservation>();
        native.Observed += requests.Add;
        native.RecoveryObserved += stages.Add;
        await native.SetLikedAsync(7, 42, true);
        Assert.Equal(2, requests.Count(item => !item.BrowserRecovery));
        Assert.Single(requests, item => item.BrowserRecovery);
        Assert.All(requests.Where(item => !item.BrowserRecovery), attempt =>
        {
            Assert.Equal("verification", attempt.Outcome);
            Assert.Equal(403, attempt.Status);
            Assert.True(attempt.DurationMs >= 0);
        });
        Assert.True(requests[0].OperationId > 0);
        Assert.All(stages, stage => Assert.Equal(requests[0].OperationId, stage.OperationId));
        Assert.All(requests, request => Assert.Equal(requests[0].OperationId, request.OperationId));
    }

    [Fact]
    public async Task PreparationTransfersProtectionAndBothLikesStayNative()
    {
        var account = Session(); var attempts = 0; var writes = 0;
        var browser = new Browser(_ => { account.UpdateDataDomeClientId("prepared"); return Task.CompletedTask; });
        using var http = new HttpClient(new Handler((request, _) =>
        {
            attempts++;
            if (request.Headers.GetValues("x-datadome-clientid").Single() == "initial") return Task.FromResult(Reply(403, 259));
            writes++; return Task.FromResult(Reply());
        }));
        using var native = new SoundCloudHttpTransport(http, () => account, browser);
        var stages = new List<SoundCloudRecoveryStage>(); native.RecoveryObserved += message => stages.Add(message.Stage);
        await native.SetLikedAsync(7, 42, true);
        await native.SetLikedAsync(7, 43, true);
        Assert.Equal(3, attempts); Assert.Equal(2, writes); Assert.Equal(1, browser.Preparations); Assert.Equal(0, browser.Writes);
        Assert.Equal([SoundCloudRecoveryStage.PreparingSession, SoundCloudRecoveryStage.SessionPrepared,
            SoundCloudRecoveryStage.NativeRetry, SoundCloudRecoveryStage.NativeAccepted], stages);
    }

    [Fact]
    public async Task ConcurrentUnauthorizedRequestsShareTokenRotationAndRetryOnce()
    {
        var account = Session() with { VerifiedUserId = 7 };
        var rejected = 0;
        var accepted = 0;
        var bothRejected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var browser = new Browser(_ => { account = account with { AccessToken = "rotated-token" }; return Task.CompletedTask; });
        using var http = new HttpClient(new Handler(async (request, token) =>
        {
            if (request.Headers.Authorization?.Parameter == "rotated-token")
            {
                Interlocked.Increment(ref accepted);
                return Reply();
            }
            if (Interlocked.Increment(ref rejected) == 2) bothRejected.SetResult();
            await bothRejected.Task.WaitAsync(token);
            return Reply(401);
        }));
        using var native = new SoundCloudHttpTransport(http, () => account, browser);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await Task.WhenAll(native.SetLikedAsync(7, 42, true, timeout.Token), native.SetLikedAsync(7, 43, true, timeout.Token));
        Assert.Equal(2, rejected);
        Assert.Equal(2, accepted);
        Assert.Equal(1, browser.Preparations);
        Assert.Equal(0, browser.Writes);
    }

    [Fact]
    public async Task BrowserFallbackNeverReplaysCompletedMutationAndPreparationIsNotRepeated()
    {
        var account = Session(); var attempts = 0;
        var browser = new Browser(_ => Task.CompletedTask);
        using var http = new HttpClient(new Handler((_, _) => { attempts++; return Task.FromResult(Reply(403, 259)); }));
        using var native = new SoundCloudHttpTransport(http, () => account, browser);
        var stages = new List<SoundCloudRecoveryStage>(); native.RecoveryObserved += message => stages.Add(message.Stage);
        await native.SetLikedAsync(7, 42, true);
        Assert.Equal(2, attempts); Assert.Equal(1, browser.Writes);
        await Assert.ThrowsAsync<SoundCloudException>(() => native.SetLikedAsync(7, 42, true));
        await native.SetLikedAsync(7, 43, true);
        Assert.Equal(4, attempts); Assert.Equal(2, browser.Writes); Assert.Equal(1, browser.Preparations);
        Assert.Equal(1, stages.Count(stage => stage == SoundCloudRecoveryStage.NativeRetry));
        Assert.Equal(2, stages.Count(stage => stage == SoundCloudRecoveryStage.BrowserCompleted));
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(429)]
    [InlineData(500)]
    public async Task OrdinaryFailureAfterPreparationDoesNotSendBrowserMutation(int status)
    {
        var account = Session(); var attempts = 0;
        var browser = new Browser(_ => Task.CompletedTask);
        using var http = new HttpClient(new Handler((_, _) => Task.FromResult(++attempts == 1 ? Reply(403, 259) : Reply(status))));
        using var native = new SoundCloudHttpTransport(http, () => account, browser);
        var error = await Assert.ThrowsAsync<SoundCloudException>(() => native.SetLikedAsync(7, 42, true));
        Assert.Equal(status, error.StatusCode); Assert.Equal(2, attempts); Assert.Equal(0, browser.Writes);
    }

    [Fact]
    public async Task AmbiguousNetworkFailureAfterPreparationNeverFallsBackToBrowser()
    {
        var account = Session(); var attempts = 0;
        var browser = new Browser(_ => Task.CompletedTask);
        using var http = new HttpClient(new Handler((_, _) => ++attempts == 1
            ? Task.FromResult(Reply(403, 259)) : throw new HttpRequestException("Write may have arrived.")));
        using var native = new SoundCloudHttpTransport(http, () => account, browser);
        await Assert.ThrowsAsync<HttpRequestException>(() => native.SetLikedAsync(7, 42, true));
        Assert.Equal(2, attempts); Assert.Equal(0, browser.Writes);
    }

    [Fact]
    public async Task PreparationCancellationStopsBeforeNativeRetryOrBrowserWrite()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var account = Session(); var attempts = 0;
        var browser = new Browser(token => { entered.SetResult(); return pending.Task.WaitAsync(token); });
        using var http = new HttpClient(new Handler((_, _) => { attempts++; return Task.FromResult(Reply(403, 259)); }));
        using var native = new SoundCloudHttpTransport(http, () => account, browser);
        using var cancellation = new CancellationTokenSource();
        var action = native.SetLikedAsync(7, 42, true, cancellation.Token);
        await entered.Task; cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => action);
        Assert.Equal(1, attempts); Assert.Equal(0, browser.Writes);
    }

    [Fact]
    public async Task PreparationCannotMovePendingMutationToAnotherAccount()
    {
        var account = Session(); var attempts = 0;
        var browser = new Browser(_ => { account = account with { AccessToken = "another-account" }; return Task.CompletedTask; });
        using var http = new HttpClient(new Handler((_, _) => { attempts++; return Task.FromResult(Reply(403, 259)); }));
        using var native = new SoundCloudHttpTransport(http, () => account, browser);
        await Assert.ThrowsAsync<SoundCloudException>(() => native.SetLikedAsync(7, 42, true));
        Assert.Equal(1, attempts); Assert.Equal(0, browser.Writes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcurrentRejectedWritesSharePreparationAndBothResumeNatively(bool rotateCookie)
    {
        var account = Session(); var initial = 0; var written = 0; var warmed = false;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var browser = new Browser(_ =>
        {
            if (rotateCookie) account.UpdateDataDomeClientId("prepared");
            Volatile.Write(ref warmed, true); return Task.CompletedTask;
        });
        using var http = new HttpClient(new Handler(async (request, token) =>
        {
            if (Volatile.Read(ref warmed))
            { Interlocked.Increment(ref written); return Reply(); }
            if (Interlocked.Increment(ref initial) == 2) entered.SetResult();
            await entered.Task.WaitAsync(token); return Reply(403, 259);
        }));
        using var native = new SoundCloudHttpTransport(http, () => account, browser);
        await Task.WhenAll(native.SetLikedAsync(7, 42, true), native.SetLikedAsync(7, 43, true));
        Assert.Equal(2, initial); Assert.Equal(2, written); Assert.Equal(1, browser.Preparations); Assert.Equal(0, browser.Writes);
    }

    [Fact]
    public async Task NativeBlockAfterPreparationAllowsTheBrowserToCompleteTheAction()
    {
        var account = Session(); var attempts = 0;
        var browser = new Browser(_ => Task.CompletedTask);
        using var http = new HttpClient(new Handler((_, _) => Task.FromResult(Reply(403, ++attempts == 1 ? 259 : 2))));
        using var native = new SoundCloudHttpTransport(http, () => account, browser);
        await native.SetLikedAsync(7, 42, true);
        Assert.Equal(2, attempts); Assert.Equal(1, browser.Preparations); Assert.Equal(1, browser.Writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeBlockStillPreparesTheBrowserAfterProtectionRotates(bool rotateProtection)
    {
        var account = Session(); var attempts = 0;
        var browser = new Browser(_ => Task.CompletedTask);
        using var http = new HttpClient(new Handler((_, _) =>
        {
            var response = Reply(403, ++attempts == 1 && rotateProtection ? 259 : 2);
            if (attempts == 1 && rotateProtection)
                response.Headers.Add("x-set-cookie", "datadome=rotated; Path=/; Secure");
            return Task.FromResult(response);
        }));
        using var native = new SoundCloudHttpTransport(http, () => account, browser);
        await native.SetLikedAsync(7, 42, true);
        Assert.Equal(rotateProtection ? 3 : 2, attempts);
        Assert.Equal(1, browser.Preparations); Assert.Equal(1, browser.Writes);
    }

    [Fact]
    public async Task BlockInTheBrowserStopsBeforeAnotherNativeRequestOrMutation()
    {
        var account = Session(); var attempts = 0;
        var rejection = new SoundCloudException("Browser is blocked.", 403, requiresBrowserVerification: true)
            { ChallengeKind = SoundCloudChallengeKind.HardBlock };
        var browser = new Browser(_ => throw rejection);
        using var http = new HttpClient(new Handler((_, _) =>
        {
            attempts++;
            return Task.FromResult(Reply(403, 2));
        }));
        using var native = new SoundCloudHttpTransport(http, () => account, browser);
        var error = await Assert.ThrowsAsync<SoundCloudException>(() => native.SetLikedAsync(7, 42, true));
        Assert.Same(rejection, error);
        Assert.Equal(1, attempts); Assert.Equal(1, browser.Preparations); Assert.Equal(0, browser.Writes);
    }

    private sealed class Browser(Func<CancellationToken, Task> prepare) : ISoundCloudBrowserTransport, ISoundCloudSessionVerifier, ISoundCloudPlaybackContinuation
    {
        public int Preparations;
        public int FullHistory, Events;
        public Task RecordPlaybackAsync(long trackId, string? contextUrn = null, CancellationToken token = default)
        { FullHistory++; return Task.CompletedTask; }
        public Task CompletePlaybackAsync(long trackId, string? contextUrn, CancellationToken token)
        {
            Assert.Equal(42, trackId);
            Assert.Equal("soundcloud:playlists:11", contextUrn);
            Events++;
            return Task.CompletedTask;
        }
        public int Writes;
        public Task PrepareSessionAsync(CancellationToken cancellationToken = default) { Preparations++; return prepare(cancellationToken); }
        public Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Unexpected browser read.");
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default)
        { Writes++; return Task.CompletedTask; }
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
}
