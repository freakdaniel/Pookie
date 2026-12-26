using System.Net;
using Pookie.App.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Pookie.App.Storage;

namespace Pookie.App.Browser;

internal static class BrowserPersistenceSmokeTest
{
    public static async Task RunAsync(MainWindow host)
    {
        if (OperatingSystem.IsMacOS() && !OperatingSystem.IsMacOSVersionAtLeast(14))
        {
            Console.WriteLine("BROWSER_PERSISTENCE_SKIPPED: macOS 14 is required for separate persistent WKWebsiteDataStores.");
            return;
        }
        if (OperatingSystem.IsLinux()) await VerifyProfileAsync(host, "WebKit");
        await VerifyProfileAsync(host, "InfiniFrame");
    }

    private static async Task VerifyProfileAsync(MainWindow host, string previousName)
    {
        var root = Directory.CreateTempSubdirectory("pookie-persistence-test-").FullName;
        var paths = new AppDataPaths(root);
        var previousPath = Path.Combine(paths.Browser, previousName);
        var expectedPath = Path.Combine(paths.Browser, "Default");
        string Resolve() => BrowserProfile.ResolvePath(paths, OperatingSystem.IsLinux(), null);
        try
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            await using var app = builder.Build();
            var challenges = 0;
            var requests = 0;
            var rotated = false;
            app.MapGet("/login", async context =>
            {
                context.Response.Cookies.Append("oauth_token", "fixture-token", new CookieOptions { MaxAge = TimeSpan.FromDays(7) });
                context.Response.Cookies.Append("datadome", "fixture-initial", new CookieOptions { MaxAge = TimeSpan.FromDays(7) });
                context.Response.ContentType = "text/html";
                await context.Response.WriteAsync("""
                    <!doctype html><html lang="en"><title>Local Pookie login fixture</title><script>
                    localStorage.setItem('ddSession_datadome','fixture-initial');
                    window.ddoptions={sessionByHeader:true};
                    window.__sc_hydration=[{hydratable:'apiClient',data:{id:'fixtureid'}}];
                    </script></html>
                    """);
            });
            // This endpoint must never issue a replacement cookie or seed localStorage.
            app.MapGet("/restore", () => Results.Content("""
                <!doctype html><html lang="en"><title>Restore existing sign-in</title><script>
                if (localStorage.getItem('ddSession_datadome') === 'fixture-initial')
                    window.__sc_hydration=[{hydratable:'apiClient',data:{id:'fixtureid'}}];
                </script></html>
                """, "text/html"));
            app.MapGet("/", async context =>
            {
                context.Response.ContentType = "text/html";
                await context.Response.WriteAsync("""
                    <!doctype html><html><title>Local Pookie persistence fixture</title><script>
                    window.ddSbh=true;window.dataDomeOptions={ddCookieSessionName:'ddSession_datadome'};
                    const original=window.fetch.bind(window);
                    window.fetch=async (...args)=>{
                      args[1].headers['x-fixture-session']=localStorage.getItem('ddSession_datadome') || 'missing';
                      args[1].headers['x-fixture-cookie']=document.cookie.includes('datadome=fixture-rotated') ? 'rotated' :
                        document.cookie.includes('datadome=fixture-initial') ? 'initial' : 'missing';
                      const response=await original(...args);
                      if(response.status===403){
                        window.dispatchEvent(new CustomEvent('dd_blocked',{detail:{challengeType:'device_check'}}));
                        setTimeout(()=>{
                          document.cookie='datadome=fixture-rotated; Path=/; Max-Age=604800';
                          localStorage.setItem('ddSession_datadome','fixture-rotated');
                          window.dispatchEvent(new Event('dd_response_passed'));
                        },350);
                      }
                      return response;
                    };
                    window.dispatchEvent(new Event('dd_ready'));
                    setTimeout(()=>window.dispatchEvent(new Event('dd_post_done')),100);
                    </script></html>
                    """);
            });
            app.MapGet("/me", (HttpContext context) =>
            {
                if (context.Request.Headers["x-fixture-session"] != (rotated ? "fixture-rotated" : "fixture-initial") ||
                    context.Request.Headers["x-fixture-cookie"] != (rotated ? "rotated" : "initial"))
                    return Results.StatusCode(412);
                return Results.Json(new { id = 42, username = "fixture" });
            });
            app.MapPut("/users/42/track_likes/90", (HttpContext context) =>
            {
                Interlocked.Increment(ref requests);
                if (context.Request.Headers["x-fixture-session"] == "fixture-initial")
                { Interlocked.Increment(ref challenges); return Results.StatusCode(403); }
                if (context.Request.Headers["x-fixture-session"] != "fixture-rotated") return Results.StatusCode(412);
                rotated = true;
                return Results.NoContent();
            });
            await app.StartAsync();
            var uri = app.Urls.Single();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            var login = await host.ProbeLoginAsync(timeout.Token, uri + "/login", previousPath);
            if (login.DataDomeClientId != "fixture-initial") throw new InvalidOperationException("Login protection state missing");
            var profile = Resolve();
            // WebView2 may retain handles briefly after the login window closes.
            for (var attempt = 0; OperatingSystem.IsWindows() && profile != expectedPath && attempt < 30; attempt++)
            {
                await Task.Delay(100, timeout.Token);
                profile = Resolve();
            }
            if (profile != expectedPath || Directory.Exists(previousPath))
                throw new InvalidOperationException("The saved profile did not reach its expected directory.");
            var restored = await host.ProbeRestoreAsync(timeout.Token, uri + "/restore", profile);
            if (restored?.AccessToken != login.AccessToken) throw new InvalidOperationException("Persistent WebView profile could not restore without a session vault");
            var staleLogin = login with { };
            if (OperatingSystem.IsWindows())
            {
                using var vault = SessionVault.Open(paths);
                vault.Save(staleLogin);
            }
            await using (var first = new NativeBrowserSession(host.Window, login, uri + "/", profile))
            {
                await first.GetMeAsync(timeout.Token);
                await first.SetLikedAsync(42, 90, true, timeout.Token);
                if (first.Account.DataDomeClientId != "fixture-rotated") throw new InvalidOperationException("Rotated protection session not exported");
            }
            // Deliberately reuse the old login token: durable website state must take precedence.
            if (OperatingSystem.IsWindows())
            {
                using var vault = SessionVault.Open(paths);
                staleLogin = vault.Load() ?? throw new InvalidOperationException("Windows lost the saved login after worker shutdown.");
            }
            if (Resolve() != profile) throw new InvalidOperationException("A restart selected another profile.");
            await using (var restartedBrowser = new NativeBrowserSession(host.Window, staleLogin, uri + "/", profile))
            {
                await restartedBrowser.GetMeAsync(timeout.Token);
                await restartedBrowser.SetLikedAsync(42, 90, true, timeout.Token);
                if (restartedBrowser.Account.DataDomeClientId != "fixture-rotated") throw new InvalidOperationException("Latest session not restored after restart");
            }
            if (challenges != 1 || requests != 3) throw new InvalidOperationException("Restart requested another browser challenge");
            Console.WriteLine($"BROWSER_PERSISTENCE_OK: {previousName} -> Default, cookies/localStorage, challenge rotation, embedded view shutdown, restart with stale login token and protected action without another check");
        }
        finally
        {
            await MacEmbeddedBrowser.ClearProfileAsync(Directory.Exists(expectedPath) ? expectedPath : previousPath);
            await DeleteFixtureProfileAsync(root);
        }
    }

    internal static async Task DeleteFixtureProfileAsync(string root)
    {
        var target = Path.GetFullPath(root);
        var temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(Path.GetDirectoryName(target), temp, comparison) ||
            !Path.GetFileName(target).StartsWith("pookie-persistence-test-", StringComparison.Ordinal))
            throw new InvalidOperationException("Fixture cleanup escaped its temporary directory");
        for (var attempt = 0; ; attempt++)
        {
            try { Directory.Delete(target, recursive: true); return; }
            catch (Exception error) when (OperatingSystem.IsWindows() && attempt < 19 && error is IOException or UnauthorizedAccessException)
            {
                // Chromium can retain its metrics file briefly after controller shutdown.
                // No file-unlock notification is exposed; this bounded I/O backoff only cleans fixture resources.
                await Task.Delay(100);
            }
        }
    }
}
