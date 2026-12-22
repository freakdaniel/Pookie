using System.Text.RegularExpressions;
using Pookie.App.Browser;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class BrowserTemplateTests
{
    [Theory]
    [InlineData("/users/12345/conversations/67890/messages", "chat-thread")]
    [InlineData("/users/12345/conversations", "chat-list")]
    [InlineData("/users/12345/conversations/67890", "chat-action")]
    [InlineData("/media/secret/audio/private", "media")]
    [InlineData("/system-playlists/private-playlist", "system-playlists")]
    [InlineData("/search/tracks?q=private", "search")]
    [InlineData("/unexpected/private-key", "other")]
    public void HttpLogsUseFixedCategoriesInsteadOfUserSuppliedPaths(string path, string expected) =>
        Assert.Equal(expected, NativeRequestLog.Route(path));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProductionBrowserTemplateSuppliesEveryInjectedValue(bool audio)
    {
        var script = BrowserRequestScript.Read(new("fixture", "fixture-token", "Fixture"), "https://soundcloud.com", audio);
        Assert.DoesNotMatch(new Regex("__POOKIE_[A-Z_]+__"), script);
        Assert.Contains("PookieTrackQuality", script);
        Assert.Contains("playlist-edit", script);
        Assert.Equal(audio, script.Contains("requestMediaKeySystemAccess"));
        Assert.Contains("querySelectorAll('audio,video')", script);
    }

    [Fact]
    public void OnlyWindowsLoadsTheWebViewPlayerByDefault()
    {
        var script = BrowserRequestScript.Read(null, "https://soundcloud.com");
        Assert.Equal(OperatingSystem.IsWindows(), script.Contains("requestMediaKeySystemAccess"));
    }

    [Fact]
    public void PlaylistPreparationAcceptsOneOrderedSnapshotPerCommand()
    {
        const string origin = "https://soundcloud.com";
        var bridge = new BrowserRequestBridge();
        var command = new BrowserRequestCommand(Guid.NewGuid().ToString("N"), "playlist-add", 42, 90, PlaylistId: 11);
        var first = new BrowserRequestEvent("snapshot-chunk", command.Id, Chunk: """{"id":11,"user":{"id":42},""");
        var end = new BrowserRequestEvent("snapshot-end", command.Id, Chunk: """ "track_count":1,"tracks":[{"id":8}]}""", ChunkIndex: 1);

        bridge.Dispatch(command, origin);
        Assert.True(bridge.Handle(end, origin, out var rejected));
        Assert.Contains(",false,null,", rejected);
        Assert.True(bridge.Handle(first, origin, out var ignored));
        Assert.Null(ignored);

        bridge.Dispatch(command, origin);
        Assert.True(bridge.Handle(first, origin, out var partial));
        Assert.Null(partial);
        Assert.True(bridge.Handle(end, origin, out var reply));
        Assert.Contains(",true,", reply);
        Assert.Contains("[8,90]", reply);
        Assert.True(bridge.Handle(end, origin, out var replay));
        Assert.Null(replay);
    }

    [Fact]
    public void BrowserManifestUsesTheRequestedSourceAndRejectsUnsupportedTimelines()
    {
        const string origin = "https://soundcloud.com";
        const string source = "https://media.sndcdn.com/folder/track.m3u8";
        var bridge = new BrowserRequestBridge();
        var id = Guid.NewGuid().ToString("N");
        var command = new BrowserRequestCommand(id, "audio", Audio: new("start", id, source, "fixture"));
        var manifest = $"""
            #EXTM3U
            #EXT-X-MAP:URI="init.mp4"
            #EXT-X-KEY:METHOD=SAMPLE-AES-CTR,KEYFORMAT="urn:uuid:edef8ba9-79d6-4ace-a3c8-27dcd51d21ed",URI="data:;base64,{Convert.ToBase64String(new byte[32])}"
            #EXTINF:2,
            first.mp4
            #EXT-X-ENDLIST
            """;
        string? Prepare(string text)
        {
            bridge.Dispatch(command, origin);
            Assert.True(bridge.Handle(new("snapshot-end", id, Chunk: text), origin, out var reply));
            return reply;
        }
        Assert.Contains("https://media.sndcdn.com/folder/first.mp4", Prepare(manifest));
        Assert.Contains(",false,null,", Prepare(manifest.Replace("#EXTINF", "#EXT-X-DISCONTINUITY\n#EXTINF")));
        Assert.Contains(",false,null,", Prepare(manifest.Replace("first.mp4", "https://other.invalid/file")));
    }

    [Fact]
    public void FixtureOriginsAreSubstitutedIndependentlyOfScriptFormatting()
    {
        const string origin = "https://fixture.invalid";
        var requests = BrowserRequestScript.Read(new("fixture", "fixture-token", "Fixture"), origin);
        var login = LoginCaptureScript.Read(origin);
        Assert.Equal(3, Regex.Matches(requests, Regex.Escape(origin)).Count);
        Assert.Equal(2, Regex.Matches(login, Regex.Escape(origin)).Count);
        Assert.DoesNotContain("__POOKIE_", requests);
        Assert.DoesNotContain("__POOKIE_", login);
    }

    [Fact]
    public void MacWebsiteProfilesHaveStableDistinctIdentifiersWithoutLoadingWebKit()
    {
        var profile = Path.Combine(Path.GetTempPath(), "pookie-profile-identity", "A");
        Assert.Equal(MacEmbeddedBrowser.ProfileIdentifier(profile), MacEmbeddedBrowser.ProfileIdentifier(profile + Path.DirectorySeparatorChar));
        Assert.NotEqual(MacEmbeddedBrowser.ProfileIdentifier(profile), MacEmbeddedBrowser.ProfileIdentifier(profile + "-other"));
        Assert.True(Guid.TryParse(MacEmbeddedBrowser.ProfileIdentifier(profile), out _));
    }
}
