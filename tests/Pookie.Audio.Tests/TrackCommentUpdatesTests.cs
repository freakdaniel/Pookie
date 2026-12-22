using Pookie.App;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class TrackCommentUpdatesTests
{
    private static TrackDetailState Page(params SoundCloudComment[] comments) =>
        new(new() { Id = 42, CommentCount = 8 }, new(comments, "page-2"), new([], null))
        {
            CommentsError = "retry", CommentDraft = "draft", CommentTimestamp = 1500
        };

    [Fact]
    public void NextPagePreservesLoadedRepliesAndStopsAtRepeatedCursor()
    {
        var parent = new SoundCloudComment { Id = 1, Replies = [new() { Id = 2 }] };
        var original = Page(parent);
        var page = new TrackCommentPage([new() { Id = 1 }, new() { Id = 3 }], "page-2");
        var updated = TrackCommentUpdates.Merge(original, page, "page-2");

        Assert.Equal(new long[] { 1, 3 }, updated.Comments.Comments.Select(c => c.Id));
        Assert.Same(parent, updated.Comments.Comments[0]);
        Assert.Null(updated.Comments.NextHref);
        Assert.False(updated.CommentsLoading);
        Assert.Empty(updated.CommentsError);
        Assert.Single(original.Comments.Comments);
    }

    [Fact]
    public void FirstPageReplacesThePreviousSort()
    {
        var result = TrackCommentUpdates.Merge(Page(new SoundCloudComment { Id = 1 }),
            new([new() { Id = 2 }], "next"), null);
        Assert.Equal(2, Assert.Single(result.Comments.Comments).Id);
        Assert.Equal("next", result.Comments.NextHref);
    }

    [Fact]
    public void ConfirmationClearsOnlyTheSubmittedDraftAndCannotDoubleCount()
    {
        var comment = new SoundCloudComment { Id = 7 };
        var pending = Page();
        var posted = TrackCommentUpdates.Post(pending, comment, "draft");
        Assert.Empty(posted.CommentDraft);
        Assert.Null(posted.CommentTimestamp);
        Assert.Equal(9, posted.Track.CommentCount);

        var typing = posted with { CommentDraft = "another", CommentTimestamp = 2300 };
        var repeated = TrackCommentUpdates.Post(typing, comment, "draft");
        Assert.Equal("another", repeated.CommentDraft);
        Assert.Equal(2300, repeated.CommentTimestamp);
        Assert.Equal(9, repeated.Track.CommentCount);
        Assert.Single(repeated.Comments.Comments);
    }

    [Theory]
    [InlineData("NEWEST", 3, 2, 1)]
    [InlineData("OLDEST", 1, 2, 3)]
    [InlineData("TIMESTAMP", 2, 1, 3)]
    public void PostingKeepsTheSelectedOrder(string sort, long first, long second, long third)
    {
        var before = Page(new SoundCloudComment { Id = 1, CreatedAt = "2024-01-01", Timestamp = 3500 },
            new SoundCloudComment { Id = 3, CreatedAt = "2024-01-03" }) with { CommentSort = sort };
        var result = TrackCommentUpdates.Post(before, new() { Id = 2, CreatedAt = "2024-01-02", Timestamp = 500 }, "draft");
        Assert.Equal(new[] { first, second, third }, result.Comments.Comments.Select(c => c.Id));
        Assert.Equal("page-2", result.Comments.NextHref);
    }

    [Fact]
    public void DeletingRootPromotesFirstReplyAndRetainsUnloadedReplies()
    {
        var root = new SoundCloudComment
        {
            Id = 1, Replies = [new() { Id = 2 }, new() { Id = 3 }], ReplyCount = 10, RepliesCursor = "more"
        };
        var result = TrackCommentUpdates.Delete(Page(root), root);
        var parent = Assert.Single(result.Comments.Comments);
        Assert.Equal(2, parent.Id);
        Assert.Equal(3, Assert.Single(parent.Replies).Id);
        Assert.Equal(9, parent.ReplyCount);
        Assert.Equal("more", parent.RepliesCursor);
        Assert.Equal(7, result.Track.CommentCount);
        Assert.Equal(2, root.Replies.Length);
    }

    [Fact]
    public void RemovingReplyPreservesOtherThreadsAndNeverProducesNegativeCounts()
    {
        var reply = new SoundCloudComment { Id = 2 };
        var root = new SoundCloudComment { Id = 1, Replies = [reply], ReplyCount = 0 };
        var other = new SoundCloudComment { Id = 4 };
        var page = Page(root, other) with { Track = new() { Id = 42, CommentCount = 0 } };
        var result = TrackCommentUpdates.Delete(page, reply);
        Assert.Empty(result.Comments.Comments[0].Replies);
        Assert.Equal(0, result.Comments.Comments[0].ReplyCount);
        Assert.Equal(other, result.Comments.Comments[1]);
        Assert.Equal(0, result.Track.CommentCount);
    }
}
