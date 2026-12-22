using System.Numerics;
using Aprillz.MewUI.Animation;
using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class TrackCommentsController
{
    private static readonly Transition[] MarkerRise =
        [Transition.Create(TransformDecorator.TransformProperty, 380, Easing.CubicBezier(.26, 1.56, .46, 1))];
    private static readonly Transition[] MarkerFade =
        [Transition.Create(UIElement.OpacityProperty, 160, Easing.CubicBezier(.2, 0, .2, 1))];

    internal Grid WaveformLayer = null!;
    internal CommentMarkerLayer MarkerLayer = null!;
    internal sealed record TrackCommentMarker(Button Button, Image Avatar, TransformDecorator Motion, double Fraction, SoundCloudComment Comment)
    { internal long AvatarGeneration = -1; }
    internal readonly List<TrackCommentMarker> Markers = [];
    private long trackCommentMarkerTrack;
    internal WaveCommentPreview WaveCommentPreview = null!;
    private DispatcherTimer CommentPreviewTimer = null!;
    internal TrackCommentMarker? trackHoveredComment, trackFocusedComment, AutoComment;
    private double? previousTrackCommentPosition;
    private readonly HashSet<(long Track, long Comment, long Generation)> pendingTrackReplies = [];

    private Grid TrackCommentView(SoundCloudComment comment, SoundCloudTrack track, bool reply = false)
    {
        var size = reply ? 28 : 44;
        var avatar = new Image { VectorCacheMode = ImageVectorCacheMode.Direct }.Width(size).Height(size).StretchMode(Stretch.UniformToFill);
        avatar.Source = Icons.Source("user", TextAppearance.MutedIcon);
        var name = new CommentTextBlock().Text(comment.User?.Username ?? UiText.Get("profile.soundcloudUser")).FontSize(14).Bold().CenterVertical()
            .MaxWidth(200).TextTrimming(TextTrimming.CharacterEllipsis);
        ui.UserLink(name, () => comment.User); ui.UserLink(avatar, () => comment.User);
        var top = new StackPanel().Horizontal().Spacing(6).Children(name);
        if (ValidTime(comment, track) is { } timestamp)
        {
            top.Add(new CommentTextBlock().Text(UiText.Get("comments.track.preposition")).FontSize(12).Foreground(TextAppearance.Secondary).CenterVertical());
            var time = TrackButtons.Action(new CommentTextBlock().Text(TrackText.FormatTime(timestamp / 1000)).FontSize(12).Bold()
                .Foreground(TrackButtons.OnCommentTime).IsHitTestVisible(false), () => app.Run(() => audio.SeekAsync(track, timestamp / 1000 / track.DurationSeconds)),
                TrackButtons.CommentTime, 24).Padding(6, 0);
            top.Add(time);
        }
        var age = TrackText.DetailAge(comment.CreatedAt);
        if (age.Length > 0) top.Add(new CommentTextBlock().Text("· " + age).FontSize(12).Foreground(TextAppearance.Secondary).CenterVertical());
        var more = TrackButtons.Icon(Icons.View("dots-three", 20).Center(), () => { }, TrackButtons.Text, 28);
        CommentMenus.Attach(more, () => shell.Copy(comment.Body), () => ui.OpenLink(track.PermalinkUrl),
            app.User() is { } viewer && comment.User?.Id == viewer.Id,
            () => app.Run(() => ConfirmDeleteTrackCommentAsync(track, comment)), () => CanDeleteTrackComment(track.Id, comment));
        var actions = new StackPanel().Horizontal().Spacing(12).Children(
            TrackButtons.Action(new CommentTextBlock().Text(UiText.Get("chats.reply.action")).FontSize(13).SemiBold(),
                () => ui.OpenLink(track.PermalinkUrl), TrackButtons.Text, 28).Padding(0), more);
        var text = new StackPanel().Vertical().Spacing(4).Column(1).Children(top,
            new CommentTextBlock().Text(comment.Body).FontSize(14).FontWeight(FontWeight.Normal).TextWrapping(TextWrapping.Wrap), actions);
        if (!reply)
        {
            var replies = new StackPanel().Vertical().Spacing(14).Margin(0, 10, 0, 0);
            foreach (var item in comment.Replies) replies.Add(TrackCommentView(item, track, reply: true));
            if (comment.RepliesCursor != null)
            {
                var moreReplies = TrackButtons.Action(new TextBlock().Text(UiText.Get("comments.replies.loadMore")).FontSize(13).SemiBold(), () => { }, TrackButtons.Text, 28).Left();
                moreReplies.IsEnabled = !pendingTrackReplies.Contains((track.Id, comment.Id, app.Navigation.Generation));
                moreReplies.OnClick(() => app.Run(async () =>
                {
                    moreReplies.IsEnabled = false;
                    try { await MoreRepliesAsync(track, comment); }
                    finally { moreReplies.IsEnabled = true; }
                }));
                replies.Add(moreReplies);
            }
            if (replies.Children.Count > 0) text.Add(replies);
        }
        var root = new Grid().Columns($"{size},*").Rows("Auto").Spacing(reply ? 8 : 12).Children(
            new Border().CornerRadius(size / 2d).ClipToBounds().Child(avatar).Column(0).Top(), text);
        // Never allocate a texture as tall as an entire reply thread.
        if (OperatingSystem.IsLinux() && (reply || comment.Replies.Length == 0))
            root.CacheMode = new BitmapCache();
        ui.LoadAvatar(avatar, comment.User?.AvatarUrl, track.Id, null);
        return root;
    }

    internal async Task MoreRepliesAsync(SoundCloudTrack track, SoundCloudComment comment)
    {
        var generation = app.Navigation.Generation;
        if (comment.RepliesCursor == null || !pendingTrackReplies.Add((track.Id, comment.Id, generation))) return;
        var token = app.Navigation.Token;
        try
        {
            var result = await app.Api.GetTrackRepliesAsync(track.Id, comment.Id, comment.RepliesCursor, token);
            if (!ui.IsCurrent(track.Id, generation)) return;
            var comments = State!.Comments.Comments.Select(item => item.Id != comment.Id ? item : item with
            {
                Replies = item.Replies.Concat(result.Comments).DistinctBy(r => r.Id).ToArray(),
                ReplyCount = result.Total,
                RepliesCursor = result.Cursor == comment.RepliesCursor ? null : result.Cursor
            }).ToArray();
            State = State with { Comments = State.Comments with { Comments = comments } };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || app.Lifetime.IsCancellationRequested) { return; }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or NotSupportedException)
        { if (ui.IsCurrent(track.Id, generation)) app.Status.Value = app.Error(error); }
        finally
        {
            pendingTrackReplies.Remove((track.Id, comment.Id, generation));
            if (ui.IsCurrent(track.Id, generation)) Render();
        }
    }

    internal static double? ValidTime(SoundCloudComment comment, SoundCloudTrack track) =>
        comment.Timestamp is { } time && double.IsFinite(time) && time >= 0 && time / 1000 < track.DurationSeconds ? time : null;

    internal void RenderMarkers()
    {
        if (State is not { } state) return;
        if (trackCommentMarkerTrack != state.Track.Id || !app.Preferences().ShowCommentMarkers)
        {
            ResetPreview();
            MarkerLayer.Clear(); Markers.Clear(); trackCommentMarkerTrack = state.Track.Id;
        }
        if (!app.Preferences().ShowCommentMarkers) return;
        var timed = state.Comments.Comments.Where(c => ValidTime(c, state.Track) != null).Take(50).ToArray();
        foreach (var old in Markers.Where(m => !timed.Any(c => c.Id == m.Comment.Id && c.Timestamp == m.Comment.Timestamp &&
            c.Body == m.Comment.Body && c.User == m.Comment.User && c.Timestamp / 1000 / state.Track.DurationSeconds == m.Fraction)).ToArray())
        { MarkerLayer.Remove(old.Button); old.Avatar.Source = null; Markers.Remove(old); }
        foreach (var comment in timed)
        {
            if (Markers.FirstOrDefault(m => m.Comment.Id == comment.Id) is { } existing)
            { LoadTrackCommentMarkerAvatar(existing, state.Track.Id); continue; }
            var fraction = comment.Timestamp!.Value / 1000 / state.Track.DurationSeconds;
            const int size = CommentMarkerLayer.Diameter;
            var image = new Image().Width(size).Height(size).StretchMode(Stretch.UniformToFill);
            var motion = new TransformDecorator
            {
                Child = new Border().CornerRadius(size / 2).ClipToBounds().Child(image),
                Transform = Matrix3x2.CreateScale(.5f) * Matrix3x2.CreateTranslation(0, 6),
                Transitions = MarkerRise
            };
            // Override the theme's 28 DIP minimum so the hit area matches the avatar.
            var marker = TrackButtons.Icon(motion, () => app.Run(() => audio.SeekAsync(state.Track, fraction)), TrackButtons.Text, size)
                .MinHeight(size).Left().CenterVertical();
            marker.IsHitTestVisible = marker.Focusable = false;
            marker.Opacity = 0;
            marker.Transitions = MarkerFade;
            var slot = new TrackCommentMarker(marker, image, motion, fraction, comment);
            // The cached strip must include complete avatars even when it is
            // captured while their screen positions are partly above the window.
            VisualTree.Visit(marker, element => { if (element is UIElement visual) visual.SkipViewportCull = true; });
            marker.MouseEnter += _ => { trackHoveredComment = slot; RefreshTrackCommentPreview(); };
            marker.MouseLeave += _ => { if (trackHoveredComment == slot) trackHoveredComment = null; RefreshTrackCommentPreview(); };
            marker.GotFocus += () => { trackFocusedComment = slot; RefreshTrackCommentPreview(); };
            marker.LostFocus += () => { if (trackFocusedComment == slot) trackFocusedComment = null; RefreshTrackCommentPreview(); };
            Markers.Add(slot); MarkerLayer.Add(marker);
            LoadTrackCommentMarkerAvatar(slot, state.Track.Id);
        }
        RefreshTrackCommentPreview();
        PositionTrackCommentMarkers();
    }

    private void LoadTrackCommentMarkerAvatar(TrackCommentMarker marker, long trackId)
    {
        if (marker.Avatar.Source != null || marker.AvatarGeneration == app.Navigation.Generation) return;
        marker.AvatarGeneration = app.Navigation.Generation;
        ui.LoadAvatar(marker.Avatar, marker.Comment.User?.AvatarUrl, trackId, () =>
        {
            if (marker.Avatar.Source == null || !Markers.Contains(marker)) return;
            marker.Motion.Transform = Matrix3x2.Identity;
            marker.Button.Opacity = 1;
            marker.Button.IsHitTestVisible = marker.Button.Focusable = true;
        });
    }

    private void PositionTrackCommentMarkers()
    {
        var width = WaveformLayer.ActualWidth;
        const int size = CommentMarkerLayer.Diameter, inset = CommentMarkerLayer.Inset;
        var right = Math.Max(inset, width - size - inset);
        foreach (var marker in Markers)
            marker.Button.Margin = new Thickness(Math.Clamp(marker.Fraction * width - size / 2, inset, right), 0, 0, 0);
        MarkerLayer.InvalidateVisual();
    }

    private void RefreshTrackCommentPreview()
    {
        if (trackHoveredComment != null && !Markers.Contains(trackHoveredComment)) trackHoveredComment = null;
        if (trackFocusedComment != null && !Markers.Contains(trackFocusedComment)) trackFocusedComment = null;
        if (AutoComment != null && !Markers.Contains(AutoComment)) AutoComment = null;
        var marker = trackHoveredComment ?? trackFocusedComment ?? AutoComment;
        WaveCommentPreview.Show(marker?.Comment, marker?.Fraction ?? 0);
    }

    internal void AdvancePreview(double seconds, bool playing)
    {
        if (!app.Preferences().ShowCommentMarkers || audio.Current()?.Id != State?.Track.Id ||
            waveform.Bounds.Bottom <= ui.Scroll().Bounds.Y || waveform.Bounds.Y >= ui.Scroll().Bounds.Bottom)
        {
            previousTrackCommentPosition = null; AutoComment = null; CommentPreviewTimer.Stop(); RefreshTrackCommentPreview(); return;
        }
        if (!playing) { previousTrackCommentPosition = null; return; }
        // Ordinary ticks cross a small interval. A seek/resume only considers
        // the destination, never bursts through every comment it skipped.
        var continuous = previousTrackCommentPosition is { } previous && seconds >= previous && seconds - previous <= 1.5;
        var start = continuous ? previousTrackCommentPosition!.Value : Math.Max(-.001, seconds - .45);
        previousTrackCommentPosition = seconds;
        if (!continuous) { AutoComment = null; CommentPreviewTimer.Stop(); }
        TrackCommentMarker? crossed = null;
        foreach (var marker in Markers)
        {
            var at = marker.Comment.Timestamp!.Value / 1000;
            if (at > start && at <= seconds && (crossed == null || at > crossed.Comment.Timestamp!.Value / 1000)) crossed = marker;
        }
        // Keep one readable automatic card for its display interval. Comments
        // crossed meanwhile are skipped, not queued; hover remains unrestricted.
        if (crossed == null || continuous && AutoComment != null)
        { if (!continuous) RefreshTrackCommentPreview(); return; }
        AutoComment = crossed; CommentPreviewTimer.Stop(); CommentPreviewTimer.Start(); RefreshTrackCommentPreview();
    }

    internal void ResetPreview()
    {
        CommentPreviewTimer?.Stop(); previousTrackCommentPosition = null;
        trackHoveredComment = trackFocusedComment = AutoComment = null;
        WaveCommentPreview?.Reset();
    }
}
