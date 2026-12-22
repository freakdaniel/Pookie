using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

/// <summary>Builds section tabs and animates selection only while the group remains visible.</summary>
internal static class SectionTabs
{
    private static readonly StyleSheet sectionButtonStyles = CreateSectionButtonStyles();

    private static StyleSheet CreateSectionButtonStyles()
    {
        var sheet = new StyleSheet();
        sheet.Define("section-button", () => Style.DeriveFromDefault<Button>(setters: [
            Setter.Create(Control.BackgroundProperty, Color.Transparent),
            Setter.Create(Control.BorderBrushProperty, Color.Transparent),
            Setter.Create(Control.BorderThicknessProperty, 0d)
        ]));
        return sheet;
    }

    internal static Button Create<T>(string title, ObservableValue<T> selected, T target, Action action,
        bool animateSelection = true, Func<T, bool>? showsTabs = null)
    {
        bool Active(T value) => EqualityComparer<T>.Default.Equals(value, target);
        var label = new TextBlock().Text(title).FontSize(16).SemiBold()
            .Foreground(Active(selected.Value) ? Color.White : TextAppearance.Secondary).IsHitTestVisible(false);
        label.Transitions = [Transition.Create(Control.ForegroundProperty, 180)];
        var underline = new Border().Height(2).Background(Color.White)
            .Opacity(Active(selected.Value) ? 1d : 0d).IsHitTestVisible(false);
        underline.Transitions = animateSelection ? [Transition.Create(UIElement.OpacityProperty, 180)] : [];
        var button = new Button().StyleSheet(sectionButtonStyles).StyleName("section-button")
            .Background(Color.Transparent).BorderThickness(0).Padding(0).Left()
            .BindIsEnabled(selected, value => !Active(value))
            .Content(new StackPanel().Vertical().Spacing(9).Children(label, underline).IsHitTestVisible(false))
            .OnClick(() => { if (!Active(selected.Value)) action(); });
        void RefreshInk() => label.Foreground = Active(selected.Value) || button.IsMouseOver ? Color.White : TextAppearance.Secondary;
        button.MouseEnter += _ => RefreshInk();
        button.MouseLeave += _ => RefreshInk();
        var hoverTransition = label.Transitions;
        var lineTransition = underline.Transitions;
        var wasVisible = showsTabs?.Invoke(selected.Value) ?? true;
        selected.Changed += () =>
        {
            var visible = showsTabs?.Invoke(selected.Value) ?? true;
            if (!wasVisible && !visible) return;
            var animate = animateSelection && wasVisible && visible;
            wasVisible = visible;
            if (!animate) { label.Transitions = []; underline.Transitions = []; }
            RefreshInk();
            underline.Opacity = Active(selected.Value) ? 1d : 0d;
            if (!animate) { label.Transitions = hoverTransition; underline.Transitions = lineTransition; }
        };
        return button;
    }
}
