using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Animation;

namespace Pookie.App;

/// <summary>Shared button appearance and metrics for playback controls.</summary>
internal static class PlayerAppearance
{
    internal const double BarHeight = 72;
    internal const double IdleIconOpacity = .60;
    internal static readonly Color LikedHeart = Color.FromRgb(184, 51, 78);
    internal static readonly Color SecondaryText = TextAppearance.Secondary;

    internal static Button CreateButton(FrameworkElement content, Action action, ObservableValue<bool>? active = null)
    {
        bool hovered = false;
        void Refresh() => content.Opacity = hovered || active?.Value == true ? 1 : IdleIconOpacity;
        Refresh();
        if (active != null) active.Changed += Refresh;
        content.Transitions = [Transition.Create(UIElement.OpacityProperty, 190, Easing.CubicBezier(0.2, 0, 0, 1))];
        return new Button().Background(Color.Transparent).BorderThickness(0).Content(new Grid().Columns("*").Rows("*")
            .Children(content.CenterHorizontal().CenterVertical())).Padding(0).Width(28).Height(28).CenterVertical().CornerRadius(6)
            .OnMouseEnter(_ => { hovered = true; Refresh(); }).OnMouseLeave(_ => { hovered = false; Refresh(); }).OnClick(action);
    }
}
