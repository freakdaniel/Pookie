using System.Net;
using System.Text.Json;
using Xunit;

namespace Pookie.SoundCloud.Tests;

public sealed class UserProfileTests
{
    private sealed class Handler(Func<Uri, string> read) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(read(request.RequestUri!)) });
    }
    private static SoundCloudWebClient Client(HttpClient http) => new(http) { Session = new("fixture", "fixture-token", "Test") };
    [Theory]
    [InlineData("consumer-high-tier", true)]
    [InlineData("consumer-high-dj-tier", true)]
    [InlineData("consumer-mid-tier", false)]
    [InlineData("free", false)]
    [InlineData(null, false)]
    public async Task ListeningPlanIsIndependentOfArtistPro(string? plan, bool expected)
    {
        using var http = new HttpClient(new Handler(_ => JsonSerializer.Serialize(new
        {
            id = 42, badges = new { pro_unlimited = true },
            consumer_subscription = plan == null ? null : new { product = new { id = plan } }
        })));
        var account = await Client(http).GetMeAsync();
        Assert.True(account.HasArtistPro);
        Assert.Equal(expected, account.HasGoPlus);
    }

    [Fact]
    public async Task HydratesProfileAndFiltersWebLinks()
    {
        using var http = new HttpClient(new Handler(uri => uri.AbsolutePath.EndsWith("web-profiles") ? """
            [{"url":"https://example.com","title":"Website","service":"personal"},{"url":"javascript:alert(1)"},{"url":"https://example.com"}]
            """ : """
            {"id":7,"username":"Artist","full_name":"Full name","description":"Bio 🎧","city":"Berlin","country_code":"DE","verified":true,
             "followers_count":21,"followings_count":4,"track_count":12,"likes_count":3,"playlist_count":2,
             "visuals":{"visuals":[{"visual_url":"https://i1.sndcdn.com/banner.jpg"}]}}
            """));
        var client = Client(http); var user = await client.GetUserAsync(7);
        Assert.Equal("Full name", user.FullName); Assert.True(user.Verified); Assert.Equal(4, user.FollowingsCount);
        Assert.Equal("https://i1.sndcdn.com/banner.jpg", user.BannerUrl);
        var link = Assert.Single(await client.GetUserLinksAsync(7)); Assert.Equal("https://example.com", link.Url);
    }
    [Theory]
    [InlineData("{}", false, false)]
    [InlineData("{\"verified\":true}", true, false)]
    [InlineData("{\"badges\":{\"verified\":true}}", true, false)]
    [InlineData("{\"badges\":{\"pro_unlimited\":true}}", false, true)]
    [InlineData("{\"badges\":{\"pro\":true,\"creator_mid_tier\":true}}", false, false)]
    [InlineData("{\"creator_subscription\":{\"product\":{\"id\":\"creator-pro-unlimited\"}}}", false, true)]
    [InlineData("{\"creator_subscriptions\":[null,{\"product\":{\"id\":\"creator-pro-unlimited\"}}]}", false, true)]
    [InlineData("{\"creator_subscription\":{\"product\":{\"id\":\"go-plus\"}},\"creator_subscriptions\":[{\"product\":null}]}", false, false)]
    [InlineData("{\"verified\":true,\"badges\":{\"pro_unlimited\":true,\"verified\":true},\"creator_subscription\":{\"product\":{\"id\":\"creator-pro-unlimited\"}}}", true, true)]
    public void VerificationAndArtistProRemainIndependent(string fields, bool verified, bool artistPro)
    {
        var user = JsonSerializer.Deserialize(fields, SoundCloudJson.Default.SoundCloudUser)!;
        Assert.Equal(verified, user.IsVerified);
        Assert.Equal(artistPro, user.HasArtistPro);
        Assert.Equal(artistPro, user.EffectiveUploadQuota?.UnlimitedDuration == true);
        var restored = JsonSerializer.Deserialize(JsonSerializer.Serialize(user, SoundCloudJson.Default.SoundCloudUser), SoundCloudJson.Default.SoundCloudUser)!;
        Assert.Equal(verified, restored.IsVerified);
        Assert.Equal(artistPro, restored.HasArtistPro);
    }

    [Theory]
    [InlineData("activity", "/stream/users/7")]
    [InlineData("tracks", "/users/7/tracks")]
    [InlineData("albums", "/users/7/albums")]
    [InlineData("playlists", "/users/7/playlists_without_albums")]
    [InlineData("reposts", "/stream/users/7/reposts")]
    [InlineData("likes", "/users/7/likes")]
    [InlineData("followers", "/users/7/followers")]
    [InlineData("following", "/users/7/followings")]
    public async Task SectionsUseScopedReadRoutes(string section, string path)
    {
        Assert.True(BrowserRequestCommand.IsReadUrl("https://api-v2.soundcloud.com" + path));
        using var http = new HttpClient(new Handler(uri =>
        {
            Assert.Equal(path, uri.AbsolutePath);
            return section is "followers" or "following" ? """{"collection":[{"id":9,"username":"Listener"}]}""" :
                """{"collection":[{"track":{"id":1,"title":"One"}},{"track":{"id":1,"title":"Duplicate"}}]}""";
        }));
        Assert.Single((await Client(http).GetUserSectionAsync(7, section)).Items);
    }
    [Fact]
    public async Task SuppressedUploadsWaitForPublicMetadataAndKeepTheLocalCursor()
    {
        const string next = "https://api-v2.soundcloud.com/users/7/tracks?offset=60";
        using var http = new HttpClient(new Handler(_ => $$"""{"collection":[],"next_href":"{{next}}"}"""));
        var client = Client(http);
        var completion = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.RegionalProfileLookup = (uri, visible, _) =>
        {
            Assert.Equal(0, visible);
            Assert.Equal("https://api-v2.soundcloud.com/users/7/tracks?limit=30&linked_partitioning=1&offset=2025-01-31T05%3A00%3A00.000Z%2Ctracks%2C42", uri.AbsoluteUri);
            return completion.Task;
        };
        var pending = client.GetUserSectionAsync(7, "tracks",
            "https://api-v2.soundcloud.com/users/7/tracks?offset=2025-01-31T05%3A00%3A00.000Z%2Ctracks%2C42&client_id=local&secret_token=private",
            publicTrackCount: 351);
        Assert.False(pending.IsCompletedSuccessfully);
        completion.SetResult(JsonSerializer.Deserialize<JsonElement>("""
            {"collection":[{"id":42,"title":"Paid","monetization_model":"SUB_HIGH_TIER","track_authorization":"remote","media":{"transcodings":[]},"policy":"ALLOW"},
                {"id":43,"title":"Other","monetization_model":"AD_SUPPORTED"}],"next_href":"https://other.invalid/"}
            """));
        var page = await pending;
        Assert.Equal(next, page.NextHref);
        Assert.Equal(new[] { true, false }, page.Items.Select(item => item.Track!.IsGoPlus));
        Assert.Null(page.Items[0].Track!.TrackAuthorization);
        Assert.Null(page.Items[0].Track!.Media);
        Assert.Null(page.Items[0].Track!.Policy);
    }

    [Fact]
    public async Task AlbumsRestoreTheFilteredLastPageAndOpenFromItsCompleteTrackIds()
    {
        const string cursor = "https://api-v2.soundcloud.com/users/7/albums?offset=60&client_id=local";
        using var http = new HttpClient(new Handler(uri => uri.AbsolutePath switch
        {
            "/users/7/albums" => """{"collection":[]}""",
            "/tracks" when uri.Query.Contains("ids=12") => """[{"id":12,"title":"Second","policy":"BLOCK","monetization_model":"NOT_APPLICABLE"}]""",
            _ => throw new InvalidOperationException("Unexpected album lookup")
        }));
        var client = Client(http);
        client.RegionalProfileLookup = (uri, visible, _) =>
        {
            Assert.Equal(0, visible);
            Assert.Equal("https://api-v2.soundcloud.com/users/7/albums?limit=30&linked_partitioning=1&offset=60", uri.AbsoluteUri);
            return Task.FromResult<JsonElement?>(JsonSerializer.Deserialize<JsonElement>("""
                {"collection":[{"id":9,"kind":"playlist","is_album":true,"title":"Album","track_count":2,
                    "artwork_url":"https://i1.sndcdn.com/test.jpg","sharing":"public","tracks":[
                    {"id":11,"title":"First","track_authorization":"remote","policy":"ALLOW","media":{"transcodings":[]}},
                    {"id":12,"monetization_model":"SUB_HIGH_TIER"}]},
                    {"id":10,"kind":"playlist","is_album":true,"sharing":"private","title":"Private","tracks":[]}]}
                """));
        };
        var page = await client.GetUserSectionAsync(7, "albums", cursor, publicPlaylistCount: 65);
        Assert.Null(page.NextHref);
        var album = Assert.Single(page.Items);
        var detail = await client.GetCollectionDetailAsync(album);
        Assert.Equal(new[] { "First", "Second" }, detail.Tracks.Tracks.Select(track => track.Title));
        Assert.Null(detail.Tracks.Tracks[0].Media);
        Assert.Null(detail.Tracks.Tracks[0].TrackAuthorization);
        Assert.Null(detail.Tracks.Tracks[0].Policy);
        Assert.True(detail.Tracks.Tracks[1].IsGoPlus);
    }

    [Fact]
    public async Task AlbumReadsRespectLocalTierEvidenceAndLeaveOrdinaryPlaylistsAlone()
    {
        using var http = new HttpClient(new Handler(_ => """
            {"collection":[{"id":9,"kind":"playlist","title":"Collection","artwork_url":"https://i1.sndcdn.com/test.jpg",
                "track_count":1,"tracks":[{"id":11,"title":"First","monetization_model":"AD_SUPPORTED"}]}],
                "next_href":"https://api-v2.soundcloud.com/users/7/albums?offset=30"}
            """));
        var client = Client(http);
        client.RegionalProfileLookup = (_, _, _) => throw new InvalidOperationException();
        Assert.Single((await client.GetUserSectionAsync(7, "albums", publicPlaylistCount: 65)).Items);
        Assert.Single((await client.GetUserSectionAsync(7, "playlists", publicPlaylistCount: 65)).Items);
    }

    [Fact]
    public async Task CombinedPlaylistCountDoesNotImplyTheUserHasAlbums()
    {
        using var http = new HttpClient(new Handler(_ => """{"collection":[]}"""));
        var client = Client(http);
        client.RegionalProfileLookup = (_, _, _) => Task.FromResult<JsonElement?>(null);
        Assert.Empty((await client.GetUserSectionAsync(7, "albums", publicPlaylistCount: 1)).Items);
    }

    [Fact]
    public async Task SparseActivityPreservesLocalRepostsAndRegionalPublicationOrder()
    {
        using var http = new HttpClient(new Handler(_ => """
            {"collection":[{"type":"track-repost","created_at":"2026-02-02","track":{"id":8,"title":"Local","track_authorization":"local"}},
                {"type":"track-repost","created_at":"2025-01-01","track":{"id":9,"title":"Local only"}}],"next_href":"https://api-v2.soundcloud.com/stream/users/7?offset=30"}
            """));
        var client = Client(http);
        client.RegionalProfileLookup = (uri, visible, _) =>
        {
            Assert.Equal("/stream/users/7", uri.AbsolutePath);
            Assert.Equal(2, visible);
            return Task.FromResult<JsonElement?>(JsonSerializer.Deserialize<JsonElement>("""
                {"collection":[{"type":"track","created_at":"2026-03-01","track":{"id":5,"title":"Upload","monetization_model":"SUB_HIGH_TIER"}},
                    {"type":"track-repost","track":{"id":8,"title":"Remote","monetization_model":"BLACKBOX"}},
                    {"type":"playlist","created_at":"2026-01-01","playlist":{"id":4,"title":"Album","artwork_url":"https://i1.sndcdn.com/test.jpg","tracks":[]}}]}
                """));
        };
        var page = await client.GetUserSectionAsync(7, "activity", publicTrackCount: 351);
        Assert.Equal(new[] { "track:5", "track:8", "playlist:4", "track:9" }, page.Items.Select(item => item.Key));
        Assert.Equal(new[] { "track", "track-repost", "playlist", "track-repost" }, page.Items.Select(item => item.ActivityType));
        Assert.Equal(new[] { "2026-03-01", "2026-02-02", "2026-01-01", "2025-01-01" }, page.Items.Select(item => item.ActivityAt));
        Assert.Equal("local", page.Items[1].Track!.TrackAuthorization);
        Assert.Equal("BLACKBOX", page.Items[1].Track!.MonetizationModel);
    }

    [Fact]
    public async Task ShortPagesWithKnownTiersAndEndOfListDoNotProbeOtherRegions()
    {
        using var http = new HttpClient(new Handler(uri => uri.Query.Contains("offset=") ? """{"collection":[]}""" : """
            {"collection":[{"id":42,"title":"Paid","monetization_model":"SUB_HIGH_TIER"}],
             "next_href":"https://api-v2.soundcloud.com/users/7/tracks?offset=30"}
            """));
        var client = Client(http);
        client.RegionalProfileLookup = (_, _, _) => throw new InvalidOperationException();
        var page = await client.GetUserSectionAsync(7, "tracks", publicTrackCount: 351);
        Assert.True(Assert.Single(page.Items).Track!.IsGoPlus);
        var end = await client.GetUserSectionAsync(7, "tracks", page.NextHref, publicTrackCount: 351);
        Assert.Empty(end.Items);
        Assert.Null(end.NextHref);
    }

    [Fact]
    public async Task ProfileCancellationDoesNotPublishAnIncompletePage()
    {
        using var http = new HttpClient(new Handler(_ => """{"collection":[]}"""));
        using var cancellation = new CancellationTokenSource();
        var client = Client(http);
        client.RegionalProfileLookup = (_, _, token) =>
        {
            cancellation.Cancel();
            return Task.FromCanceled<JsonElement?>(token);
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetUserSectionAsync(7, "tracks", token: cancellation.Token, publicTrackCount: 10));
    }

    [Fact]
    public async Task RegionalFailureKeepsVisibleRowsAndAllowsRetryForMissingUploads()
    {
        using var http = new HttpClient(new Handler(uri => uri.AbsolutePath.StartsWith("/stream", StringComparison.Ordinal)
            ? """{"collection":[{"type":"track-repost","track":{"id":8,"title":"Repost"}}]}"""
            : """{"collection":[]}"""));
        var client = Client(http);
        client.RegionalProfileLookup = (_, _, _) => throw new HttpRequestException();
        var partial = await client.GetUserSectionAsync(7, "activity", publicTrackCount: 351);
        Assert.Single(partial.Items);
        Assert.True(partial.RegionalLookupFailed);
        await Assert.ThrowsAsync<SoundCloudException>(() => client.GetUserSectionAsync(7, "tracks", publicTrackCount: 351));
        client.RegionalProfileLookup = (_, _, _) => throw new InvalidOperationException();
        Assert.Empty((await client.GetUserSectionAsync(7, "tracks", publicTrackCount: 0)).Items);
        Assert.Empty((await client.GetUserSectionAsync(7, "tracks")).Items);
        Assert.Empty((await client.GetUserSectionAsync(7, "likes", publicTrackCount: 351)).Items);
        Assert.Single((await client.GetUserSectionAsync(7, "activity", publicTrackCount: 1)).Items);
    }

    [Fact]
    public async Task ActivityKeepsServerOrderAndRepostDateThroughEnrichment()
    {
        using var http = new HttpClient(new Handler(uri => uri.AbsolutePath == "/playlists/2" ? """{ "id":2,"title":"Collection","artwork_url":"https://i1.sndcdn.com/cover.jpg","tracks":[] }""" : """
            {"collection":[
                {"type":"track-repost","created_at":"2026-10-22T15:00:00Z","origin":{"id":3,"title":"Older release","created_at":"2020-01-01T00:00:00Z"}},
                {"type":"playlist","created_at":"2026-10-20T00:00:00Z","origin":{"kind":"playlist","id":2,"title":"Collection","tracks":[]}}
            ],"next_href":"https://api-v2.soundcloud.com/stream/users/7?cursor=next"}
            """));
        var result = await Client(http).GetUserSectionAsync(7, "activity");
        Assert.Equal(new[] { "track:3", "playlist:2" }, result.Items.Select(item => item.Key));
        Assert.Equal("track-repost", result.Items[0].ActivityType);
        Assert.Equal("2026-10-22T15:00:00Z", result.Items[0].ActivityAt);
        Assert.Equal("2020-01-01T00:00:00Z", result.Items[0].Track!.CreatedAt);
        Assert.Equal("playlist", result.Items[1].ActivityType);
        Assert.Equal("https://i1.sndcdn.com/cover.jpg", result.Items[1].ArtworkUrl);
        Assert.Contains("cursor=next", result.NextHref);
        await Assert.ThrowsAsync<SoundCloudException>(() => Client(http).GetUserSectionAsync(7, "activity", "https://api-v2.soundcloud.com/stream/users/8?cursor=next"));
    }
    [Theory]
    [InlineData("https://api-v2.soundcloud.com/users/8/tracks")]
    [InlineData("https://api-v2.soundcloud.com/users/7/likes")]
    [InlineData("https://evil.test/users/7/tracks")]
    public async Task RejectsForeignPaginationBeforeTransport(string cursor)
    {
        using var http = new HttpClient(new Handler(_ => throw new InvalidOperationException("Request must be rejected before sending")));
        await Assert.ThrowsAsync<SoundCloudException>(() => Client(http).GetUserSectionAsync(7, "tracks", cursor));
    }
    [Fact]
    public async Task UserCommentsHydrateTracksKeepUnavailableCommentsAndScopeCursor()
    {
        using var http = new HttpClient(new Handler(uri => uri.AbsolutePath == "/tracks" ? """[{"id":10,"title":"A track"}]""" : """
            {"collection":[{"id":1,"body":"Comment 🎧","track_id":10},{"id":2,"body":"Unavailable","track_id":11},{"id":1,"body":"Duplicate","track_id":10},{"id":3,"body":""}],
             "next_href":"https://api-v2.soundcloud.com/users/7/comments?cursor=next"}
            """));
        var result = await Client(http).GetUserCommentsAsync(7);
        Assert.Equal(2, result.Comments.Length); Assert.Equal("A track", result.Comments[0].Track!.Title);
        Assert.Equal("Unavailable", result.Comments[1].Comment.Body); Assert.Equal(11, result.Comments[1].Track!.Id);
        Assert.True(BrowserRequestCommand.IsReadUrl(result.NextHref));
        await Assert.ThrowsAsync<SoundCloudException>(() => Client(http).GetUserCommentsAsync(7, "https://api-v2.soundcloud.com/users/8/comments?cursor=next"));
        await Assert.ThrowsAsync<SoundCloudException>(() => Client(http).GetUserCommentsAsync(7, "https://api-v2.soundcloud.com/users/7/tracks?cursor=next"));
    }
    [Fact]
    public async Task SupportsProfileAndLinksButRejectsArbitraryUserEndpoints()
    {
        Assert.True(BrowserRequestCommand.IsReadUrl("https://api-v2.soundcloud.com/users/7"));
        Assert.True(BrowserRequestCommand.IsReadUrl("https://api-v2.soundcloud.com/users/soundcloud:users:7/web-profiles"));
        Assert.False(BrowserRequestCommand.IsReadUrl("https://api-v2.soundcloud.com/users/7/emails"));
        using var http = new HttpClient(new Handler(_ => """{"id":8,"username":"Wrong user"}"""));
        await Assert.ThrowsAsync<SoundCloudException>(() => Client(http).GetUserAsync(7));
    }
}
