using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

internal sealed class HeaderNavigation : StackPanel
{
    private readonly AnimationClock motion = SelectionMotion.CreateClock();
    private HeaderButton? anchor;
    private bool selected;
    private double startX, startWidth, progress = 1, stretch, opacity;

    private Rect Target => anchor == null ? Rect.Empty : ShellHeader.StateLayerBounds(anchor, GetDpi() / 96d);
    private Rect Slot
    {
        get
        {
            var target = Target;
            if (progress == 1) return target;
            var x = Bounds.X + startX;
            return new(x + (target.X - x) * progress, target.Y,
                startWidth + (target.Width - startWidth) * progress, target.Height);
        }
    }

    internal Rect SelectionBounds => opacity == 0 ? Rect.Empty : SelectionMotion.Bounds(Slot, stretch, Bounds.X, Bounds.Right);
    internal bool Animating => motion.IsRunning;

    internal void Select(HeaderButton? button)
    {
        if (button == (selected ? anchor : null)) return;
        // Retarget from the current frame, including a partially stretched or fading pill.
        var current = Slot;
        motion.Stop();
        selected = button != null;
        anchor = button ?? anchor;
        var target = Target;
        var alpha = selected ? 1d : 0d;
        if (target.IsEmpty || Opacity == 0 || FindVisualRoot() is not Window || DesktopMotion.PrefersReducedMotion())
        {
            Finish();
            return;
        }
        if (opacity == 0) current = target;
        startX = current.X - Bounds.X;
        startWidth = current.Width;
        var distance = Math.Abs(target.Center.X - current.Center.X) / target.Width;
        var startStretch = stretch;
        var startOpacity = opacity;
        progress = 0;
        motion.TickCallback = t =>
        {
            progress = t;
            stretch = SelectionMotion.Stretch(startStretch, distance, t);
            opacity = startOpacity + (alpha - startOpacity) * t;
            InvalidateVisual();
        };
        motion.CompletedCallback = Finish;
        motion.Start();

        void Finish()
        {
            progress = 1;
            stretch = 0;
            opacity = alpha;
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        base.OnRender(context);
        if (opacity <= 0) return;
        var bounds = SelectionBounds;
        var radius = bounds.Height / 2;
        var fill = TrackButtons.StateColor(Color.Transparent, TrackButtons.OnSurface, HeaderButton.SelectedOpacity * opacity);
        context.FillRoundedRectangle(bounds, radius, radius, fill);
    }

    /// <inheritdoc/>
    protected override void OnDispose() { motion.Stop(); base.OnDispose(); }
}
