using Pookie.App;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ChatMusicRequestsTests
{
    private const string Url = "https://soundcloud.com/fixture/song";
    private static LibraryItem Song(long id) => LibraryItem.FromTrack(new SoundCloudTrack { Id = id, Title = "Song" });

    [Fact]
    public async Task SimultaneousConsumersShareTheSameLookup()
    {
        var requests = new ChatMusicRequests();
        var completion = new TaskCompletionSource<LibraryItem>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        Task<LibraryItem> Load(CancellationToken token)
        {
            calls++;
            return completion.Task;
        }

        var consumers = Enumerable.Range(0, 3).Select(_ => requests.ResolveAsync(Url, default, Load)).ToArray();
        var item = Song(42);
        completion.SetResult(item);
        Assert.All(await Task.WhenAll(consumers), result => Assert.Same(item, result));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task LateCompletionCannotRemoveAnotherAccountsLookup()
    {
        var requests = new ChatMusicRequests();
        var old = new TaskCompletionSource<LibraryItem>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = new TaskCompletionSource<LibraryItem>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = requests.ResolveAsync(Url, default, _ => old.Task);
        requests.Clear();
        var second = requests.ResolveAsync(Url, default, _ => current.Task);
        old.SetResult(Song(1));
        await first;
        var third = requests.ResolveAsync(Url, default, _ => Task.FromResult(Song(3)));
        current.SetResult(Song(2));
        Assert.Same(await second, await third);
    }

    [Fact]
    public async Task FailedAndCancelledRequestsCanBeRetried()
    {
        var requests = new ChatMusicRequests();
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            requests.ResolveAsync(Url, default, _ => throw new HttpRequestException()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            requests.ResolveAsync(Url, new CancellationToken(true), _ => Task.FromResult(Song(1))));
        var item = Song(2);
        Assert.Same(item, await requests.ResolveAsync(Url, default, _ => Task.FromResult(item)));
    }

    [Fact]
    public void InboxRepaintsDoNotResubmitTheSameSummary()
    {
        var requests = new ChatMusicRequests();
        Assert.True(requests.TryScheduleSummary(Url));
        Assert.False(requests.TryScheduleSummary(Url));
        requests.Clear();
        Assert.True(requests.TryScheduleSummary(Url));
    }

    [Fact]
    public void PlaylistsStartAtTheirFirstTrackEvenIfAnotherAttachmentHasTheSameTrack()
    {
        var first = new SoundCloudTrack { Id = 1 };
        var other = new SoundCloudTrack { Id = 2 };
        var selection = ChatMusicSelection.Create("playlist", [("single", first), ("playlist", first), ("playlist", other)]);
        Assert.NotNull(selection);
        Assert.Equal(1, selection.Index);
        Assert.Same(first, selection.Selected);
        Assert.Equal([first, first, other], selection.Tracks);
    }

    [Fact]
    public void MissingAttachmentDoesNotStartAnUnrelatedTrack()
    {
        Assert.Null(ChatMusicSelection.Create("missing", [("other", new SoundCloudTrack { Id = 1 })]));
    }
}
