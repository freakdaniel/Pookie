using System.Net;
using Pookie.App.Auth;
using Pookie.App.Browser;
using Pookie.App.Hosting;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ApplicationStartupTests
{
    private sealed class Vault : ISessionVault
    {
        internal WebSession? Saved = new WebSession("fixture", "fixture-token", "Fixture/1") { VerifiedUserId = 42 };
        internal int Reads;
        public WebSession? Load() { Reads++; return Saved; }
        public void Save(WebSession session) => throw new InvalidOperationException("Unexpected vault write.");
        public void Delete() => throw new InvalidOperationException("Unexpected logout.");
        public void Dispose() { }
    }

    private sealed class ProfileHandler(Func<int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        internal int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("/me", request.RequestUri!.AbsolutePath);
            return Task.FromResult(respond(++Requests));
        }
    }

    private static HttpResponseMessage Profile(int id = 42) =>
        new(HttpStatusCode.OK) { Content = new StringContent($$"""{"id":{{id}},"username":"Fixture"}""") };

    private readonly Vault vault = new();
    private readonly List<string> events = [];
    private readonly List<TimeSpan> delays = [];

    private async Task RunAsync(Func<int, HttpResponseMessage> respond, Func<Task>? retry = null, CancellationToken token = default)
    {
        using var http = new HttpClient(new ProfileHandler(respond));
        var api = new SoundCloudWebClient(http);
        using var sessions = new SessionController(api, http, token);
        NativeBrowserSession? attached = null;
        SoundCloudUser? profile = null;
        Task Record(string name) { events.Add(name); return Task.CompletedTask; }
        var ui = new StartupBindings(null, () => Record("hide"), () => Record("demo"),
            () => Record("reject"), () => Record("login"), () => profile != null, () => profile != null,
            () => events.Add("social"), () => events.Add("ready"), () => events.Add("resume"),
            account => new NativeBrowserSession(account),
            connected =>
            {
                events.Add("attach");
                attached = connected;
                sessions.Attach(connected, true, action => action(), _ => { }, _ => { });
            },
            connected => { Assert.Same(attached, connected); events.Add("persist"); },
            user => { Assert.Equal(42, user.Id); profile = user; events.Add("profile"); },
            _ => events.Add("login-error"), delay =>
            {
                Assert.Same(attached, sessions.Browser);
                Assert.Same(attached!.Account, api.Session);
                Assert.Equal(vault.Saved?.VerifiedUserId, api.Session?.VerifiedUserId);
                Assert.Equal(["attach"], events);
                delays.Add(delay);
                Assert.True(delays.Count <= 6, "Unexpected retry loop");
                return retry?.Invoke() ?? Task.CompletedTask;
            }, new(""), new(""));
        await new ApplicationStartup(new() { SignInImmediately = true }, () => vault, api, sessions, ui, token).StartAsync();
        Assert.Equal(1, vault.Reads);
    }

    [Fact]
    public async Task OfflineStartupKeepsBrowserAndSplashUntilTheProfileReturns()
    {
        await RunAsync(attempt => attempt switch
        {
            1 => throw new HttpRequestException("offline"),
            2 => throw new TaskCanceledException("request timed out"),
            3 => new(HttpStatusCode.ServiceUnavailable),
            4 => throw new SoundCloudException("no HTTP response"),
            5 => new(HttpStatusCode.RequestTimeout),
            _ => Profile()
        });
        Assert.Equal([5d, 10d, 20d, 30d, 30d], delays.Select(delay => delay.TotalSeconds));
        Assert.Equal(["attach", "profile", "persist", "resume", "hide", "social", "ready"], events);
    }

    [Fact]
    public async Task ClosingWhileWaitingDoesNotShowLoginOrStartAnotherRequest()
    {
        using var stop = new CancellationTokenSource();
        await RunAsync(_ => throw new HttpRequestException(), () =>
        {
            stop.Cancel();
            return Task.FromCanceled(stop.Token);
        }, stop.Token);
        Assert.Single(delays);
        Assert.Equal(["attach"], events);
    }

    [Fact]
    public async Task AccountMismatchAfterReconnectionStillRequiresLogin()
    {
        await RunAsync(attempt => attempt == 1 ? throw new HttpRequestException() : Profile(99));
        Assert.Single(delays);
        Assert.Equal(["attach", "login-error", "hide", "ready", "login"], events);
    }

    [Fact]
    public async Task FirstLaunchDoesNotWaitForAConnectionToCheckAnAbsentSession()
    {
        vault.Saved = null;
        await RunAsync(_ => throw new InvalidOperationException("Unexpected profile request."));
        Assert.Empty(delays);
        Assert.Equal(["hide", "ready", "login"], events);
    }
}
