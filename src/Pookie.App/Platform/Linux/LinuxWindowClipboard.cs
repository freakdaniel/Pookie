using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Aprillz.MewUI;
using Aprillz.MewUI.Platform;

namespace Pookie.App.Platform;

// Own the selection with the visible application window. In XWayland this lets
// the compositor associate a copy with the focused application instead of GTK's
// separate, hidden clipboard window. A dedicated X connection receives selection
// requests that the MewUI event dispatcher otherwise drops. GTK is an optional
// read fallback: a Wayland-only GDK_BACKEND must never disable system copying.
internal sealed partial class LinuxWindowClipboard : IClipboardService, IDisposable
{
    private readonly Window window;
    private readonly GtkClipboardService? reader;
    private readonly string selectionName;
    private nint display;
    private nuint selection, selectionTime, requestWindow;
    private string text = "";

    internal LinuxWindowClipboard(Window window, GtkClipboardService? reader, string selectionName = "CLIPBOARD")
    {
        this.window = window; this.reader = reader; this.selectionName = selectionName;
        display = XOpenDisplay(0);
    }

    internal LinuxWindowClipboard ForSelection(GtkClipboardService? clipboardReader, string name) =>
        new(window, clipboardReader, name);

    /// <summary>Attempts to publish text to the system clipboard</summary>
    /// <param name="value">Text to place on the clipboard</param>
    /// <returns>True if the clipboard accepted the text</returns>
    public bool TrySetText(string value)
    {
        if (display == 0 || window.Handle == 0) return reader?.TrySetText(value) == true;
        image = null;
        selection = Atom(selectionName);
        text = value;
        return ClaimSelection();
    }

    private bool ClaimSelection()
    {
        selectionTime = ServerTime();
        // Xlib queues this request. Only the server round trip confirms ownership.
        _ = XSetSelectionOwner(display, selection, (nuint)window.Handle, selectionTime);
        return OwnsSelection();
    }

    /// <summary>Checks whether the clipboard advertises a text representation</summary>
    /// <returns>True if a text format is available</returns>
    public bool HasText() => OwnsSelection() ? image == null && text.Length > 0 : display != 0 &&
        XGetSelectionOwner(display, Atom(selectionName)) != 0;

    /// <summary>Attempts to obtain the current clipboard text</summary>
    /// <param name="value">Receives the clipboard text</param>
    /// <returns>True if the text was retrieved</returns>
    public bool TryGetText(out string value)
    {
        if (OwnsSelection()) { value = image == null ? text : ""; return image == null; }
        if (display != 0 && ReadSelection("UTF8_STRING", out value)) return true;
        if (reader != null && reader.TryGetText(out value)) return true;
        if (display != 0 && ReadSelection("STRING", out value)) return true;
        value = ""; return false;
    }

    // A separate X connection belongs exclusively to this worker. Never pump
    // the visible window's connection, or GTK, from a background thread.
    internal async Task<string?> ReadTextAsync(CancellationToken token)
    {
        if (OwnsSelection()) return image == null ? text : null;
        var result = await Task.Run(() =>
        {
            using var read = new LinuxWindowClipboard(window, null, selectionName);
            if (read.display != 0 && (read.ReadSelection("UTF8_STRING", out var value, token) || read.ReadSelection("STRING", out value, token))) return value;
            return null;
        }, token);
        return result ?? (reader == null ? null : await reader.ReadTextAsync(token));
    }

    private bool ReadSelection(string targetName, out string value, CancellationToken token = default)
    {
        value = "";
        if (requestWindow == 0)
            requestWindow = XCreateSimpleWindow(display, XDefaultRootWindow(display), 0, 0, 1, 1, 0, 0, 0);
        if (requestWindow == 0) return false;
        var requestedSelection = Atom(selectionName);
        if (XGetSelectionOwner(display, requestedSelection) == 0) return false;
        var target = Atom(targetName); var property = Atom("_POOKIE_CLIPBOARD_READ");
        _ = XDeleteProperty(display, requestWindow, property);
        _ = XConvertSelection(display, requestedSelection, target, property, requestWindow, 0);
        _ = XFlush(display);
        var buffer = Marshal.AllocHGlobal(24 * IntPtr.Size);
        try
        {
            var timeout = Stopwatch.StartNew();
            while (timeout.ElapsedMilliseconds < 1500)
            {
                token.ThrowIfCancellationRequested();
                PumpImages();
                while (XPending(display) > 0)
                {
                    _ = XNextEvent(display, buffer);
                    var type = Marshal.ReadInt32(buffer);
                    if (type == 30) Reply(Marshal.PtrToStructure<SelectionRequest>(buffer));
                    if (type == 28) ImagePropertyChanged(Marshal.PtrToStructure<PropertyEvent>(buffer));
                    if (type != 31) continue;
                    var notify = Marshal.PtrToStructure<SelectionNotify>(buffer);
                    if (notify.Requestor != requestWindow || notify.Selection != requestedSelection || notify.Target != target) continue;
                    if (notify.Property == 0) return false;
                    var result = XGetWindowProperty(display, requestWindow, property, 0, 262144, 1, 0,
                        out var actualType, out var format, out var count, out var remaining, out var data);
                    try
                    {
                        if (result != 0 || actualType != target || format != 8 || remaining != 0 || count > 1048576 || (count != 0 && data == 0)) return false;
                        var bytes = new byte[(int)count];
                        if (bytes.Length > 0) Marshal.Copy(data, bytes, 0, bytes.Length);
                        value = (targetName == "STRING" ? Encoding.Latin1 : Encoding.UTF8).GetString(bytes);
                        return true;
                    }
                    finally { if (data != 0) _ = XFree(data); }
                }
                Thread.Sleep(1);
            }
            return false;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private bool OwnsSelection() => display != 0 && selection != 0 && window.Handle != 0 &&
        XGetSelectionOwner(display, selection) == (nuint)window.Handle;

    private nuint Atom(string name) => XInternAtom(display, name, 0);

    private nuint ServerTime()
    {
        // Core input events may be absent with XInput2, and async URL resolution
        // can outlive the click timestamp. Request a fresh server timestamp.
        var property = Atom("_POOKIE_CLIPBOARD_TIMESTAMP");
        _ = XSelectInput(display, (nuint)window.Handle, 1 << 22); // PropertyChangeMask
        XChangeBytes(display, (nuint)window.Handle, property, Atom("INTEGER"), 8, 0, [0], 1);
        _ = XSync(display, 0);
        var buffer = Marshal.AllocHGlobal(24 * IntPtr.Size);
        try
        {
            while (XCheckTypedWindowEvent(display, (nuint)window.Handle, 28, buffer) != 0)
            {
                var ev = Marshal.PtrToStructure<PropertyEvent>(buffer);
                if (ev.Atom == property) return ev.Time;
            }
            return 0; // CurrentTime if the server supplied no notification.
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    internal void Pump()
    {
        if (display == 0) return;
        PumpImages();
        if (XPending(display) == 0) return;
        var buffer = Marshal.AllocHGlobal(24 * IntPtr.Size);
        try
        {
            for (var count = 0; count < 32 && XPending(display) > 0; count++)
            {
                _ = XNextEvent(display, buffer);
                var type = Marshal.ReadInt32(buffer);
                if (type == 30)
                    Reply(Marshal.PtrToStructure<SelectionRequest>(buffer));
                else if (type == 28)
                    ImagePropertyChanged(Marshal.PtrToStructure<PropertyEvent>(buffer));
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private void Reply(SelectionRequest request)
    {
        if (selection == 0 || request.Selection != selection || request.Owner != (nuint)window.Handle) return;
        var property = request.Property != 0 ? request.Property : request.Target;
        var supported = true;
        if (request.Target == Atom("TARGETS"))
        {
            nuint[] targets = image != null ? [Atom("TARGETS"), Atom("TIMESTAMP"), Atom("image/png")] :
                [Atom("TARGETS"), Atom("TIMESTAMP"), Atom("UTF8_STRING"), Atom("text/plain;charset=utf-8"), Atom("text/plain"), Atom("TEXT"), Atom("STRING")];
            XChangeAtoms(display, request.Requestor, property, Atom("ATOM"), 32, 0, targets, targets.Length);
        }
        else if (request.Target == Atom("TIMESTAMP"))
            XChangeAtoms(display, request.Requestor, property, Atom("INTEGER"), 32, 0, [selectionTime], 1);
        else if (request.Target == Atom("image/png") && image != null)
        { ReplyImage(request, image); return; }
        else if (image == null && (request.Target == Atom("UTF8_STRING") || request.Target == Atom("text/plain;charset=utf-8") ||
                 request.Target == Atom("text/plain") || request.Target == Atom("TEXT") || request.Target == Atom("STRING")))
        {
            var bytes = (request.Target == Atom("STRING") ? Encoding.Latin1 : Encoding.UTF8).GetBytes(text);
            XChangeBytes(display, request.Requestor, property, request.Target == Atom("TEXT") ? Atom("UTF8_STRING") : request.Target, 8, 0, bytes, bytes.Length);
        }
        else supported = false;
        Notify(request, supported ? property : 0);
    }

    private void Notify(SelectionRequest request, nuint property)
    {
        var notify = new SelectionNotify { Type = 31, Display = display, Requestor = request.Requestor,
            Selection = request.Selection, Target = request.Target, Property = property, Time = request.Time };
        var buffer = Marshal.AllocHGlobal(24 * IntPtr.Size);
        try
        {
            Marshal.Copy(new byte[24 * IntPtr.Size], 0, buffer, 24 * IntPtr.Size);
            Marshal.StructureToPtr(notify, buffer, false);
            if (XSendEvent(display, request.Requestor, 0, 0, buffer) == 0)
            {
                imageTransfers.Remove((request.Requestor, property));
                Diagnostics.StartupLog.Event("clipboard.notify-failed");
            }
            _ = XFlush(display);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (display != 0)
        {
            DisposeImages();
            if (requestWindow != 0) { _ = XDestroyWindow(display, requestWindow); requestWindow = 0; }
            _ = XCloseDisplay(display); imageErrorDisplays.TryRemove(display, out _); display = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyEvent
    {
        /// <summary>X11 event type code</summary>
        public int Type;
        /// <summary>Serial number of the last processed X request</summary>
        public nuint Serial;
        /// <summary>Whether the event was sent explicitly by a client</summary>
        public int SendEvent;
        /// <summary>Connection that delivered the event</summary>
        public nint Display;
        /// <summary>Affected window, property atom and server timestamp</summary>
        public nuint Window, Atom, Time;
        /// <summary>Whether the property changed or was deleted</summary>
        public int State;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct SelectionRequest
    {
        /// <summary>X11 event type code</summary>
        public int Type;
        /// <summary>Serial number of the last processed X request</summary>
        public nuint Serial;
        /// <summary>Whether the event was sent explicitly by a client</summary>
        public int SendEvent;
        /// <summary>Connection that delivered the event</summary>
        public nint Display;
        /// <summary>Selection owner, requesting window, format atoms and timestamp</summary>
        public nuint Owner, Requestor, Selection, Target, Property, Time;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct SelectionNotify
    {
        /// <summary>X11 event type code</summary>
        public int Type;
        /// <summary>Serial number of the last processed X request</summary>
        public nuint Serial;
        /// <summary>Whether the event was sent explicitly by a client</summary>
        public int SendEvent;
        /// <summary>Connection that delivered the event</summary>
        public nint Display;
        /// <summary>Destination window, selection, target and property atoms, and timestamp</summary>
        public nuint Requestor, Selection, Target, Property, Time;
    }
    [LibraryImport("libX11.so.6")] private static partial nuint XDefaultRootWindow(nint display);
    [LibraryImport("libX11.so.6")] private static partial nuint XCreateSimpleWindow(nint display, nuint parent, int x, int y, uint width, uint height, uint borderWidth, nuint border, nuint background);
    [LibraryImport("libX11.so.6")] private static partial int XDestroyWindow(nint display, nuint window);
    [LibraryImport("libX11.so.6")] private static partial int XDeleteProperty(nint display, nuint window, nuint property);
    [LibraryImport("libX11.so.6")] private static partial int XConvertSelection(nint display, nuint selection, nuint target, nuint property, nuint requestor, nuint time);
    [LibraryImport("libX11.so.6")] private static partial int XGetWindowProperty(nint display, nuint window, nuint property, nint offset, nint length, int delete, nuint requestedType,
        out nuint actualType, out int format, out nuint count, out nuint remaining, out nint data);
    [LibraryImport("libX11.so.6")] private static partial int XFree(nint data);
    [LibraryImport("libX11.so.6")] private static partial nint XOpenDisplay(nint name);
    [LibraryImport("libX11.so.6")] private static partial int XCloseDisplay(nint display);
    [LibraryImport("libX11.so.6")] private static partial int XSelectInput(nint display, nuint window, nint mask);
    [LibraryImport("libX11.so.6")] private static partial int XSync(nint display, int discard);
    [LibraryImport("libX11.so.6")] private static partial int XCheckTypedWindowEvent(nint display, nuint window, int type, nint ev);
    [LibraryImport("libX11.so.6")] private static partial int XPending(nint display);
    [LibraryImport("libX11.so.6")] private static partial int XNextEvent(nint display, nint ev);
    [LibraryImport("libX11.so.6")] private static partial nuint XInternAtom(nint display, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int onlyIfExists);
    [LibraryImport("libX11.so.6")] private static partial int XSetSelectionOwner(nint display, nuint selection, nuint owner, nuint time);
    [LibraryImport("libX11.so.6")] private static partial nuint XGetSelectionOwner(nint display, nuint selection);
    [LibraryImport("libX11.so.6", EntryPoint = "XChangeProperty")] private static partial int XChangeBytes(nint display, nuint window, nuint property, nuint type, int format, int mode, byte[] data, int count);
    [LibraryImport("libX11.so.6", EntryPoint = "XChangeProperty")] private static partial int XChangeAtoms(nint display, nuint window, nuint property, nuint type, int format, int mode, nuint[] data, int count);
    [LibraryImport("libX11.so.6")] private static partial int XSendEvent(nint display, nuint window, int propagate, nint mask, nint ev);
    [LibraryImport("libX11.so.6")] private static partial int XFlush(nint display);
}
