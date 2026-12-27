using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class TrackCommentsController
{
    internal TextBox Input = null!;
    internal Image OwnAvatar = null!;
    internal Button Send = null!;
    internal TextBlock SortLabel = null!;
    private TextBlock trackCommentDraftTime = null!;
    internal ExpandedGlassSurface Composer = null!;
    internal TrackCommentActionRow Actions = null!;
    private long trackCommentComposerTrackId;
    private long trackCommentsRevision, trackCommentAvatarUser;
    internal long CountRevision { get; private set; }
    private bool renderingCommentDraft;
    private readonly HashSet<(WebSession Session, long Track)> pendingCommentPosts = [];
    private readonly HashSet<(WebSession Session, long Comment)> pendingCommentDeletes = [];

    private ExpandedGlassSurface TrackCommentComposerView()
    {
        OwnAvatar = new Image { VectorCacheMode = ImageVectorCacheMode.Direct }.Width(28).Height(28).StretchMode(Stretch.UniformToFill).Source(Icons.Source("user", TextAppearance.MutedIcon));
        Input = new TextBox().Background(Color.Transparent).BorderThickness(0).Padding(0).FontSize(13)
            .Placeholder(UiText.Get("comments.input.placeholder")).PlaceholderForeground(TextAppearance.Secondary)
            .CenterVertical().OnTextChanged(text =>
            {
                if (renderingCommentDraft || State is not { } state) return;
                State = state with { CommentDraft = text };
                RefreshCommentSendAvailability();
            }).OnKeyDown(e =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; app.Run(PostAsync); }
            });
        Input.MaxLength = CommentWriteRequest.MaxBodyLength;
        Input.Opacity = 1;
        Send = TrackButtons.Icon(Icons.View("paper-plane-tilt", 20).Center(),
            () => app.Run(PostAsync), TrackButtons.Text, 32).CenterVertical();
        trackCommentDraftTime = new TextBlock().FontSize(11).Foreground(TextAppearance.Secondary).CenterVertical().IsVisible(false);
        Composer = new ExpandedGlassSurface().CornerRadius(22).Height(44).Padding(8, 4).Background(TrackButtons.GlassSurface)
            .Content(new Grid().Columns("28,*,Auto,32").Rows("*").Spacing(8).Children(
                new Border().CornerRadius(14).ClipToBounds().Child(OwnAvatar).CenterVertical().Column(0),
                Input.Column(1), trackCommentDraftTime.Column(2), Send.Column(3)));
        Composer.Transitions = [Transition.Create(Control.BackgroundProperty, 150)];
        void Surface() => Composer.Background = Composer.IsMouseOver || Composer.IsFocusWithin
            ? TrackButtons.HoverColor(TrackButtons.GlassSurface, TrackButtons.OnSurface) : TrackButtons.GlassSurface;
        Composer.MouseEnter += _ => Surface(); Composer.MouseLeave += _ => Surface();
        Input.GotFocus += () =>
        {
            if (State is { CommentTimestamp: null } state)
                State = state with { CommentTimestamp = CurrentTimestamp(state.Track) };
            Actions.SetExpanded(true);
            Surface();
        };
        void LeaveComposer()
        {
            if (!Composer.IsFocusWithin) Actions.SetExpanded(false);
            Surface();
        }
        Input.LostFocus += LeaveComposer;
        Send.GotFocus += () => { Actions.SetExpanded(true); Surface(); };
        Send.LostFocus += LeaveComposer;
        Composer.MouseDown += args =>
        {
            if (args.Button == MouseButton.Left && Input.IsEnabled && !Send.IsMouseOver)
                Input.Focus();
        };
        return Composer;
    }

    internal bool CancelInput()
    {
        if (app.Page.Value != Page.Track || !Actions.Expanded) return false;
        if (Composer.IsFocusWithin) shell.Window().FocusManager.ClearFocus();
        Actions.SetExpanded(false);
        return true;
    }

    private Button TrackCommentSortView()
    {
        SortLabel = new TextBlock().FontSize(13).Foreground(TextAppearance.Secondary).CenterVertical();
        var button = TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(
            Icons.View("funnel", 17, TextAppearance.MutedIcon).CenterVertical(), SortLabel), () => { }, TrackButtons.Text, 32).Padding(12, 0);
        CommentMenus.AttachSort(button, sort => app.Run(() => ChangeSortAsync(sort)), () => State != null);
        return button;
    }

    internal async Task ChangeSortAsync(string sort)
    {
        if (sort is not ("NEWEST" or "OLDEST" or "TIMESTAMP") || State is not { } state || state.CommentSort == sort) return;
        ++trackCommentsRevision;
        State = state with { CommentSort = sort, Comments = new([], null), CommentsLoading = true, CommentsError = "" };
        Render();
        await LoadAsync(state.Track.Id, app.Navigation.Generation, app.Navigation.Token);
    }

    internal double CurrentTimestamp(SoundCloudTrack track) => audio.Current()?.Id == track.Id
        ? Math.Clamp(audio.Progress() * 1000, 0, Math.Max(0, track.DurationSeconds * 1000 - 1)) : 0;

    internal bool CanPostTrackComment => !app.Demo && app.User() != null && app.Api.Session is { } session && State is { } state &&
        state.Track.Commentable != false && !pendingCommentPosts.Contains((session, state.Track.Id));

    private void RefreshCommentSendAvailability()
    {
        Send.IsEnabled = CanPostTrackComment && !string.IsNullOrWhiteSpace(Input.Text);
        Input.IsEnabled = CanPostTrackComment;
        trackCommentDraftTime.IsVisible = Input.Text.Length > 0;
        trackCommentDraftTime.Text = TrackText.FormatTime((State?.CommentTimestamp ?? 0) / 1000);
    }

    internal void RefreshComposer()
    {
        if (State is not { } state) return;
        Title.Text = Heading(state.Track.CommentCount ?? state.Comments.Comments.Length);
        if (trackCommentComposerTrackId != state.Track.Id)
        {
            trackCommentComposerTrackId = state.Track.Id;
            if (Composer.IsFocusWithin) shell.Window().FocusManager.ClearFocus();
            Actions.SetExpanded(false, animate: false);
        }
        renderingCommentDraft = true;
        try { Input.Text = state.CommentDraft; }
        finally { renderingCommentDraft = false; }
        Input.Placeholder = state.Track.Commentable == false ? UiText.Get("comments.disabled") : app.User() == null || app.Api.Session == null
            ? UiText.Get("comments.signInToComment") : UiText.Get("comments.input.placeholder");
        RefreshCommentSendAvailability();
        var userId = app.User()?.Id ?? 0;
        if (trackCommentAvatarUser == userId) return;
        trackCommentAvatarUser = userId; OwnAvatar.Source = Icons.Source("user", TextAppearance.MutedIcon);
        if (app.User()?.AvatarUrl is not { } url) return;
        var session = app.Api.Session;
        app.Run(async () =>
        {
            var image = await app.Artwork.SharedArtworkAsync(url);
            if (!app.Disposed() && app.User()?.Id == userId && app.Api.Session == session && image != null) OwnAvatar.Source = image;
        });
    }

    internal async Task PostAsync()
    {
        if (!CanPostTrackComment || State is not { } state || app.Api.Session is not { } session) return;
        var body = state.CommentDraft.Trim();
        if (body.Length == 0 || !pendingCommentPosts.Add((session, state.Track.Id))) return;
        var generation = app.Navigation.Generation;
        // A navigation read can be cancelled independently. Cancelling a write
        // terminates the shared browser worker, including current playback.
        var token = app.Lifetime;
        RefreshCommentSendAvailability();
        try
        {
            var comment = await app.Api.CreateTrackCommentAsync(state.Track.Id, body, state.CommentTimestamp ?? CurrentTimestamp(state.Track), token);
            if (app.Disposed() || app.Api.Session != session) return;
            ui.UpdateProfile(app.User()!.Id, state.Track, comment, true);
            if (CommitTrackCommentState(state.Track.Id, latest => TrackCommentUpdates.Post(latest, comment, state.CommentDraft)))
                app.Status.Value = UiText.Get("comments.posted");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || app.Api.Session != session) { return; }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or NotSupportedException or ArgumentException)
        { if (app.Api.Session == session && ui.IsCurrent(state.Track.Id, generation)) app.Status.Value = app.Error(error); }
        finally
        {
            pendingCommentPosts.Remove((session, state.Track.Id));
            if (app.Api.Session == session && app.Page.Value == Page.Track && State?.Track.Id == state.Track.Id) RefreshComposer();
        }
    }

    private bool CommitTrackCommentState(long trackId, Func<TrackDetailState, TrackDetailState> update)
    {
        foreach (var entry in app.Navigation.History)
            if (entry.Snapshot is { Detail: { } detail } snapshot && detail.Track.Id == trackId)
                entry.Snapshot = snapshot with { Detail = update(detail) };
        if (app.Page.Value != Page.Track || State?.Track.Id != trackId) return false;
        ++trackCommentsRevision; ++CountRevision;
        State = update(State);
        ui.RenderHeader(); Render();
        return true;
    }

    private bool CanDeleteTrackComment(long trackId, SoundCloudComment comment) => app.Api.Session is { } session && !app.Demo &&
        State?.Track.Id == trackId && app.User() is { } viewer && comment.User?.Id == viewer.Id &&
        !pendingCommentDeletes.Contains((session, comment.Id));

    private async Task ConfirmDeleteTrackCommentAsync(SoundCloudTrack track, SoundCloudComment comment)
    {
        if (!CanDeleteTrackComment(track.Id, comment)) return;
        var generation = app.Navigation.Generation; var session = app.Api.Session;
        if (await shell.Confirm(UiText.Get("comments.delete.confirmation"), comment.Body, shell.Window()) &&
            app.Api.Session == session && ui.IsCurrent(track.Id, generation)) await DeleteAsync(track, comment);
    }

    internal async Task DeleteAsync(SoundCloudTrack track, SoundCloudComment comment)
    {
        if (!CanDeleteTrackComment(track.Id, comment) || app.Api.Session is not { } session || app.User() is not { } viewer ||
            !pendingCommentDeletes.Add((session, comment.Id))) return;
        var generation = app.Navigation.Generation; var token = app.Lifetime;
        try
        {
            await app.Api.DeleteTrackCommentAsync(track.Id, comment, viewer.Id, token);
            if (app.Disposed() || app.Api.Session != session) return;
            ui.UpdateProfile(viewer.Id, track, comment, false);
            if (CommitTrackCommentState(track.Id, state => TrackCommentUpdates.Delete(state, comment)))
                app.Status.Value = UiText.Get("comments.deleted");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || app.Api.Session != session) { return; }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or NotSupportedException)
        { if (app.Api.Session == session && ui.IsCurrent(track.Id, generation)) app.Status.Value = app.Error(error); }
        finally { pendingCommentDeletes.Remove((session, comment.Id)); }
    }
}
