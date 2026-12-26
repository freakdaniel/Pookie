using System.Net;
using System.Text.Json;
using Pookie.App;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class StudioUploadTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    public void Dispose() => folder.Delete(true);

    private StudioAudioFile Audio(string name, byte sample)
    {
        var path = Path.Combine(folder.FullName, name + ".m4a");
        var data = new byte[150000];
        Array.Fill(data, sample);
        File.WriteAllBytes(path, data);
        return new() { Path = path, Title = name, Bytes = data.Length, Duration = TimeSpan.FromSeconds(30) };
    }

    private sealed class Fixture : HttpMessageHandler, IStudioUploadTransport, IProgress<StudioUploadProgress>
    {
        internal readonly List<StudioUploadProgress> Progress = [];
        internal readonly List<StudioUploadRequest> Commands = [];
        internal readonly List<byte> Audio = [];
        internal string Url = "https://bucket.s3.amazonaws.com/upload?signature=test";
        internal string Header = "x-amz-acl";
        internal int FailTransfer, FailCreation;
        internal CancellationTokenSource? Cancel;
        public void Report(StudioUploadProgress value) => Progress.Add(value);

        public Task<JsonDocument> UploadStepAsync(long owner, StudioUploadRequest step, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Assert.Equal(42, owner);
            Assert.True(step.IsValid());
            Commands.Add(step);
            var id = Commands.Count(x => x.Kind == step.Kind);
            if (step.Kind == "track" && id == FailCreation) throw new IOException();
            object result = step.Kind switch
            {
                "policy" => new { uid = $"key-{id}", url = Url, method = "PUT", headers = new[] { new { key = Header, value = "private" } } },
                "artwork" => new { url = "https://cover.example/art" },
                "track" => new { urn = $"soundcloud:tracks:{id}" },
                "album" or "ep" => new { urn = "soundcloud:playlists:4" },
                _ => throw new InvalidOperationException()
            };
            return Task.FromResult(JsonSerializer.SerializeToDocument(result));
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Put, request.Method);
            Assert.Equal(Url, request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            Assert.Equal("private", request.Headers.GetValues(Header).Single());
            Assert.Equal("audio/mp4", request.Content!.Headers.ContentType!.MediaType);
            Assert.Equal(150000, request.Content.Headers.ContentLength);
            var data = await request.Content.ReadAsByteArrayAsync(token);
            Assert.Equal(150000, data.Length);
            Assert.True(data.AsSpan().IndexOfAnyExcept(data[0]) < 0);
            Audio.Add(data[0]);
            Cancel?.Cancel();
            return new(Audio.Count == FailTransfer ? HttpStatusCode.Forbidden : HttpStatusCode.OK);
        }
    }

    [Theory]
    [InlineData("album")]
    [InlineData("ep")]
    [InlineData("separate")]
    [InlineData("single")]
    public async Task SendsFilesBeforeCreatingOrderedTracksAndOptionalRelease(string mode)
    {
        var first = Audio("first", 1);
        var draft = new StudioRelease(mode == "single" ? [first] : [first, Audio("second", 2)], "Artist");
        draft.Type = mode switch { "ep" => StudioReleaseType.Ep, "separate" => StudioReleaseType.Separate, _ => StudioReleaseType.Album };
        draft.IsPrivate = mode != "separate";
        if (draft.HasRelease) draft.Title = "Release";
        draft.Move(draft.Tracks[^1], -1);
        draft.Set(StudioField.Artist, "Guest", draft.Tracks[0]);
        var fixture = new Fixture();
        using var client = new HttpClient(fixture);
        var upload = new StudioUpload(fixture, 42, client);
        await upload.SendAsync(draft, "cc-by", "iVBORw0KGgo=", fixture, default);
        Assert.Equal(draft.Tracks.Count, upload.Created);
        Assert.Equal<byte>(mode == "single" ? [1] : [2, 1], fixture.Audio);
        Assert.Equal("artwork", fixture.Commands[0].Kind);
        var created = fixture.Commands.Where(c => c.Kind == "track").ToArray();
        Assert.Equal("key-1", created[0].Uid);
        Assert.Equal(mode == "single" ? "first.m4a" : "second.m4a", created[0].Name);
        Assert.Equal("Guest", created[0].Metadata!.Artist);
        Assert.All(created, c =>
        {
            Assert.Equal(draft.IsPrivate, c.Metadata!.Private);
            Assert.Equal("https://cover.example/art", c.Metadata.ArtworkUrl);
            Assert.Equal("cc-by", c.Metadata.License);
        });
        Assert.Contains(fixture.Progress, value => value.Percent is > 0 and < 100);
        Assert.True(fixture.Progress[^1].Saving);
        Assert.Equal(draft.HasRelease, fixture.Progress[^1].SavingRelease);
        Assert.Equal(draft.Tracks.Count, fixture.Progress.Count(p => p.Saving && !p.SavingRelease));
        var last = fixture.Commands[^1];
        Assert.Equal(draft.HasRelease ? mode : "track", last.Kind);
        if (draft.HasRelease) Assert.Equal(["soundcloud:tracks:1", "soundcloud:tracks:2"], last.Urns!);
    }

    [Theory]
    [InlineData("untrusted")]
    [InlineData("headers")]
    [InlineData("cancel")]
    [InlineData("forbidden")]
    [InlineData("partial")]
    [InlineData("title")]
    public async Task RefusesUnsafeTransfersAndNeverReplaysAnAmbiguousCreation(string failure)
    {
        var draft = new StudioRelease([Audio("first", 1), Audio("second", 2)], "Artist") { Title = "Release" };
        using var cancel = new CancellationTokenSource();
        var fixture = new Fixture();
        using var client = new HttpClient(fixture);
        var upload = new StudioUpload(fixture, 42, client);
        Task Send() => upload.SendAsync(draft, "cc-by", null, fixture, cancel.Token);
        switch (failure)
        {
            case "title": draft.Title = " "; break;
            case "untrusted": fixture.Url = "https://bucket.s3.amazonaws.com.other.example/file"; break;
            case "headers": fixture.Header = "Authorization"; break;
            case "cancel": fixture.Cancel = cancel; break;
            case "forbidden": fixture.FailTransfer = 2; break;
            case "partial": fixture.FailCreation = 2; break;
        }
        if (failure == "partial")
        {
            await Assert.ThrowsAsync<IOException>(Send);
            await Assert.ThrowsAsync<InvalidOperationException>(Send);
            Assert.Equal(1, upload.Created);
            Assert.Equal(2, fixture.Commands.Count(x => x.Kind == "track"));
            Assert.DoesNotContain(fixture.Commands, x => x.Kind == "album");
            return;
        }
        if (failure == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(Send);
        else if (failure == "forbidden") await Assert.ThrowsAsync<HttpRequestException>(Send);
        else await Assert.ThrowsAsync<InvalidDataException>(Send);
        Assert.False(upload.Saving);
        Assert.All(fixture.Commands, c => Assert.Equal("policy", c.Kind));
        if (failure == "title") Assert.Empty(fixture.Commands);
        if (failure is "headers" or "untrusted") Assert.Empty(fixture.Audio);
    }
}
