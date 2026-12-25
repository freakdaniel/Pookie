using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class StudioPage
{
    private readonly HashSet<LibraryItemMotion> visibleRows = [];
    private readonly Dictionary<long, Point> previousPositions = [];

    // All changed labels and the ring share a timeline. Recycled rows join at its current position.
    private readonly Dictionary<FrameworkElement, Action<double>> changes = [];
    private Dictionary<long, SoundCloudTrack>? previousTracks;
    private AnimationClock? transition;
    private double progress = 1;

    private static bool SameRow(object left, object right)
    {
        if (left is not SoundCloudTrack a || right is not SoundCloudTrack b) return Equals(left, right);
        return a.Id == b.Id && a.Title == b.Title && a.Author == b.Author && a.DurationSeconds == b.DurationSeconds &&
            a.ArtworkUrl == b.ArtworkUrl && a.User?.AvatarUrl == b.User?.AvatarUrl && a.Sharing == b.Sharing &&
            a.PlaybackCount == b.PlaybackCount && a.LikesCount == b.LikesCount && a.CommentCount == b.CommentCount &&
            a.RepostsCount == b.RepostsCount && a.PermalinkUrl == b.PermalinkUrl;
    }

    private void BeginChanges(StudioSnapshot? before, StudioSnapshot after)
    {
        FinishChanges();
        if (before == null || !dashboard.IsVisible || TrackLoading.Skeleton.IsVisible) return;
        var old = before.Owner;
        var owner = after.Owner;
        if (before.Insights == after.Insights && old.EffectiveUploadQuota == owner.EffectiveUploadQuota &&
            before.Tracks.Items.Length == after.Tracks.Items.Length &&
            before.Tracks.Items.Zip(after.Tracks.Items).All(pair => pair.First.Track is { } a && pair.Second.Track is { } b && SameRow(a, b))) return;
        if (DesktopMotion.PrefersReducedMotion()) return;
        previousTracks = before.Tracks.Items.Select(item => item.Track).OfType<SoundCloudTrack>().ToDictionary(track => track.Id);
        foreach (var row in visibleRows)
        {
            if (row.TrackId is not long id) continue;
            var point = row.PaintedPosition;
            previousPositions[id] = point;
            row.Retarget(point, afterArrange: true);
        }
        progress = 0;
        transition ??= new AnimationClock(TimeSpan.FromMilliseconds(380), Easing.CubicBezier(.2, 0, .2, 1))
        {
            TickCallback = PaintChanges,
            CompletedCallback = FinishChanges
        };
        transition.Start();
    }

    private void PaintChanges(double value)
    {
        progress = value;
        foreach (var paint in changes.Values) paint(value);
    }

    private void FinishChanges()
    {
        if (previousTracks == null) return;
        transition?.Stop();
        PaintChanges(1);
        previousTracks = null;
        previousPositions.Clear();
        foreach (var row in visibleRows) row.ResetMotion();
        changes.Clear();
    }

    private void Animate(FrameworkElement element, Action<double> paint)
    {
        changes[element] = paint;
        paint(progress);
    }

    private void SetCount(TextBlock label, long? from, long? to)
    {
        if (previousTracks != null && from != to && from is long start && to is long end && Math.Abs((double)end - start) > 1)
        {
            Animate(label, t => label.Text = TrackText.DetailCount(t == 1 ? end : (long)Math.Round(start + ((double)end - start) * t)));
            return;
        }
        SetValue(label, TrackText.DetailCount(from), TrackText.DetailCount(to));
    }

    private void SetValue(TextBlock label, string from, string to)
    {
        if (previousTracks == null || from == to) { label.Text = to; return; }
        Animate(label, t =>
        {
            label.Text = t < .5 ? from : to;
            label.Opacity = Math.Abs(t * 2 - 1);
        });
    }

    private SoundCloudTrack BindMotion(LibraryItemMotion motion, SoundCloudTrack track)
    {
        visibleRows.Add(motion);
        motion.TrackId = track.Id;
        if (previousTracks == null) return track;
        var old = previousTracks.GetValueOrDefault(track.Id);
        if (previousPositions.TryGetValue(track.Id, out var point)) motion.Retarget(point);
        else if (old == null)
        {
            // Give the old covers time to slide out of the new row before revealing it.
            var start = previousPositions.Count == 0 ? 0 : .68;
            Animate(motion, t => motion.Opacity = Math.Clamp((t - start) / (1 - start), 0, 1));
        }
        return old ?? track;
    }

    private void ResetRow(FrameworkElement view, TemplateContext context)
    {
        var motion = (LibraryItemMotion)view;
        changes.Remove(motion);
        motion.TrackId = null;
        motion.ResetMotion();
        visibleRows.Remove(motion);
        foreach (var key in RowLabels)
        {
            var cell = context.Get<TextBlock>(key);
            changes.Remove(cell);
            cell.Opacity = 1;
        }
    }
}
