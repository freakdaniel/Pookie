using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;
using Pookie.App.Platform;

namespace Pookie.App;

internal sealed record WindowInputBindings(
    ShortcutRecorder Recorder, Func<ShortcutBinding, string> Assigned, List<Action> Refreshers,
    Func<ShortcutAction, bool> Execute, ObservableValue<SettingsSection> SettingsSection,
    Func<bool> Blocked, ModalDialog? Widevine, ModalDialog Login, ModalDialog Playlist, ModalDialog StudioTrack,
    Func<bool> PickerClosing, ObservableValue<bool> PickerOpen, Action ClosePicker,
    ObservableValue<bool> Searching, Action CloseSearch);

/// <summary>Routes keys through dialogs, overlays, focused controls and configured shortcuts in that order.</summary>
internal sealed class WindowInputController : IDisposable
{
    private readonly Window window;
    private readonly WindowComponents parts;
    private readonly WindowInputBindings input;
    private readonly Dictionary<(KeyGesture Key, bool Expanded), ShortcutBinding> shortcutKeys = [];
    private readonly Dictionary<(string Button, bool Expanded), ShortcutBinding> shortcutMouse = [];

    internal WindowInputController(Window window, WindowComponents parts, WindowInputBindings input)
    {
        this.window = window;
        this.parts = parts;
        this.input = input;
        window.InputMap.Unmap(ShortcutBinding.RepaintGesture);
        input.Refreshers.Add(Rebuild);
        Rebuild();
        window.PreviewKeyDown += Preview;
        window.KeyDown += Bubble;
        window.NativeMessage += OnNativeMessage;
        window.PreviewKeyUp += OnKeyUp;
        window.Deactivated += input.Recorder.Deactivate;
        input.SettingsSection.Changed += input.Recorder.Close;
        parts.Page.Changed += input.Recorder.Close;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        input.Refreshers.Remove(Rebuild);
        window.PreviewKeyDown -= Preview;
        window.KeyDown -= Bubble;
        window.NativeMessage -= OnNativeMessage;
        window.PreviewKeyUp -= OnKeyUp;
        window.Deactivated -= input.Recorder.Deactivate;
        input.SettingsSection.Changed -= input.Recorder.Close;
        parts.Page.Changed -= input.Recorder.Close;
    }

    private void OnNativeMessage(NativeMessageEventArgs args) => ShortcutMouseInput.Route(args, HandleShortcutMouse);
    private void OnKeyUp(KeyEventArgs e) => input.Recorder.Release(e.Key);

    private void Preview(KeyEventArgs e)
    {
        if (input.Recorder.HandleKey(e, window.FocusManager.FocusedElement is Button)) return;
        if (input.Widevine?.HandleKey(e) == true || input.Login.HandleKey(e) || parts.Chats.Music.Dialog.HandleKey(e)) return;
        if (input.PickerClosing()) { e.Handled = true; return; }
        if (input.StudioTrack.IsVisible)
        {
            if (!input.StudioTrack.IsOpen) e.Handled = true;
            else if (!InAppPopup.HandleKey(window, e)) input.StudioTrack.HandleKey(e);
            return;
        }
        if (parts.Editor.Dialog.IsOpen && InAppPopup.HandleKey(window, e)) return;
        if (parts.Editor.Dialog.HandleKey(e) || parts.Sharing.HandleKey(e) || input.Playlist.HandleKey(e)) return;
        if (InAppPopup.HandleKey(window, e)) return;
        if (parts.Chats.Overlays.HandleOverlayKey(e.Key) || CloseMenu(e.Key) || parts.Chats.Overlays.HandleMediaKey(e.Key))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            if (input.PickerOpen.Value) { e.Handled = true; input.ClosePicker(); return; }
            if (parts.Track.Comments.CancelInput()) { e.Handled = true; return; }
            if (parts.Player.IsOpen) { e.Handled = true; parts.Player.SetOpen(false); return; }
            if (input.Searching.Value) { e.Handled = true; input.CloseSearch(); }
        }
        if (e.Modifiers != ModifierKeys.None) HandleShortcutKey(e);
    }

    private bool CloseMenu(Key key)
    {
        if (key != Key.Escape || !parts.Menus.Entries.Any(menu => menu.Layer.IsOpen)) return false;
        parts.Menus.CloseAll();
        return true;
    }

    private void Bubble(KeyEventArgs e)
    {
        if (e.Modifiers == ModifierKeys.None) HandleShortcutKey(e);
        // Diagnostics may run in a text field after its own handler has had a chance to consume the chord.
        else if (!e.Handled && !input.Recorder.Dialog.IsVisible &&
            shortcutKeys.TryGetValue((new(e.Key, e.Modifiers), parts.Player.IsOpen), out var binding) &&
            binding.Action == ShortcutAction.RepaintOverlay)
            e.Handled = e.IsRepeat || input.Execute(binding.Action);
    }

    internal bool OverlayActive => input.Blocked() || !window.IsActive || input.Widevine?.IsOpen == true ||
        input.Login.IsOpen || input.PickerClosing() || input.Playlist.IsOpen || parts.Editor.Dialog.IsOpen || input.StudioTrack.IsVisible ||
        parts.Sharing.Dialog.IsOpen || parts.Chats.Overlays.BlocksShortcuts || InAppPopup.IsPresenting(window) ||
        Application.Current!.AllWindows.Any(child => child.Owner == window && child.IsVisible);

    private void Rebuild()
    {
        shortcutKeys.Clear(); shortcutMouse.Clear();
        foreach (var binding in ShortcutBinding.All)
        {
            var value = input.Assigned(binding);
            foreach (var expanded in new[] { false, true })
            {
                if (!binding.Supports(expanded)) continue;
                if (value is "Mouse4" or "Mouse5") shortcutMouse.TryAdd((value, expanded), binding);
                else if (KeyGesture.TryParse(value, out var key)) shortcutKeys.TryAdd((key, expanded), binding);
            }
        }
    }

    private void HandleShortcutMouse(string value)
    {
        if (OverlayActive) return;
        if (input.Recorder.Binding != null) input.Recorder.ShowGesture(value);
        else if (input.Recorder.Dialog.IsVisible) return;
        else if (shortcutMouse.TryGetValue((value, parts.Player.IsOpen), out var match)) input.Execute(match.Action);
    }

    private void HandleShortcutKey(KeyEventArgs e)
    {
        if (e.Handled || input.Recorder.Dialog.IsVisible || !shortcutKeys.TryGetValue((new(e.Key, e.Modifiers), parts.Player.IsOpen), out var binding) || OverlayActive) return;
        var focus = window.FocusManager.FocusedElement;
        if (focus is ITextCompositionClient { IsComposing: true }) return;
        if (focus is TextBase or SelectableTextBlock &&
            !WindowShortcutPolicy.AllowedInEditor(binding.Action, e.Key, e.PrimaryKey, e.AltKey)) return;
        if (e.IsRepeat && !WindowShortcutPolicy.Repeatable(binding.Action))
        {
            e.Handled = true;
            return;
        }
        e.Handled = input.Execute(binding.Action);
    }
}
