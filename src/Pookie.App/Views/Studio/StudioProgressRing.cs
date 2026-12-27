using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

internal sealed class StudioProgressRing : Control
{
    internal static readonly MewProperty<double> FractionProperty = MewProperty<double>.Register<StudioProgressRing>(
        nameof(Fraction), 0, MewPropertyOptions.AffectsRender);
    private readonly PathGeometry arc = new();
    private bool unknown;

    internal double Fraction => GetValue(FractionProperty);

    internal void Update(double? next)
    {
        if (unknown != (next == null))
        {
            unknown = next == null;
            InvalidateVisual();
        }
        SetValue(FractionProperty, next ?? 0);
    }

    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        const double radius = 7.5, thickness = 3;
        var center = Bounds.Center;
        var circle = new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2);
        context.DrawEllipse(circle, Color.FromArgb(78, 255, 255, 255), thickness);
        var fraction = Fraction;
        if (fraction >= 1) context.DrawEllipse(circle, Color.White, thickness);
        else if (fraction > 0)
        {
            const double start = -Math.PI / 2;
            arc.Reset();
            arc.Arc(center.X, center.Y, radius, radius, start, start + Math.Tau * fraction, false);
            context.DrawPath(arc, Color.White, thickness);
        }
        else if (unknown)
            context.FillEllipse(new Rect(center.X - 1.5, center.Y - 1.5, 3, 3), Color.White);
    }
}
