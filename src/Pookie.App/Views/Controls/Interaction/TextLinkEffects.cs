using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Animation;

namespace Pookie.App;

/// <summary>Applies the shared hover transition to inline profile and track links.</summary>
internal static class TextLinkEffects
{
    internal static void AttachHover(TextBlock text, Func<Color, Color> hoverColour, Func<bool>? available = null)
    {
        Color? normal = null;
        var motion = new AnimationClock(TimeSpan.FromMilliseconds(240), Easing.CubicBezier(.4, 0, .2, 1));
        // Resolve the themed resting colour on first hover, then interpolate from
        // the displayed colour so interrupted hover/leave motions stay continuous.
        text.Transitions = [];
        void Animate(Color target)
        {
            motion.Stop(); var from = text.Foreground;
            motion.TickCallback = t =>
            {
                if (text.FindVisualRoot() is not Aprillz.MewUI.Window) { motion.Stop(); text.Foreground = normal ?? target; return; }
                text.Foreground = from.Lerp(target, t);
            };
            motion.CompletedCallback = () => text.Foreground = target;
            motion.Start();
        }
        text.MouseEnter += _ =>
        {
            if (available?.Invoke() == false) return;
            normal ??= text.Foreground; Animate(hoverColour(normal.Value));
        };
        text.MouseLeave += _ => { if (normal is { } resting) Animate(resting); };
    }
}
