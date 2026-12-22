using Aprillz.MewUI.Controls;

namespace Pookie.App;

/// <summary>Keeps the visible bubble fixed during history paging and follows the bottom until the user scrolls away.</summary>
internal sealed class ChatScrollController
{
    private double lastBottomExtent = -1;
    private double viewportMaximum = -1;
    internal double ViewportWidth { get; private set; }
    internal double ViewportHeight { get; private set; }
    private int passesThisFrame;
    internal bool BubbleAnchor { get; private set; }
    internal bool Following { get; private set; }
    internal bool WasAtBottom { get; private set; }
    internal bool ToBottom { get; private set; }
    internal bool Animated { get; private set; }
    internal bool Restoring => RestoreOffset != null || (ToBottom || Following) && !Animated;
    internal double? RestoreOffset { get; private set; }
    internal string? AnchorId { get; private set; }
    internal double AnchorY { get; private set; }
    internal int RestorePasses { get; private set; }
    internal (double Maximum, double Offset)? Prepend { get; private set; }

    internal void Presented() => passesThisFrame = 0;

    internal void Reset()
    {
        CancelRestoration();
        UserScrolled();
        ViewportWidth = ViewportHeight = RestorePasses = passesThisFrame = 0;
        lastBottomExtent = viewportMaximum = -1;
    }

    internal void UserScrolled() => Animated = ToBottom = WasAtBottom = Following = false;
    internal void FollowResize() => Following = true;
    internal void StopFollowing() => Following = false;

    internal void RequestBottom(bool animate)
    {
        CancelRestoration();
        Animated = animate;
        ToBottom = true;
        WasAtBottom = !animate;
        lastBottomExtent = -1;
    }

    internal void Restore(string? id, double y, double offset, bool bubble = false)
    {
        AnchorId = id;
        AnchorY = y;
        RestoreOffset = offset;
        BubbleAnchor = bubble;
        RestorePasses = 0;
        Prepend = null;
    }

    internal void PreserveOffset((double Maximum, double Offset) before) => Prepend = before;

    internal void Advanced(double delta)
    {
        if (RestoreOffset != null) AnchorY -= delta;
    }

    internal void CancelRestoration()
    {
        RestoreOffset = null;
        AnchorId = null;
        BubbleAnchor = false;
        Prepend = null;
    }

    internal bool AtBottom(ScrollViewer? viewer, SmoothScroll? motion)
    {
        if (RestoreOffset != null) return false;
        if (viewer == null) return true;
        // A wheel gesture revokes follow intent before the first spring frame moves the viewport.
        if (!Animated && motion?.IsRunning == true) return false;
        var maximum = SmoothScroll.Maximum(viewer);
        return maximum - viewer.VerticalOffset < 12 || WasAtBottom && Math.Abs(maximum - viewportMaximum) > .1;
    }

    internal bool Synchronize(ScrollViewer viewer, SmoothScroll? motion, double dpiScale, bool resizing,
        Func<string, bool, double?> locate, Func<bool> animationRunning)
    {
        var changed = false;
        var maximum = SmoothScroll.Maximum(viewer);
        var extentChanged = Math.Abs(viewportMaximum - maximum) > .1;
        viewportMaximum = maximum;
        if (RestoreOffset is { } restore)
        {
            // Variable-height rows can keep invalidating their own anchor while
            // a resize is running. Let that frame present before refining again;
            // otherwise layout starves the very clock it is waiting to finish.
            if (passesThisFrame++ >= 16) return false;
            var anchorY = AnchorId == null ? null : locate(AnchorId, BubbleAnchor);
            var requested = anchorY.HasValue ? viewer.VerticalOffset + anchorY.Value - viewer.Bounds.Y - AnchorY : restore;
            var target = Math.Clamp(requested, 0, maximum);
            var tolerance = .5 / dpiScale + .01;
            if (Math.Abs(target - viewer.VerticalOffset) > tolerance)
            {
                var before = viewer.VerticalOffset;
                if (motion != null)
                    motion.CorrectLayoutOffset(target - viewer.VerticalOffset);
                else { viewer.SetScrollOffsets(0, target); }
                changed = Math.Abs(viewer.VerticalOffset - before) > .01;
            }
            // A rounded or clamped offset may be the closest representable
            // position. Its residual anchor error is not another layout change.
            // A larger window can make the old anchor unreachable at the end of
            // history. Accept the nearest edge after bounded extent refinement.
            var animating = animationRunning();
            if (++RestorePasses >= 3 && !animating && (!changed || RestorePasses >= 16)) { RestoreOffset = null; AnchorId = null; BubbleAnchor = false; }
            // Keep the anchor through the drawer animation, but only request
            // another layout when its offset actually needs correcting. The
            // animation already schedules the next frame; reporting a change
            // here forced eight redundant restore passes on every stable frame.
            else if (!animating) changed = true;
        }
        if (RestoreOffset == null && WasAtBottom &&
            (extentChanged || Math.Abs(ViewportWidth - viewer.ActualWidth) > .1 || Math.Abs(ViewportHeight - viewer.ActualHeight) > .1))
            ToBottom = true;
        ViewportWidth = viewer.ActualWidth; ViewportHeight = viewer.ActualHeight;
        if (Following) ToBottom = true;
        if (ToBottom)
        {
            var settled = Math.Abs(maximum - lastBottomExtent) < .1 && Math.Abs(maximum - viewer.VerticalOffset) <= 1;
            var previousMaximum = lastBottomExtent;
            lastBottomExtent = maximum;
            if (Animated && motion is { Enabled: true })
            {
                if (!settled && (!motion.IsRunning || Math.Abs(previousMaximum - maximum) > .1)) motion.ScrollTo(maximum);
                settled &= !motion.IsRunning;
            }
            else
            {
                if (Math.Abs(maximum - viewer.VerticalOffset) > .1) {
                    motion?.Stop();
                    viewer.SetScrollOffsets(0, maximum);
                    changed = true;
                }
                if (!settled) changed = true;
            }
            if (settled) { Animated = ToBottom = false; lastBottomExtent = -1; if (!resizing) Following = false; }
        }
        else if (Prepend is { } anchor)
        {
            Prepend = null;
            var delta = anchor.Offset + maximum - anchor.Maximum - viewer.VerticalOffset;
            if (motion != null) motion.CorrectLayoutOffset(delta);
            else viewer.SetScrollOffsets(0, viewer.VerticalOffset + delta);
            changed = true;
        }
        WasAtBottom = RestoreOffset == null && maximum - viewer.VerticalOffset < 12 &&
            motion?.IsRunning != true;
        return changed;
    }
}
