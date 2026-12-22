using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Automation;
using Aprillz.MewUI.Input;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

/// <summary>Modal shortcut editor with focus, conflict preview and explicit commit.</summary>
internal sealed class ShortcutRecorder
{
    private readonly Func<ShortcutBinding, string> assigned;
    private readonly Func<ShortcutBinding, string, ShortcutBinding[]> conflictsFor;
    private readonly Action<ShortcutBinding, string, ShortcutBinding[]> store;
    private readonly TextBlock title, caption;
    private Key? capturedUntilRelease;
    internal ModalDialog Dialog { get; }
    internal Button SaveButton { get; }
    internal TextBlock SaveLabel { get; }
    internal TextBlock Notice { get; }
    internal Border Capture { get; }
    internal Border Preview { get; }
    internal ShortcutBinding? Binding { get; private set; }
    internal string? Pending { get; private set; }

    internal void Release(Key key)
    {
        if (key == capturedUntilRelease) capturedUntilRelease = null;
    }

    internal void Deactivate()
    {
        capturedUntilRelease = null;
        Close();
    }

    internal ShortcutRecorder(Color edge, Func<ShortcutBinding, string> assigned,
        Func<ShortcutBinding, string, ShortcutBinding[]> conflictsFor,
        Action<ShortcutBinding, string, ShortcutBinding[]> store)
    {
        this.assigned = assigned;
        this.conflictsFor = conflictsFor;
        this.store = store;
        title = new TextBlock().FontSize(23).SemiBold().TextWrapping(TextWrapping.Wrap);
        caption = new TextBlock().FontSize(13).Foreground(TextAppearance.Secondary).CenterHorizontal();
        Preview = new Border().Background(Color.Transparent).BorderThickness(0).Center();
        Capture = new Border().Height(118).CornerRadius(16).BorderThickness(1)
            .Background(Color.FromRgb(28, 28, 32)).Focusable(true).Child(new StackPanel().Vertical().Spacing(12).Center()
                .Children(caption, Preview));
        Capture.IsTabStop = true;
        Capture.GotFocus += () => Capture.BorderBrush = Color.FromRgb(108, 108, 122);
        Capture.LostFocus += () => Capture.BorderBrush = edge;
        Notice = new TextBlock().FontSize(13).Foreground(TrackButtons.OnSelected).TextWrapping(TextWrapping.Wrap).IsVisible(false);
        var cancel = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.cancel")).FontSize(14).SemiBold(), Close, TrackButtons.Glass);
        SaveLabel = new TextBlock().FontSize(14).SemiBold().Foreground(TrackButtons.OnPrimary);
        SaveButton = TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(
            Icons.View("check", 18, TrackButtons.OnPrimary).CenterVertical(), SaveLabel.CenterVertical()), Save, TrackButtons.Filled);
        var body = new StackPanel().Vertical().Spacing(18).Margin(28).Children(title,
            new TextBlock().Text(UiText.Get("shortcuts.recorder.prompt")).Foreground(TextAppearance.Secondary).FontSize(14),
            Capture, Notice, new StackPanel().Horizontal().Spacing(8).Right().Children(cancel, SaveButton));
        Dialog = new ModalDialog(TrackDialogChrome.MatteBody(body).Width(540), Capture,
            staticBackdrop: true, cacheTransition: true, backdropTint: TrackDialogChrome.MatteTint) { DismissRequested = Close };
    }

    internal void Open(ShortcutBinding binding, Button trigger)
    {
        trigger.Focus();
        Binding = binding;
        title.Text = binding.Title;
        ShowGesture(null);
        Dialog.Show();
    }

    internal void Close()
    {
        Binding = null;
        Pending = null;
        Dialog.Close();
    }

    internal void ShowGesture(string? value)
    {
        if (Binding is not { } binding) return;
        Pending = value;
        var shown = value ?? assigned(binding);
        var conflicts = conflictsFor(binding, shown);
        caption.Text = value == null ? (shown.Length == 0 ? UiText.Get("shortcuts.noneAssigned") : UiText.Get("shortcuts.current"))
            : value.Length == 0 ? UiText.Get("shortcuts.unassigned") : UiText.Get("shortcuts.recorder.new");
        Preview.Child = ShortcutKeycaps.View(shown, large: true);
        AutomationProperties.SetName(Capture, caption.Text + (shown.Length > 0 ? ". " + ShortcutBinding.Display(shown) : ""));
        SaveLabel.Text = conflicts.Length == 0 ? UiText.Get("common.save") : UiText.Get("shortcuts.reassign");
        SaveButton.IsEnabled = value != null && value != assigned(binding);
        Notice.IsVisible = conflicts.Length > 0;
        if (conflicts.Length > 0)
            Notice.Text = UiText.Compose($"{UiText.Get("shortcuts.conflict.assignedPrefix")}{UiText.Join(", ", conflicts.Select(other => UiText.Compose($"«{other.Title}»")))}{UiText.Get("shortcuts.conflict.removal")}");
        Dialog.InvalidateTransitionSnapshot();
    }

    private void Save()
    {
        if (Binding is not { } binding || Pending is not { } value || !SaveButton.IsEnabled) return;
        store(binding, value, conflictsFor(binding, value));
        Close();
    }
    internal bool HandleKey(KeyEventArgs e, bool buttonFocused)
    {
        if (e.IsRepeat && capturedUntilRelease == e.Key) { e.Handled = true; return true; }
        if (!Dialog.IsOpen) return false;
        if (e.Key is Key.Escape or Key.Tab) return Dialog.HandleKey(e);
        // Allow normal activation of Cancel/Save after Tab moves focus there.
        if (e.Modifiers == ModifierKeys.None && e.Key is Key.Space or Key.Enter &&
            buttonFocused) return true;
        e.Handled = true;
        if (e.IsRepeat || e.Key == Key.None) return true;
        capturedUntilRelease = e.Key;
        if (e.Key == Key.Enter && e.Modifiers == ModifierKeys.None) Save();
        else if (e.Key == Key.Backspace && e.Modifiers == ModifierKeys.None) ShowGesture("");
        else if (e.Key is Key.Enter or Key.ContextMenu || e.Key == Key.F10 && e.ShiftKey)
        {
            ShowGesture(null);
            Notice.Text = UiText.Get("shortcuts.recorder.reserved");
            Notice.IsVisible = true;
        }
        else ShowGesture(new KeySequence(new KeyGesture(e.Key, e.Modifiers)).ToString());
        return true;
    }
}
