using System.Net;
using System.Text.Json;
using Xunit;

namespace Pookie.SoundCloud.Tests;

public sealed class GoPlusCatalogTests
{
    [Fact]
    public async Task PartialTierResponseLeavesMissingTracksEligibleForTheNextLookup()
    {
        using var http = new HttpClient(new MetadataHandler(
            """{"id":1,"tracks":[{"id":41,"title":"Test","policy":"BLOCK"},{"id":42,"title":"Test","policy":"SNIP"},{"id":43,"title":"Test","policy":"BLOCK"}]}""",
            """{"id":42,"policy":"SNIP"}""", """{"id":43,"policy":"BLOCK"}"""));
        var calls = 0;
        var api = new SoundCloudWebClient(http, "public")
        {
            RegionalTierLookup = (ids, _) =>
            {
                if (++calls == 1) return Task.FromResult<(long[], long[])>(([41], [42]));
                Assert.Equal([43L], ids);
                return Task.FromResult<(long[], long[])>(([43], []));
            }
        };
        var first = await api.GetCollectionTracksAsync(LibraryData.FromPlaylist(new() { Id = 1 }));
        Assert.Equal([true, false, false], first.Tracks.Select(t => t.IsGoPlus));
        Assert.False((await api.GetTrackAsync(42)).IsGoPlus);
        Assert.True((await api.GetTrackAsync(43)).IsGoPlus);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ConfirmedTierSurvivesNetworkChangeAndRestartWithoutRestoringAuthorization()
    {
        var directory = Directory.CreateTempSubdirectory("pookie-tier-");
        try
        {
            var handler = new MetadataHandler(
                """{"collection":[{"id":257047790,"title":"Mary, Did You Know?","policy":"SNIP","monetization_model":"SUB_HIGH_TIER","track_authorization":"old"}]}""",
                """
                {"id":1,"title":"Mix","tracks":[
                    {"id":257047790,"title":"Mary, Did You Know?","policy":"BLOCK","monetization_model":"NOT_APPLICABLE"},
                    {"id":718242412,"title":"Regional","policy":"BLOCK","monetization_model":"NOT_APPLICABLE"},
                    {"id":3,"title":"Preview","policy":"SNIP","duration":30000,"full_duration":200000}]}
                """,
                """{"id":257047790,"policy":"BLOCK","track_authorization":"new"}""",
                """{"id":257047790,"policy":"BLOCK"}""",
                """{"id":257047790,"policy":"BLOCK"}""");
            using var http = new HttpClient(handler);
            SoundCloudWebClient Client() => new(http, "public") { GoPlusCacheDirectory = directory.FullName };
            Assert.True(Assert.Single((await Client().SearchResultsAsync("Mary")).Items).Track!.IsGoPlus);
            var file = Assert.Single(directory.GetFiles());
            using var cache = JsonDocument.Parse(await File.ReadAllTextAsync(file.FullName));
            var field = Assert.Single(cache.RootElement.EnumerateObject());
            Assert.Equal("257047790", field.Name);
            Assert.True(field.Value.TryGetInt64(out _));

            var api = Client();
            var playlist = await api.GetCollectionTracksAsync(LibraryData.FromPlaylist(new() { Id = 1 }));
            Assert.Equal([true, false, false], playlist.Tracks.Select(t => t.IsGoPlus));
            var fresh = await api.GetTrackAsync(257047790);
            Assert.True(fresh.IsGoPlus);
            Assert.Equal("BLOCK", fresh.Policy);
            Assert.Equal("new", fresh.TrackAuthorization);
            var error = await Assert.ThrowsAsync<SoundCloudException>(() =>
                new SoundCloudStreamResolver(api, api).ResolveAsync(257047790));
            Assert.True(error.TrackUnavailable);
            Assert.Equal(4, handler.Calls);
            await api.ClearGoPlusCacheAsync();
            Assert.Empty(directory.GetFiles());
            Assert.False((await api.GetTrackAsync(257047790)).IsGoPlus);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task PlaylistExpansionKeepsConfirmedGoPlusButAcceptsAnExplicitFreeTier()
    {
        using var http = new HttpClient(new MetadataHandler(
            """
            {"id":1,"title":"Mix","tracks":[
              {"id":42,"monetization_model":"SUB_HIGH_TIER","policy":"SNIP"},
              {"id":43,"monetization_model":"SUB_HIGH_TIER","policy":"SNIP"},
              {"id":42,"monetization_model":"SUB_HIGH_TIER","policy":"SNIP"}]}
            """,
            """
            [{"id":43,"title":"Now free","monetization_model":"AD_SUPPORTED","policy":"MONETIZE"},
             {"id":42,"title":"Restricted","monetization_model":"NOT_APPLICABLE","policy":"BLOCK"}]
            """));
        var api = new SoundCloudWebClient(http, "public");
        var page = await api.GetCollectionTracksAsync(LibraryData.FromPlaylist(new() { Id = 1 }));
        Assert.Equal([42L, 43L, 42L], page.Tracks.Select(t => t.Id));
        Assert.Equal([true, false, true], page.Tracks.Select(t => t.IsGoPlus));
    }

    [Theory]
    [InlineData("AD_SUPPORTED", "MONETIZE")]
    [InlineData("BLACKBOX", "MONETIZE")]
    [InlineData("NOT_APPLICABLE", "ALLOW")]
    public async Task ExplicitFreeAccessClearsPreviouslyConfirmedTier(string model, string policy)
    {
        using var http = new HttpClient(new MetadataHandler(
            """{"id":42,"monetization_model":"SUB_HIGH_TIER","policy":"SNIP"}""",
            $$"""{"id":42,"monetization_model":"{{model}}","policy":"{{policy}}"}""",
            """{"id":42,"policy":"BLOCK"}"""));
        var api = new SoundCloudWebClient(http, "public");
        Assert.True((await api.GetTrackAsync(42)).IsGoPlus);
        Assert.False((await api.GetTrackAsync(42)).IsGoPlus);
        Assert.False((await api.GetTrackAsync(42)).IsGoPlus);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("{\"42\":1}")]
    [InlineData("{\"42\":9223372036854775807}")]
    public async Task InvalidOrExpiredCacheCannotBlockAnUnknownTrack(string contents)
    {
        var directory = Directory.CreateTempSubdirectory("pookie-tier-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "go-plus.json"), contents);
            using var http = new HttpClient(new MetadataHandler("""{"id":42,"policy":"BLOCK"}"""));
            var api = new SoundCloudWebClient(http, "public") { GoPlusCacheDirectory = directory.FullName };
            Assert.False((await api.GetTrackAsync(42)).IsGoPlus);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task ColdPlaylistAndConcurrentDetailWaitForOneCheckBeforePublishing()
    {
        var directory = Directory.CreateTempSubdirectory("pookie-tier-");
        try
        {
            using var http = new HttpClient(new MetadataHandler(
                """
                {"id":1,"tracks":[
                  {"id":1,"title":"Hidden","policy":"BLOCK","monetization_model":"NOT_APPLICABLE"},
                  {"id":1,"title":"Duplicate","policy":"BLOCK"},
                  {"id":2,"title":"Preview","access":"preview"},
                  {"id":3,"title":"Free","policy":"ALLOW"},
                  {"id":4,"title":"Private","sharing":"private","policy":"BLOCK"},
                  {"id":5,"title":"Already known","monetization_model":"SUB_HIGH_TIER","policy":"SNIP"},
                  {"id":6,"title":"Ordinary restriction","policy":"BLOCK","monetization_model":"BLACKBOX"}]}
                """,
                """{"id":1,"policy":"BLOCK","track_authorization":"local"}""",
                """{"id":1,"policy":"BLOCK"}""",
                """{"id":9,"policy":"BLOCK"}"""));
            SoundCloudWebClient Client() => new(http, "public") { GoPlusCacheDirectory = directory.FullName };
            var api = Client();
            var started = new TaskCompletionSource<long[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            var result = new TaskCompletionSource<long[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            api.RegionalGoPlusLookup = (ids, _) =>
            {
                Interlocked.Increment(ref calls);
                started.TrySetResult(ids);
                return result.Task;
            };
            var timeout = TimeSpan.FromSeconds(5);
            var loading = api.GetCollectionTracksAsync(LibraryData.FromPlaylist(new() { Id = 1 }));
            Assert.Equal([1L, 2L], (await started.Task.WaitAsync(timeout)).Order());
            var detailLoading = api.GetTrackAsync(1);
            Assert.False(loading.IsCompleted);
            Assert.False(detailLoading.IsCompleted);
            result.SetResult([1, 9]);
            var page = await loading.WaitAsync(timeout);
            var detail = await detailLoading.WaitAsync(timeout);
            Assert.Equal(1, calls);
            Assert.Equal([true, true, false, false, false, true, false], page.Tracks.Select(t => t.IsGoPlus));
            Assert.True(detail.IsGoPlus);
            Assert.Equal("local", detail.TrackAuthorization);
            Assert.Equal("BLOCK", detail.Policy);
            var restarted = Client();
            Assert.True((await restarted.GetTrackAsync(1)).IsGoPlus);
            Assert.False((await restarted.GetTrackAsync(9)).IsGoPlus);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task FailedLookupCanRetryOnNextPageAndDuplicateIdsAreCheckedOnce()
    {
        var rows = Enumerable.Range(1, 51).Select(id => new { id, title = "Restricted", policy = "BLOCK" });
        var json = JsonSerializer.Serialize(new { id = 1, tracks = rows.Concat(rows) });
        using var http = new HttpClient(new MetadataHandler(json, json, json));
        var api = new SoundCloudWebClient(http, "public");
        var batches = new List<long[]>();
        api.RegionalGoPlusLookup = (ids, _) =>
        {
            batches.Add(ids);
            if (batches.Count == 1) throw new HttpRequestException();
            return Task.FromResult(new long[] { 51 });
        };
        var item = LibraryData.FromPlaylist(new() { Id = 1 });
        var first = await api.GetCollectionTracksAsync(item);
        Assert.DoesNotContain(first.Tracks, t => t.IsGoPlus);
        var second = await api.GetCollectionTracksAsync(item);
        Assert.Equal(2, second.Tracks.Count(t => t.IsGoPlus));
        await api.GetCollectionTracksAsync(item);
        Assert.Equal(2, batches.Count);
        Assert.All(batches, batch => Assert.Equal(Enumerable.Range(1, 51).Select(i => (long)i), batch.Order()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StaleResponseAfterClearOrExplicitFreeAccessIsDiscarded(bool clear)
    {
        using var http = new HttpClient(new MetadataHandler("""{"id":1,"policy":"BLOCK"}""",
            """{"id":1,"policy":"ALLOW"}"""));
        var api = new SoundCloudWebClient(http, "public");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.RegionalGoPlusLookup = async (ids, _) =>
        {
            started.SetResult();
            await release.Task;
            return ids;
        };
        var first = api.GetTrackAsync(1);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (clear) await api.ClearGoPlusCacheAsync();
        else await api.GetTrackAsync(1).WaitAsync(TimeSpan.FromSeconds(2));
        release.SetResult();
        Assert.False((await first).IsGoPlus);
    }

    [Fact]
    public async Task CancellingPageStopsLookupWhileOrdinaryTracksLoadIndependently()
    {
        using var http = new HttpClient(new MetadataHandler("""{"id":1,"policy":"BLOCK"}""", """{"id":2,"policy":"ALLOW"}"""));
        var api = new SoundCloudWebClient(http, "public");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.RegionalGoPlusLookup = async (ids, token) =>
        {
            started.SetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { stopped.SetResult(); }
            return ids;
        };
        using var cancel = new CancellationTokenSource();
        var loading = api.GetTrackAsync(1, cancel.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False((await api.GetTrackAsync(2).WaitAsync(TimeSpan.FromSeconds(2))).IsGoPlus);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loading);
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
    }

    private sealed class MetadataHandler(params string[] responses) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(responses[Calls++]) });
    }
}
