using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

/// <summary>Coordinates header popups, focus restoration and the queue drawer.</summary>
internal sealed class ShellMenus(Func<Window> window, ObservableValue<bool> queueOpen, Action closeAttachments)
{
    private readonly List<(ObservableValue<bool> State, MenuLayer Layer, Button Anchor)> shellMenus = [];

    internal IReadOnlyList<(ObservableValue<bool> State, MenuLayer Layer, Button Anchor)> Entries => shellMenus;

    internal FloatingMenuLayer Create(Button trigger, FrameworkElement anchor, GlassCard card, ObservableValue<bool> state, FloatingMenuPlacement placement)
    {
        var layer = new FloatingMenuLayer(anchor, card, placement).Initialize();
        Register(trigger, layer, state);
        return layer;
    }

    internal void Register(Button anchor, MenuLayer layer, ObservableValue<bool> state)
    {
        // Give empty card areas a focus target, so interacting inside does not dismiss the menu.
        layer.Card.Focusable = true;
        shellMenus.Add((state, layer, anchor));
        state.Changed += () =>
        {
            if (state.Value)
            {
                foreach (var other in shellMenus) if (!ReferenceEquals(other.State, state)) other.State.Value = false;
                closeAttachments(); layer.Show(); anchor.Focus();
            }
            else
            {
                if (layer.IsFocusWithin) KeyboardFocusFeedback.Restore(anchor,
                    window().FocusManager.FocusedElement is Control focused && KeyboardFocusFeedback.IsVisible(focused));
                layer.Close();
            }
        };
        anchor.OnKeyDown(e =>
        {
            if (e.Key is Key.Up or Key.Down) { e.Handled = true; state.Value = true; }
        });
    }

    internal void DismissUnfocused()
    {
        // Check after focus routing has completed, including moves between items in the card.
        foreach (var menu in shellMenus)
            if (menu.State.Value && !menu.Anchor.IsFocusWithin && !menu.Layer.IsFocusWithin &&
                !(ReferenceEquals(menu.State, queueOpen) && menu.Layer.IsMouseOver) && !InAppPopup.HasFocusFor(menu.Layer))
                menu.State.Value = false;
    }

    internal void CloseAll(bool immediate = false)
    {
        foreach (var menu in shellMenus)
        {
            menu.State.Value = false;
            if (immediate) menu.Layer.Close(true);
        }
    }

    internal static Button Choice(string icon, string text, Action action)
    {
        var button = TrackButtons.Action(new StackPanel().Horizontal().Spacing(12).Children(
            Icons.View(icon, 21).CenterVertical(), new TextBlock().Text(text).FontSize(14).CenterVertical()),
            action, TrackButtons.Text, PopupAppearance.RowHeight).Padding(12, 0);
        ((FrameworkElement)button.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
        return button;
    }
}
