using Pookie.App;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ProfileMusicViewTests
{
    private static LibraryItem Track(long id, string? date, long? plays) => LibraryItem.FromTrack(new SoundCloudTrack
    {
        Id = id, Title = "Всё ещё " + id, User = new() { Id = 7, Username = "Beyoncé" },
        PlaybackCount = plays, CreatedAt = date
    });

    private static readonly LibraryPage PageOne = new([
        Track(1, "2024-01-01T04:00:00+05:00", 30),
        Track(2, "2024-01-01T00:00:00Z", 5),
        Track(3, null, null),
        Track(4, "2020-01-01T00:00:00Z", 30)
    ], "page2");

    [Fact]
    public void OrdersByInstantOrPlayCountWithMissingValuesLastAndLeavesSourceIntact()
    {
        var view = new ProfileMusicView(UserSection.Tracks);
        long[] Order() => view.Project(PageOne).Items.Select(item => item.Track!.Id).ToArray();
        Assert.Equal([2L, 1, 4, 3], Order());
        Assert.Equal("page2", view.Project(PageOne).NextHref);
        Assert.False(view.ReadAll);
        view.Order = ProfileTrackOrder.Oldest;
        Assert.Equal([4L, 1, 2, 3], Order());
        Assert.True(view.ReadAll);
        view.Order = ProfileTrackOrder.Popular;
        Assert.Equal([1L, 4, 2, 3], Order());
        Assert.Null(view.Project(PageOne).NextHref);
        Assert.Equal([1L, 2, 3, 4], PageOne.Items.Select(item => item.Track!.Id));
    }

    [Fact]
    public void SearchIncludesLaterPagesAndKeepsLikesIndependent()
    {
        var profile = new CachedProfile(new(new() { Id = 7 }, [], [], [], []));
        profile.Tracks.Filter = "BEYONCE все 9";
        Assert.Empty(profile.Tracks.Project(PageOne).Items);
        Assert.True(profile.Tracks.ReadAll);
        var page = new LibraryPage([.. PageOne.Items, Track(9, null, 25)], "page3");
        Assert.Equal(9, Assert.Single(profile.Tracks.Project(page).Items).Track!.Id);
        Assert.Equal("page3", profile.Tracks.Project(page).NextHref);
        Assert.Equal(5, profile.Likes.Project(page).Items.Length);
        profile.Likes.Filter = "  ещё 1 ";
        Assert.Equal(1, Assert.Single(profile.Likes.Project(page).Items).Track!.Id);
        profile.Tracks.Filter = "  ";
        Assert.False(profile.Tracks.ReadAll);
        Assert.Equal("page3", profile.Tracks.Project(page).NextHref);
    }

    [Fact]
    public void PaginationDetectsLoopsAcrossBatchesAndResetsOnRefresh()
    {
        var view = new ProfileMusicView(UserSection.Likes);
        view.RecordPages("a", ["a", "b", "c"], "c");
        Assert.True(view.HasRead("a"));
        Assert.True(view.HasRead("b"));
        Assert.False(view.HasRead("c"));
        view.RecordPages(null, ["a"], "a");
        Assert.False(view.HasRead("b"));
    }
}
