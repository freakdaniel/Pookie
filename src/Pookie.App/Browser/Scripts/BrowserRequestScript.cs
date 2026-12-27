using System.Reflection;
using System.Text.Json;
using Pookie.SoundCloud;

namespace Pookie.App.Browser;

internal static class BrowserScript
{
    internal static string Load(string name)
    {
        using var input = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Pookie.App.Browser.Scripts.{name}.js")
            ?? throw new InvalidOperationException($"Missing browser script: {name}");
        using var reader = new StreamReader(input);
        return reader.ReadToEnd();
    }

    internal static string Quote(string value) => JsonSerializer.Serialize(value, SoundCloudJson.Default.String);

    internal static string WithOrigins(string name, string origin) => Load(name)
        .Replace("__POOKIE_SITE_ORIGIN__", Quote(origin))
        .Replace("__POOKIE_API_ORIGIN__", Quote(origin == "https://soundcloud.com" ? "https://api-v2.soundcloud.com" : origin));
}

internal static class BrowserRequestScript
{
    /// <summary>Assembles the embedded WebView script for the supplied origin, optionally including audio playback</summary>
    /// <param name="account">Account snapshot available to the page</param>
    /// <param name="origin">Trusted page origin</param>
    /// <param name="includeAudio">Whether to install audio playback support</param>
    /// <param name="dispatchKey">Optional key identifying the page dispatcher</param>
    /// <returns>Browser request script configured for the supplied session</returns>
    public static string Read(WebSession? account, string origin, bool? includeAudio = null, string? dispatchKey = null)
    {
        var requests = BrowserScript.WithOrigins("browser-requests", origin)
            .Replace("__POOKIE_GRAPH_ORIGIN__", BrowserScript.Quote(origin == "https://soundcloud.com" ? "https://graph.soundcloud.com" : origin))
            .Replace("__POOKIE_VALIDATORS__", BrowserScript.Load("browser-validation"))
            .Replace("__POOKIE_STUDIO__", BrowserScript.Load("browser-studio"))
            .Replace("__POOKIE_OPERATIONS__", BrowserScript.Load("browser-operations"))
            .Replace("__POOKIE_ARTIST_INSIGHTS__", BrowserScript.Quote(ArtistInsights.Query))
            .Replace("__POOKIE_TRACK_COMMENTS__", BrowserScript.Quote(TrackReadQueries.Comments))
            .Replace("__POOKIE_TRACK_REPLIES__", BrowserScript.Quote(TrackReadQueries.Replies))
            .Replace("__POOKIE_TRACK_SIDEBAR__", BrowserScript.Quote(TrackReadQueries.Sidebar))
            .Replace("__POOKIE_TRACK_QUALITY__", BrowserScript.Quote(TrackReadQueries.Quality))
            .Replace("__POOKIE_DISPATCH_KEY__", BrowserScript.Quote(dispatchKey ?? Guid.NewGuid().ToString("N")))
            .Replace("__POOKIE_COMMENT_CREATE__", BrowserScript.Quote(CommentWriteQueries.Create))
            .Replace("__POOKIE_COMMENT_DELETE__", BrowserScript.Quote(CommentWriteQueries.Delete))
            .Replace("__POOKIE_ACCOUNT__", account == null ? "__POOKIE_ACCOUNT__" : JsonSerializer.Serialize(account.BrowserSnapshot(), SoundCloudJson.Default.WebSession));
        // Only the Windows fallback uses WebView playback. The other platforms
        // still need to silence media started by the hidden website.
        var media = (includeAudio ?? OperatingSystem.IsWindows()) ? ReadAudio() : BrowserScript.Load("silence-page");
        return media + "\n" + requests;
    }

    internal static string ReadAudio() => BrowserScript.Load("browser-audio")
        .Replace("__POOKIE_MEDIA__", BrowserScript.Load("browser-media"))
        .Replace("__POOKIE_NORMALIZATION_MODULE__", BrowserScript.Quote(BrowserScript.Load("audio-normalization")));
}
