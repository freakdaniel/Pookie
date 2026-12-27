using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Aprillz.MewUI.Platform;

namespace Pookie.App.Platform;

// GTK owns a separate connection to the desktop. Pump it on the UI thread so
// other applications can request copied text without xclip/wl-copy subprocesses.
internal sealed partial class GtkClipboardService : IClipboardService
{
    private readonly nint clipboard;
    private readonly nint selection;
    private ReadRequest? pendingRead;
    private static readonly TextReceivedCallback textReceived = OnTextReceived;

    private GtkClipboardService(nint clipboard, nint selection)
    {
        this.clipboard = clipboard;
        this.selection = selection;
    }

    /// <summary>Opens the GTK clipboard when a compatible display is available</summary>
    /// <param name="selectionName">X11 selection to access</param>
    /// <returns>Clipboard service, or null if GTK cannot provide the selection</returns>
    public static GtkClipboardService? TryCreate(string selectionName = "CLIPBOARD")
    {
        if (!OperatingSystem.IsLinux()) return null;
        try
        {
            // MewUI currently uses X11, including XWayland on Wayland desktops.
            // Use the same display and selection ownership model for GTK.
            gdk_set_allowed_backends("x11");
            if (gtk_init_check(0, 0) == 0) return null;
            var atom = gdk_atom_intern(selectionName, 0);
            var clipboard = gtk_clipboard_get(atom);
            return clipboard == 0 ? null : new(clipboard, atom);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    /// <summary>Attempts to publish text to the system clipboard</summary>
    /// <param name="text">Text to place on the clipboard</param>
    /// <returns>True if the clipboard accepted the text</returns>
    public bool TrySetText(string text)
    {
        gtk_clipboard_set_text(clipboard, text, Encoding.UTF8.GetByteCount(text));
        return true;
    }

    /// <summary>Checks whether the clipboard advertises a text representation</summary>
    /// <returns>True if a text format is available</returns>
    public bool HasText() => gdk_selection_owner_get(selection) != 0;

    /// <summary>Attempts to obtain the current clipboard text</summary>
    /// <param name="text">Receives the clipboard text</param>
    /// <returns>True if the text was retrieved</returns>
    public bool TryGetText(out string text)
    {
        // Asynchronous requests let us bound an unresponsive clipboard owner.
        // GTK always calls the callback, even when no text is available. Its
        // GCHandle remains alive after a timeout until that callback arrives.
        var request = pendingRead;
        if (request == null)
        {
            pendingRead = request = new();
            var handle = GCHandle.Alloc(request);
            gtk_clipboard_request_text(clipboard, textReceived, GCHandle.ToIntPtr(handle));
        }
        var timeout = Stopwatch.StartNew();
        while (!request.Completed && timeout.ElapsedMilliseconds < 1500)
        {
            Pump();
            if (!request.Completed) Thread.Sleep(1);
        }
        if (request.Completed) pendingRead = null;
        text = request.Text ?? "";
        return request.Completed && request.Text != null;
    }

    internal async Task<string?> ReadTextAsync(CancellationToken token)
    {
        var request = pendingRead;
        if (request == null)
        {
            pendingRead = request = new();
            var handle = GCHandle.Alloc(request);
            gtk_clipboard_request_text(clipboard,textReceived,GCHandle.ToIntPtr(handle));
        }
        try { await request.Ready.Task.WaitAsync(TimeSpan.FromMilliseconds(1500),token); }
        catch (TimeoutException) { return null; }
        finally { if (request.Completed && pendingRead == request) pendingRead = null; }
        return request.Text;
    }

    /// <summary>Processes pending GTK clipboard events</summary>
    public static void Pump()
    {
        for (var count = 0; count < 32 && g_main_context_iteration(0, 0) != 0; count++) { }
    }

    private static void OnTextReceived(nint clipboard, nint text, nint userData)
    {
        var handle = GCHandle.FromIntPtr(userData);
        try
        {
            var request = (ReadRequest)handle.Target!;
            request.Text = text == 0 ? null : Marshal.PtrToStringUTF8(text);
            request.Completed = true;
            request.Ready.TrySetResult();
        }
        finally { handle.Free(); }
    }

    private sealed class ReadRequest
    {
        internal readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Whether the clipboard callback has finished</summary>
        public bool Completed;
        /// <summary>Received clipboard text, or null if unavailable</summary>
        public string? Text;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void TextReceivedCallback(nint clipboard, nint text, nint userData);
    [LibraryImport("libgtk-3.so.0")] private static partial int gtk_init_check(nint argc, nint argv);
    [LibraryImport("libgtk-3.so.0")] private static partial nint gtk_clipboard_get(nint selection);
    [LibraryImport("libgtk-3.so.0")] private static partial void gtk_clipboard_set_text(nint clipboard, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, int length);
    [LibraryImport("libgtk-3.so.0")] private static partial void gtk_clipboard_request_text(nint clipboard, TextReceivedCallback callback, nint userData);
    [LibraryImport("libgdk-3.so.0")] private static partial nint gdk_atom_intern([MarshalAs(UnmanagedType.LPUTF8Str)] string name, int onlyIfExists);
    [LibraryImport("libgdk-3.so.0")] private static partial void gdk_set_allowed_backends([MarshalAs(UnmanagedType.LPUTF8Str)] string backends);
    [LibraryImport("libgdk-3.so.0")] private static partial nint gdk_selection_owner_get(nint selection);
    [LibraryImport("libglib-2.0.so.0")] private static partial int g_main_context_iteration(nint context, int mayBlock);
}
