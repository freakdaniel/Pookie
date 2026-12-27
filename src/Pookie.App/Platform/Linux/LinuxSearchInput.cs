using System.Runtime.InteropServices;
using System.Text;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;

namespace Pookie.App.Platform;

// Preserve normal XIM/IBus composition. Only supply a character if the backend
// forwarded the key to the app but its legacy XLookupString lost Unicode text.
internal sealed partial class LinuxSearchInput : IDisposable
{
    private readonly Window window;
    private readonly TextBase[] fields;
    private PendingKey? pending;
    private bool disposed;

    /// <summary>Connects the window and its text fields to Linux input handling</summary>
    /// <param name="window">Window hosting the input fields</param>
    /// <param name="fields">Text controls receiving native input</param>
    public LinuxSearchInput(Window window, params TextBase[] fields)
    {
        this.window = window;
        this.fields = fields;
        window.NativeMessage += OnNativeMessage;
        window.PreviewKeyDown += OnKeyDown;
        foreach (var field in fields) field.TextInput += OnTextInput;
    }

    private void OnNativeMessage(NativeMessageEventArgs e)
    {
        // Finish the previous event before processing another key, including
        // ASCII, backspace or mouse input; dispatcher-only delivery reorders it.
        CompletePending();
        if (e is not X11NativeMessageEventArgs { EventType: 2 } x11 ||
            window.FocusManager.FocusedElement is not TextBase field || !fields.Contains(field) ||
            field.IsReadOnly || ((ITextCompositionClient)field).IsComposing) return;
        var key = Marshal.PtrToStructure<XKeyEvent>(x11.EventPointer);
        if ((key.State & (4 | 8 | 64)) != 0) return; // Ctrl, Alt and Super shortcuts; allow AltGr.
        if (XkbLookupKeySym(key.Display, (byte)key.KeyCode, key.State, out _, out var symbol) == 0) return;
        var character = gdk_keyval_to_unicode((uint)symbol);
        if (character < 128 || !Rune.IsValid((int)character)) return;
        pending = new(field, new Rune((int)character).ToString());
        var captured = pending;
        Application.Current!.Dispatcher!.BeginInvoke(() =>
        {
            if (!disposed && ReferenceEquals(pending, captured)) CompletePending();
        });
    }

    private void OnKeyDown(KeyEventArgs e)
    {
        pending?.ForwardedKey = e;
    }

    private void OnTextInput(TextInputEventArgs e)
    {
        if (pending == null) return;
        // XLookupString emits Latin-1, which the backend decodes as UTF-8.
        // Discard that invalid byte rather than inserting a replacement glyph.
        if (e.Text == "\uFFFD") { e.Handled = true; return; }
        pending.Delivered = true;
    }

    private void CompletePending()
    {
        var key = pending;
        pending = null;
        if (key == null || key.Delivered || key.ForwardedKey is not { Handled: false } ||
            !ReferenceEquals(window.FocusManager.FocusedElement, key.Field) || key.Field.IsReadOnly ||
            ((ITextCompositionClient)key.Field).IsComposing) return;
        ((ITextInputClient)key.Field).HandleTextInput(new(key.Text));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        disposed = true;
        pending = null;
        window.NativeMessage -= OnNativeMessage;
        window.PreviewKeyDown -= OnKeyDown;
        foreach (var field in fields) field.TextInput -= OnTextInput;
    }

    private sealed class PendingKey(TextBase field, string text)
    {
        /// <summary>Text control that received the native key event</summary>
        public TextBase Field { get; } = field;
        /// <summary>Text associated with the pending key event</summary>
        public string Text { get; } = text;
        /// <summary>Key event awaiting native input processing</summary>
        public KeyEventArgs? ForwardedKey;
        /// <summary>Whether the pending key reached its destination</summary>
        public bool Delivered;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XKeyEvent
    {
        /// <summary>X11 event type code</summary>
        public int Type;
        /// <summary>Serial number of the last processed X request</summary>
        public nuint Serial;
        /// <summary>Whether the event was sent explicitly by a client</summary>
        public int SendEvent;
        /// <summary>X connection, event window, root window and child window</summary>
        public nint Display, Window, Root, Subwindow;
        /// <summary>X server timestamp in milliseconds</summary>
        public nuint Time;
        /// <summary>Coordinates relative to the event window and root window</summary>
        public int X, Y, RootX, RootY;
        /// <summary>Modifier mask and hardware key code</summary>
        public uint State, KeyCode;
        /// <summary>Whether the event and root windows share a screen</summary>
        public int SameScreen;
    }

    [LibraryImport("libX11.so.6")] private static partial int XkbLookupKeySym(nint display, byte keyCode, uint state, out uint consumedModifiers, out nuint symbol);
    [LibraryImport("libgdk-3.so.0")] private static partial uint gdk_keyval_to_unicode(uint symbol);
}
