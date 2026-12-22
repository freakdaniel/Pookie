using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class TrackCommentsController
{
    internal async Task LoadAsync(long id, long generation, CancellationToken token, string? cursor = null)
    {
        var sort = State?.CommentSort ?? "NEWEST";
        var revision = trackCommentsRevision;
        try
        {
            var result = cursor == null ? await app.Api.GetTrackCommentsAsync(id, token, sort) : await app.Api.GetTrackCommentsNextAsync(id, cursor, token, sort);
            await ui.WaitForPaint(token);
            if (!ui.IsCurrent(id, generation) || revision != trackCommentsRevision || State!.CommentSort != sort) return;
            State = TrackCommentUpdates.Merge(State!, result, cursor);
            if (!OperatingSystem.IsWindows())
            {
                Render();
                return;
            }
            FinishStagedComments();
            stagedCommentRows = State.Comments.Comments;
            var rowsReady = stagedCommentsReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Render();
            await rowsReady.Task.WaitAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or NotSupportedException)
        {
            if (!ui.IsCurrent(id, generation) || revision != trackCommentsRevision || State!.CommentSort != sort) return;
            State = State! with { CommentsLoading = false, CommentsError = app.Error(error) };
            Render();
        }
    }

    internal async Task MoreAsync()
    {
        if (State is not { CommentsLoading: false } state) return;
        State = state with { CommentsLoading = true, CommentsError = "" };
        Render();
        // A failed first page can be retried through the same action.
        await LoadAsync(state.Track.Id, app.Navigation.Generation, app.Navigation.Token, state.Comments.NextHref);
    }

    internal void Render()
    {
        if (State is not { } state) return;
        SortLabel.Text = CommentMenus.CommentSortLabel(state.CommentSort);
        Title.Text = Heading(state.Track.CommentCount ?? state.Comments.Comments.Length);
        Status.Text = state.CommentsLoading ? "" : state.CommentsError.Length > 0 ? state.CommentsError : state.Comments.Comments.Length == 0 ? UiText.Get("track.comments.empty") : "";
        Status.IsVisible = Status.Text.Length > 0;
        var comments = state.Comments.Comments;
        var changed = renderedCommentsTrack != state.Track.Id || renderedCommentsDuration != state.Track.DurationSeconds || !comments.SequenceEqual(renderedComments);
        if (stagedCommentRows != null && !ReferenceEquals(stagedCommentRows, comments)) FinishStagedComments();
        if (renderedCommentsTrack != state.Track.Id || renderedCommentsDuration != state.Track.DurationSeconds || renderedCommentsViewer != (app.User()?.Id ?? 0) ||
            !comments.Take(renderedCommentCount).SequenceEqual(renderedComments.Take(renderedCommentCount)))
        {
            Rows.Clear(); renderedCommentCount = 0; renderedCommentsTrack = state.Track.Id;
            renderedCommentsDuration = state.Track.DurationSeconds;
            renderedCommentsViewer = app.User()?.Id ?? 0;
        }
        // Keep existing rows and their decoded avatars when another page arrives.
        renderedComments = comments;
        if (stagedCommentRows == null)
            while (renderedCommentCount < comments.Length) AddTrackCommentRow(state.Track);
        else if (renderedCommentCount == comments.Length) FinishStagedComments();
        else Rows.InvalidateVisual();
        UpdateTrackCommentLoading(state);
        if (changed) RenderMarkers();
        ((TextBlock)More.Content!).Text = state.CommentsError.Length > 0 ? UiText.Get("common.retryDownload") : UiText.Get("comments.loadMore");
    }

    internal void AppendBatch()
    {
        if (State is not { } state || !ReferenceEquals(state.Comments.Comments, stagedCommentRows))
        {
            FinishStagedComments();
            return;
        }
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var limit = Math.Min(renderedCommentCount + 4, renderedComments.Length);
        while (renderedCommentCount < limit)
        {
            AddTrackCommentRow(state.Track);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 3) break;
        }
        if (renderedCommentCount == renderedComments.Length) FinishStagedComments();
        UpdateTrackCommentLoading(state);
    }

    private void AddTrackCommentRow(SoundCloudTrack track)
    {
        Rows.Add(TrackCommentView(renderedComments[renderedCommentCount], track));
        renderedCommentCount++;
    }

    private void FinishStagedComments()
    {
        stagedCommentRows = null;
        stagedCommentsReady?.TrySetResult();
        stagedCommentsReady = null;
    }

    private void UpdateTrackCommentLoading(TrackDetailState state)
    {
        Loading.SetLoading(renderedCommentCount == 0 && (state.CommentsLoading || stagedCommentRows != null));
        More.IsVisible = !state.CommentsLoading && stagedCommentRows == null &&
            (state.Comments.NextHref != null || state.CommentsError.Length > 0);
    }

    internal static string Heading(long count) => UiText.Compose($"{TrackText.DetailCount(count)} {UiText.Plural(count, "comments.count")}");
}
