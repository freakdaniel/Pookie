using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Pookie.App.Browser;
using Pookie.SoundCloud;

namespace Pookie.App.Diagnostics;

internal static class NativeSessionRecoverySmokeTest
{
    public static async Task RunAsync(MainWindow host)
    {
        var builder = WebApplication.CreateBuilder(); builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        var preparations = 0; var nativeReads = 0; var nativeWrites = 0; var browserWrites = 0; var rejections = 0; var denyNative = false;
        app.MapGet("/browser", () => Results.Content("""
            <!doctype html><title>Local native recovery fixture</title><script>
            window.ddSbh=true;window.dataDomeOptions={};
            document.cookie='datadome=fixture-loaded; Path=/';
            window.dispatchEvent(new Event('dd_ready'));
            setTimeout(() => window.dispatchEvent(new Event('dd_post_done')), 100);
            </script>
            """, "text/html"));
        app.MapGet("/me", (HttpContext context) =>
        {
            if (context.Request.Headers.Authorization != "OAuth fixture-token") return Results.Unauthorized();
            Interlocked.Increment(ref preparations);
            context.Response.Cookies.Append("datadome", "fixture-prepared");
            return Results.Json(new { id = 42, username = "fixture" });
        });
        app.MapGet("/tracks/7", (HttpContext context) =>
        {
            if (context.Request.Headers.Authorization != "OAuth fixture-token" ||
                context.Request.Headers["x-datadome-clientid"] != "initial") return Results.Unauthorized();
            Interlocked.Increment(ref nativeReads);
            return Results.Json(new { id = 7 });
        });
        app.MapPut("/users/42/track_likes/{id:long}", (HttpContext context) =>
        {
            if (context.Request.Headers.Authorization != "OAuth fixture-token") return Results.Unauthorized();
            if (!context.Request.Headers.ContainsKey("x-datadome-clientid"))
            { Interlocked.Increment(ref browserWrites); return Results.Json(new { }); }
            if (!Volatile.Read(ref denyNative) && context.Request.Headers["x-datadome-clientid"] == "fixture-prepared")
            { Interlocked.Increment(ref nativeWrites); return Results.NoContent(); }
            Interlocked.Increment(ref rejections);
            context.Response.Headers["X-DD-B"] = Volatile.Read(ref denyNative) ? "2" : "259";
            return Results.Json(new { }, statusCode: 403);
        });
        await app.StartAsync();
        var root = Directory.CreateTempSubdirectory("pookie-persistence-test-recovery-").FullName;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var initial = new WebSession("fixtureid", "fixture-token", "Fixture/1") { DataDomeClientId = "initial" };
            await using var browser = new NativeBrowserSession(host.Window, initial, app.Urls.Single() + "/browser", root);
            using var http = new HttpClient(new FixtureRoutingHandler(new(app.Urls.Single()))) { Timeout = TimeSpan.FromSeconds(10) };
            using var native = new SoundCloudHttpTransport(http, () => browser.Account, browser);
            native.Observed += NativeRequestLog.Attempt;
            native.RecoveryObserved += NativeRequestLog.Recovery;
            var stages = new List<SoundCloudRecoveryStage>(); native.RecoveryObserved += message => stages.Add(message.Stage);
            using (var track = await native.GetJsonAsync(new("https://api-v2.soundcloud.com/tracks/7"), timeout.Token))
            {
                if (track.RootElement.GetProperty("id").GetInt64() != 7 || nativeReads != 1 || preparations != 0 || stages.Count != 0)
                    throw new InvalidOperationException("A regular authorized read did not complete directly over HTTP.");
            }
            await native.SetLikedAsync(42, 7, true, timeout.Token);
            await native.SetLikedAsync(42, 8, true, timeout.Token);
            if (preparations != 1 || nativeWrites != 2 || browserWrites != 0 || rejections != 1 || browser.Account.DataDomeClientId != "fixture-prepared")
                throw new InvalidOperationException("Browser preparation did not transfer protection before both native mutations.");
            if (!stages.Contains(SoundCloudRecoveryStage.NativeAccepted)) throw new InvalidOperationException("Native recovery acceptance was not observed.");

            // A native connection block can coexist with an accepted WebView.
            // Complete the browser action once, then return to native HTTP.
            Volatile.Write(ref denyNative, true);
            await native.SetLikedAsync(42, 9, true, timeout.Token);
            if (preparations != 1 || browserWrites != 1 || nativeWrites != 2 || rejections != 2)
                throw new InvalidOperationException("Completed browser fallback was replayed or preparation was repeated.");
            Volatile.Write(ref denyNative, false);
            await native.SetLikedAsync(42, 10, true, timeout.Token);
            if (nativeWrites != 3 || browserWrites != 1 || !stages.Contains(SoundCloudRecoveryStage.BrowserCompleted))
                throw new InvalidOperationException("Requests did not return to native HTTP after browser fallback.");
            Console.WriteLine("NATIVE_SESSION_RECOVERY_OK: direct HTTP read, real WebView preparation, cookie handoff, native writes, bounded browser fallback and return to native; loopback fixture only");
        }
        finally
        {
            await MacEmbeddedBrowser.ClearProfileAsync(root);
            await BrowserPersistenceSmokeTest.DeleteFixtureProfileAsync(root);
        }
    }

    private sealed class FixtureRoutingHandler(Uri origin) : DelegatingHandler(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.Host != "api-v2.soundcloud.com") throw new InvalidOperationException("Recovery fixture tried a foreign host.");
            request.RequestUri = new Uri(origin, request.RequestUri.PathAndQuery);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
