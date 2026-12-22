using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Applies confirmed writes to the visible track and its navigation snapshots.</summary>
internal static class TrackCommentUpdates
{
    internal static TrackDetailState Post(TrackDetailState state, SoundCloudComment comment, string submittedDraft)
    {
        var known = state.Comments.Comments.Any(c => c.Id == comment.Id || c.Replies.Any(r => r.Id == comment.Id));
        IEnumerable<SoundCloudComment> comments = known ? state.Comments.Comments : state.Comments.Comments.Prepend(comment);
        comments = state.CommentSort switch
        {
            "OLDEST" => comments.OrderBy(c => c.CreatedAt, StringComparer.Ordinal).ThenBy(c => c.Id),
            "TIMESTAMP" => comments.OrderBy(c => c.Timestamp ?? double.MaxValue).ThenBy(c => c.CreatedAt, StringComparer.Ordinal),
            _ => comments.OrderByDescending(c => c.CreatedAt, StringComparer.Ordinal).ThenByDescending(c => c.Id)
        };
        var submitted = state.CommentDraft == submittedDraft;
        var count = state.Track.CommentCount ?? state.Comments.Comments.Length;
        return state with
        {
            CommentDraft = submitted ? "" : state.CommentDraft,
            CommentTimestamp = submitted ? null : state.CommentTimestamp,
            CommentsLoading = false,
            CommentsError = "",
            Comments = state.Comments with { Comments = comments.ToArray() },
            Track = state.Track with { CommentCount = known ? count : count + 1 }
        };
    }

    internal static TrackDetailState Delete(TrackDetailState state, SoundCloudComment comment)
    {
        var comments = new List<SoundCloudComment>();
        foreach (var parent in state.Comments.Comments)
        {
            if (parent.Id == comment.Id)
            {
                // Keep the remaining conversation and its next-page cursor when the root is deleted.
                if (parent.Replies.Length > 0)
                    comments.Add(parent.Replies[0] with
                    {
                        Replies = parent.Replies.Skip(1).ToArray(),
                        ReplyCount = Math.Max(0, parent.ReplyCount - 1),
                        RepliesCursor = parent.RepliesCursor
                    });
            }
            else if (parent.Replies.Any(reply => reply.Id == comment.Id))
            {
                comments.Add(parent with
                {
                    Replies = parent.Replies.Where(reply => reply.Id != comment.Id).ToArray(),
                    ReplyCount = Math.Max(0, parent.ReplyCount - 1)
                });
            }
            else comments.Add(parent);
        }

        var count = state.Track.CommentCount ?? state.Comments.Comments.Length;
        return state with
        {
            Comments = state.Comments with { Comments = comments.ToArray() },
            CommentsLoading = false,
            Track = state.Track with { CommentCount = Math.Max(0, count - 1) }
        };
    }

    internal static TrackDetailState Merge(TrackDetailState state, TrackCommentPage result, string? cursor)
    {
        var comments = cursor == null ? result.Comments :
            state.Comments.Comments.Concat(result.Comments).DistinctBy(comment => comment.Id).ToArray();
        return state with
        {
            Comments = new(comments, result.NextHref == cursor ? null : result.NextHref),
            CommentsLoading = false,
            CommentsError = ""
        };
    }
}
