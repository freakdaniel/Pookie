using System.Numerics;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.Localization;

namespace Pookie.App;

// Keep fields at their natural height. Only the viewport and scroll extent animate.
internal sealed class StudioDetails : Panel
{
    internal const double Inset = 14;
    private const double Gap = 10;
    private readonly AnimationClock motion = new(TimeSpan.FromMilliseconds(280), Easing.CubicBezier(.32, 0, .24, 1));
    private readonly TransformDecorator caret = new() { Child = Icons.View("caret-down", 16), IsHitTestVisible = false };
    private readonly FrameworkElement fields;
    private bool expanded;
    internal double Progress { get; private set; }
    internal Button Header { get; }

    internal StudioDetails(FrameworkElement fields)
    {
        this.fields = fields;
        Margin = new Thickness(-Inset, 0, 0, 0);
        Header = TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(
            new TextBlock().Text(UiText.Get("studio.details")).FontSize(15).SemiBold().CenterVertical(),
            caret.CenterVertical()), Toggle, TrackButtons.Text, 36).Padding(Inset, 0);
        Add(Header);
        Add(fields.IsVisible(false));
    }

    private void Toggle()
    {
        motion.Stop();
        expanded = !expanded;
        var from = Progress;
        var target = expanded ? 1d : 0d;
        fields.IsVisible = true;
        fields.IsHitTestVisible = expanded;
        if (DesktopMotion.PrefersReducedMotion() || from == target) { Apply(target); return; }
        motion.TickCallback = t => Apply(from + (target - from) * t);
        motion.CompletedCallback = () => Apply(target);
        motion.Start();
    }

    private void Apply(double value)
    {
        Progress = value;
        fields.Opacity = value;
        if (value == 0 && !expanded) fields.IsVisible = false;
        caret.Transform = Matrix3x2.CreateRotation((float)(-Math.PI * value));
        InvalidateMeasure();
    }

    /// <inheritdoc/>
    protected override Size MeasureContent(Size size)
    {
        Header.Measure(size);
        if (fields.IsVisible) fields.Measure(new(Math.Max(0, size.Width - Inset), double.PositiveInfinity));
        return new(Header.DesiredSize.Width, Header.DesiredSize.Height + Progress * (fields.DesiredSize.Height + Gap));
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size size)
    {
        Header.Arrange(new(Bounds.X, Bounds.Y, Header.DesiredSize.Width, Header.DesiredSize.Height));
        if (fields.IsVisible)
            fields.Arrange(new(Bounds.X + Inset, Bounds.Y + Header.DesiredSize.Height + Gap,
                Math.Max(0, size.Width - Inset), fields.DesiredSize.Height));
        return size;
    }

    /// <inheritdoc/>
    protected override ChildClip? GetChildClip(UIElement child) => child == fields ? new ChildClip(Bounds) : null;
    /// <inheritdoc/>
    protected override void OnDispose() { motion.Stop(); base.OnDispose(); }
}
