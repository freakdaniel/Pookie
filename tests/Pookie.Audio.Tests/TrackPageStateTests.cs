using Pookie.App;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class TrackPageStateTests
{
    [Fact]
    public void HistoryKeepsLoadedContentAndSortButDropsPendingRequests()
    {
        var page = new TrackDetailState(new() { Id = 12 }, new([], "comments"), new([], "related"))
        {
            SectionLoading = true,
            CommentSort = "OLDEST",
            Sections = new Dictionary<TrackSection, LibraryPage> { [TrackSection.Reposts] = new([], "next") }
        };

        var restored = page.ForHistory();

        Assert.Equal(page with
        {
            CommentsLoading = false,
            RelatedLoading = false,
            SidebarLoading = false,
            MetadataLoading = false,
            SectionLoading = false
        }, restored);
        Assert.True(page.SectionLoading);
        Assert.True(page.CommentsLoading);
    }
}
