using Pookie.App;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class PageLoadHistoryTests
{
    private readonly PageLoadHistory history = new();

    [Fact]
    public void SuccessfulCursorsAreBlockedEvenWhenFiltering()
    {
        Assert.True(history.CanLoad("first", filteringLikes: false));
        history.RecordSuccess("first", grew: true);

        Assert.True(history.HasAttempted("first"));
        Assert.False(history.CanLoad("first", filteringLikes: false));
        Assert.False(history.CanLoad("first", filteringLikes: true));
        Assert.True(history.CanLoad("FIRST", filteringLikes: false));
    }

    [Fact]
    public void OnlyTheLatestFailureIsBlockedAndSuccessDoesNotForgetIt()
    {
        history.RecordFailure("old");
        history.RecordFailure("failed");
        history.RecordSuccess("next", grew: true);

        Assert.Equal("failed", history.FailedCursor);
        Assert.True(history.HasAttempted("failed"));
        Assert.False(history.CanLoad("failed", filteringLikes: false));
        Assert.False(history.CanLoad("failed", filteringLikes: true));
        Assert.True(history.CanLoad("old", filteringLikes: false));
    }

    [Fact]
    public void ThreeEmptyPagesPauseOrdinaryPaginationButAllowOlderLikesToMatch()
    {
        history.RecordSuccess("a", grew: false);
        history.RecordSuccess("b", grew: false);
        Assert.True(history.CanLoad("c", filteringLikes: false));
        history.RecordSuccess("c", grew: false);

        Assert.False(history.HasAttempted("d"));
        Assert.False(history.CanLoad("d", filteringLikes: false));
        Assert.True(history.CanLoad("d", filteringLikes: true));
        history.RecordSuccess("d", grew: false);
        Assert.False(history.CanLoad("e", filteringLikes: false));
        history.RecordSuccess("e", grew: true);
        Assert.True(history.CanLoad("f", filteringLikes: false));
    }

    [Fact]
    public void ResumeClearsTheFailureAndEmptyPageLimitButKeepsSuccessfulCursors()
    {
        PauseWithFailure();
        history.Resume();

        Assert.Null(history.FailedCursor);
        Assert.True(history.CanLoad("failed", filteringLikes: false));
        Assert.False(history.CanLoad("a", filteringLikes: false));
        Assert.False(history.CanLoad("c", filteringLikes: true));
    }

    [Fact]
    public void RetryReopensOnlyTheRequestedSuccessfulCursorAndResumesPagination()
    {
        PauseWithFailure();
        history.Retry("b");

        Assert.Null(history.FailedCursor);
        Assert.True(history.CanLoad("b", filteringLikes: false));
        Assert.True(history.CanLoad("failed", filteringLikes: false));
        Assert.True(history.HasAttempted("a"));
        Assert.True(history.HasAttempted("c"));
    }

    [Fact]
    public void ClearAllowsEveryCursorOnTheNewPage()
    {
        PauseWithFailure();
        history.Clear();

        Assert.Null(history.FailedCursor);
        foreach (var cursor in new[] { "a", "b", "c", "failed" })
            Assert.True(history.CanLoad(cursor, filteringLikes: false));
    }

    private void PauseWithFailure()
    {
        history.RecordSuccess("a", grew: false);
        history.RecordSuccess("b", grew: false);
        history.RecordSuccess("c", grew: false);
        history.RecordFailure("failed");
    }
}
