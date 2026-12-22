using System.Net;
using Pookie.App;
using Pookie.App.Messages;
using Pookie.App.Storage;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ChatMediaControllerTests
{
    private static ChatMediaPackage Package() => new(90, 42, "Caption", [new("file.bin", "application/octet-stream", [7, 8, 9])]);

    private sealed class Fixture : HttpMessageHandler
    {
        internal readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly ChatMediaReference Reference = new('p', "abcdef", new byte[16]);
        internal readonly List<bool> RangeReads = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method == HttpMethod.Post)
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"success":true,"files":[{"url":"https://pomf2.lain.la/f/12345678.bin"}]}""")
                };
            RangeReads.Add(request.Headers.Range != null);
            await Ready.Task.WaitAsync(token);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(ChatMediaCrypto.Encrypt(Package(), Reference.Key)) };
        }
    }

    private sealed class Conversation : IDisposable
    {
        internal readonly Fixture Transport = new();
        private readonly ChatMediaHosting hosting;
        internal readonly ChatMediaController Controller;
        internal readonly AppConfiguration Settings = new();
        internal bool InThread;
        internal Task? Background;
        internal ChatMessage Message => new("message", 90, Transport.Reference.Code, DateTimeOffset.UnixEpoch);

        internal Conversation()
        {
            hosting = new(Transport);
            ChatMediaSession session = new(() => 42, () => 90, () => 1, () => false, () => Settings,
                () => default, () => default, () => hosting, () => throw new InvalidOperationException(),
                () => null, run => Background = run());
            Controller = new(session, (_, _) => true, (_, _) => InThread, (_, _) => true);
        }

        public void Dispose()
        {
            Controller.CancelAutomatic();
            Controller.Clear(true);
            hosting.Dispose();
        }
    }

    [Fact]
    public async Task ConcurrentReadersShareOneDownloadAndCacheTheOriginal()
    {
        using var chat = new Conversation();
        var first = chat.Controller.EnsureAsync(chat.Message, 90, automatic: true);
        var manual = chat.Controller.EnsureAsync(chat.Message, 90);
        Assert.Equal(1, chat.Controller.ActiveLoads);
        chat.Transport.Ready.SetResult();
        Assert.True(await first);
        Assert.True(await manual);
        Assert.True(await chat.Controller.EnsureAsync(chat.Message, 90));
        Assert.Single(chat.Transport.RangeReads);
        Assert.Equal(0, chat.Controller.ActiveLoads);
        Assert.Equal(3, chat.Controller.Cache.PackageBytes);
    }

    [Fact]
    public async Task InboxRequestsOnlyMetadataUntilTheConversationBecomesVisible()
    {
        using var chat = new Conversation();
        chat.Transport.Ready.SetResult();
        chat.Controller.QueuePreview(chat.Message, 90);
        await chat.Background!;
        Assert.Equal(new[] { true }, chat.Transport.RangeReads);
        Assert.Null(chat.Controller.Cache.Find(chat.Message));
        Assert.Equal("Caption", chat.Controller.Cache.SummaryFor(chat.Message, 90)?.Caption);
        chat.InThread = true;
        chat.Controller.QueuePreview(chat.Message, 90);
        await chat.Background!;
        Assert.Equal(new[] { true, false }, chat.Transport.RangeReads);
        Assert.NotNull(chat.Controller.Cache.Find(chat.Message));
    }

    [Fact]
    public async Task DisabledAutomaticLoadingStillAllowsManualRequests()
    {
        using var chat = new Conversation();
        chat.Settings.ChatAutoLoad = false;
        chat.Controller.QueuePreview(chat.Message, 90);
        Assert.False(await chat.Controller.EnsureAsync(chat.Message, 90, automatic: true));
        Assert.Null(chat.Background);
        Assert.Empty(chat.Transport.RangeReads);
        Assert.True(chat.Controller.AllowsAutomatic(chat.Message with { SenderId = 42 }));
        chat.Transport.Ready.SetResult();
        Assert.True(await chat.Controller.EnsureAsync(chat.Message, 90));
        Assert.Single(chat.Transport.RangeReads);
    }

    [Fact]
    public async Task ClearingDuringDownloadRejectsLateResults()
    {
        using var chat = new Conversation();
        var download = chat.Controller.EnsureAsync(chat.Message, 90);
        chat.Controller.Clear(true);
        chat.Transport.Ready.SetResult();
        Assert.False(await download);
        Assert.Empty(chat.Controller.Cache.Summaries);
        Assert.Null(chat.Controller.Cache.Find(chat.Message));
    }

    [Fact]
    public void EvictionZeroesOriginalBytesAndRespectsPeerIdentity()
    {
        var cache = new ChatMediaCache(() => 90);
        var message = new ChatMessage("id", 90, "reference", DateTimeOffset.UnixEpoch);
        var package = Package();
        cache.Store(ChatMediaCache.Key(message, 90), package);
        Assert.Same(package, cache.Find(message));
        Assert.Null(cache.Find(message, 91));
        for (var i = 0; i < 16; ++i) cache.Store(i.ToString(), Package());
        Assert.Equal(16, cache.Count);
        Assert.Null(cache.Find(message));
        Assert.All(package.Attachments[0].Data, value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task UploadCommitsAnIndependentCopyWithCaptionAndReplyAndWipesTemporaryBuffers()
    {
        using var chat = new Conversation();
        var path = Path.GetTempFileName();
        try
        {
            byte[] data = [1, 2, 3];
            await File.WriteAllBytesAsync(path, data);
            var reply = new ChatReplyReference(90, "previous", "Preview");
            var outgoing = new ChatOutgoingItem(new("local:1", 42, "Caption", DateTimeOffset.UnixEpoch),
                "Caption", [path], null) { Documents = [path] };
            byte[]? temporary = null;
            chat.Controller.OutgoingReady += (_, _, package) => temporary = package.Attachments[0].Data;
            var code = await chat.Controller.UploadAsync(outgoing, 90, null, reply, default);
            var cached = chat.Controller.Cache.Find(outgoing.Message with { Body = code });
            Assert.NotNull(cached);
            Assert.Equal(reply, cached.Reply);
            Assert.Equal("Caption", cached.Caption);
            Assert.True(Assert.Single(cached.Attachments).AsFile);
            Assert.Equal(data, cached.Attachments[0].Data);
            Assert.NotNull(temporary);
            Assert.Equal(new byte[data.Length], temporary);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task InvalidImportKeepsPreviouslySelectedDocuments()
    {
        using var draft = new ChatAttachmentDraft();
        var path = Path.GetTempFileName();
        try
        {
            var selected = await draft.ValidateAsync([path, path]);
            draft.Select(selected, [path], asDocuments: true);
            await Assert.ThrowsAsync<InvalidOperationException>(() => draft.ValidateAsync([path + ".missing"]));
            Assert.Equal(path, Assert.Single(draft.Files));
            Assert.Contains(path, draft.Documents);
            draft.Clear();
            Assert.Empty(draft.Files);
            Assert.Empty(draft.Documents);
        }
        finally { File.Delete(path); }
    }
}
