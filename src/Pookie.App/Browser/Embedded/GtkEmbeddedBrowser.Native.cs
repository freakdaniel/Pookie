using System.Runtime.InteropServices;

namespace Pookie.App.Browser;

internal sealed partial class GtkEmbeddedBrowser
{
    private static void DisableMediaCapture(nint settings)
    {
        // Device enumeration can ask the desktop camera portal before the
        // permission-request handler can deny capture. Disable the web APIs
        // before navigation, including background workers and related popups.
        // Playback and the app's native voice recorder use separate APIs.
        Native.webkit_settings_set_enable_webrtc(settings, 0);
        Native.webkit_settings_set_enable_media_stream(settings, 0);
    }

    private static string TakeString(nint value)
    {
        try { return Marshal.PtrToStringUTF8(value) ?? ""; }
        finally { Native.g_free(value); }
    }
    private static void Connect<T>(nint instance, string signal, T callback) where T : Delegate =>
        Native.g_signal_connect_data(instance, signal, Marshal.GetFunctionPointerForDelegate(callback), 0, 0, 0);

    private static partial class Native
    {
        private const string Gtk = "libgtk-3.so.0", WebKit = "libwebkit2gtk-4.1.so.0", GObject = "libgobject-2.0.so.0", Jsc = "libjavascriptcoregtk-4.1.so.0";
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void MessageCallback(nint manager, nint result, nint data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int DeleteCallback(nint window, nint evt, nint data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void NotifyCallback(nint view, nint spec, nint data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate nint CreateCallback(nint view, nint action, nint data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void CloseCallback(nint view, nint data);
        /// <summary>Attempts to initialize GTK for the current display.</summary>
        [LibraryImport(Gtk)] public static partial int gtk_init_check(nint argc, nint argv);
        /// <summary>Creates a GTK container with the given orientation and spacing.</summary>
        [LibraryImport(Gtk)] public static partial nint gtk_box_new(int orientation, int spacing);
        /// <summary>Adds a child at the leading end of a GTK box.</summary>
        [LibraryImport(Gtk)] public static partial void gtk_box_pack_start(nint box, nint child, int expand, int fill, uint padding);
        /// <summary>Attaches a child to its native container.</summary>
        [LibraryImport(Gtk)] public static partial void gtk_container_add(nint container, nint child);
        /// <summary>Shows the widget and its descendants.</summary>
        [LibraryImport(Gtk)] public static partial void gtk_widget_show_all(nint widget);
        /// <summary>Hides a widget without destroying it.</summary>
        [LibraryImport(Gtk)] public static partial void gtk_widget_hide(nint widget);
        /// <summary>Creates the native resources needed by the widget.</summary>
        [LibraryImport(Gtk)] public static partial void gtk_widget_realize(nint widget);
        /// <summary>Destroys the widget and disconnects it from its parent.</summary>
        [LibraryImport(Gtk)] public static partial void gtk_widget_destroy(nint widget);
        /// <summary>Releases one reference to a GLib object.</summary>
        [LibraryImport(GObject)] public static partial void g_object_unref(nint obj);
        /// <summary>Attaches a native callback and its data to a named signal.</summary>
        [LibraryImport(GObject)] public static partial ulong g_signal_connect_data(nint instance, [MarshalAs(UnmanagedType.LPUTF8Str)] string signal, nint callback, nint data, nint destroy, int flags);
        /// <summary>Releases a buffer allocated by GLib.</summary>
        [LibraryImport("libglib-2.0.so.0")] public static partial void g_free(nint value);
        /// <summary>Creates the storage manager for a website profile.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_website_data_manager_new(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string firstProperty, [MarshalAs(UnmanagedType.LPUTF8Str)] string dataPath,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string secondProperty, [MarshalAs(UnmanagedType.LPUTF8Str)] string cachePath, nint end);
        /// <summary>Creates a WebKit context backed by the supplied storage manager.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_web_context_new_with_website_data_manager(nint manager);
        /// <summary>Borrows the cookie manager belonging to this website profile.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_website_data_manager_get_cookie_manager(nint manager);
        /// <summary>Configures the cookie database location and format.</summary>
        [LibraryImport(WebKit)] public static partial void webkit_cookie_manager_set_persistent_storage(nint manager, [MarshalAs(UnmanagedType.LPUTF8Str)] string filename, int storage);
        /// <summary>Creates a view using the specified WebKit context.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_web_view_new_with_context(nint context);
        /// <summary>Creates a related view for a website popup.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_web_view_new_with_related_view(nint view);
        /// <summary>Borrows the view's active WebKit settings.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_web_view_get_settings(nint view);
        /// <summary>Controls the media stream feature for this view.</summary>
        [LibraryImport(WebKit)] public static partial void webkit_settings_set_enable_media_stream(nint settings, int enabled);
        /// <summary>Controls WebRTC availability for this view.</summary>
        [LibraryImport(WebKit)] public static partial void webkit_settings_set_enable_webrtc(nint settings, int enabled);
        /// <summary>Sets the user agent advertised to the website.</summary>
        [LibraryImport(WebKit)] public static partial void webkit_settings_set_user_agent(nint settings, [MarshalAs(UnmanagedType.LPUTF8Str)] string? userAgent);
        /// <summary>Borrows the view's script and message manager.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_web_view_get_user_content_manager(nint view);
        /// <summary>Borrows the current document address.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_web_view_get_uri(nint view);
        /// <summary>Starts navigating the view to the supplied address.</summary>
        [LibraryImport(WebKit)] public static partial void webkit_web_view_load_uri(nint view, [MarshalAs(UnmanagedType.LPUTF8Str)] string uri);
        /// <summary>Schedules JavaScript evaluation in the current document.</summary>
        [LibraryImport(WebKit)] public static partial void webkit_web_view_run_javascript(nint view, [MarshalAs(UnmanagedType.LPUTF8Str)] string script, nint cancellable, nint callback, nint data);
        /// <summary>Registers a named channel for page messages.</summary>
        [LibraryImport(WebKit)] public static partial int webkit_user_content_manager_register_script_message_handler(nint manager, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        /// <summary>Creates an injected script with the given frame and timing restrictions.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_user_script_new([MarshalAs(UnmanagedType.LPUTF8Str)] string source, int frames, int injectionTime, nint allowList, nint denyList);
        /// <summary>Adds a script to future documents managed by this view.</summary>
        [LibraryImport(WebKit)] public static partial void webkit_user_content_manager_add_script(nint manager, nint script);
        /// <summary>Releases the caller's reference to the injected script.</summary>
        [LibraryImport(WebKit)] public static partial void webkit_user_script_unref(nint script);
        /// <summary>Borrows the JavaScriptCore value carried by a script result.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_javascript_result_get_js_value(nint result);
        /// <summary>Checks whether a JavaScriptCore value is a string.</summary>
        [LibraryImport(Jsc)] public static partial int jsc_value_is_string(nint value);
        /// <summary>Converts the value to an allocated UTF-8 string.</summary>
        [LibraryImport(Jsc)] public static partial nint jsc_value_to_string(nint value);
        /// <summary>Selects the rendering acceleration policy for a WebKit view.</summary>
        [LibraryImport(WebKit)] public static partial void webkit_settings_set_hardware_acceleration_policy(nint settings, int policy);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int PolicyCallback(nint view, nint decision, int kind, nint data);
        /// <summary>Borrows the navigation action associated with a policy decision.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_navigation_policy_decision_get_navigation_action(nint decision);
        /// <summary>Borrows the request associated with a navigation action.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_navigation_action_get_request(nint action);
        /// <summary>Gets the request's borrowed UTF-8 address.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_uri_request_get_uri(nint request);
        /// <summary>Rejects the pending navigation or response.</summary>
        [LibraryImport(WebKit)] public static partial void webkit_policy_decision_ignore(nint decision);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void LoadCallback(nint view, int stage, nint data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void SnapshotCallback(nint view, nint operation, nint data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int PngWriteCallback(nint data, nint bytes, uint length);
        /// <summary>Starts an asynchronous capture of the WebKit surface.</summary>
        [LibraryImport(WebKit)] public static partial void webkit_web_view_get_snapshot(nint view, int region, int options, nint cancel, SnapshotCallback callback, nint data);
        /// <summary>Retrieves the captured Cairo surface or an error from the pending snapshot.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_web_view_get_snapshot_finish(nint view, nint operation, out nint error);
        /// <summary>Releases a GLib error returned by a native operation.</summary>
        [LibraryImport("libglib-2.0.so.0")] public static partial void g_error_free(nint error);
        /// <summary>Encodes a surface as PNG through the supplied output callback.</summary>
        [LibraryImport("libcairo.so.2")] public static partial int cairo_surface_write_to_png_stream(nint surface, PngWriteCallback callback, nint data);
        /// <summary>Releases a reference to a Cairo surface.</summary>
        [LibraryImport("libcairo.so.2")] public static partial void cairo_surface_destroy(nint surface);
        /// <summary>Limits display backends before GTK initialization.</summary>
        [LibraryImport("libgdk-3.so.0")] public static partial void gdk_set_allowed_backends([MarshalAs(UnmanagedType.LPUTF8Str)] string backends);
        /// <summary>Creates a GTK child embedded in an X11 socket.</summary>
        [LibraryImport(Gtk)] public static partial nint gtk_plug_new(nint socket);
        /// <summary>Sets minimum widget dimensions in logical pixels.</summary>
        [LibraryImport(Gtk)] public static partial void gtk_widget_set_size_request(nint widget, int width, int height);
        /// <summary>Requests keyboard focus for the widget.</summary>
        [LibraryImport(Gtk)] public static partial void gtk_widget_grab_focus(nint widget);
        /// <summary>Gets the integer scale from logical to device pixels.</summary>
        [LibraryImport(Gtk)] public static partial int gtk_widget_get_scale_factor(nint widget);
        /// <summary>Borrows the native window of a realized widget.</summary>
        [LibraryImport(Gtk)] public static partial nint gtk_widget_get_window(nint widget);
        /// <summary>Requests new client dimensions for a GTK window.</summary>
        [LibraryImport(Gtk)] public static partial void gtk_window_resize(nint window, int width, int height);
        [StructLayout(LayoutKind.Sequential)] public struct Geometry
        {
            public int MinWidth, MinHeight, MaxWidth, MaxHeight, BaseWidth, BaseHeight, WidthIncrement, HeightIncrement;
            public double MinAspect, MaxAspect;
            public int Gravity;
        }
        /// <summary>Applies window manager constraints to the native window.</summary>
        [LibraryImport(Gtk)] public static partial void gtk_window_set_geometry_hints(nint window, nint widget, ref Geometry geometry, int mask);
        /// <summary>Borrows the GDK display owning this window.</summary>
        [LibraryImport("libgdk-3.so.0")] public static partial nint gdk_window_get_display(nint window);
        /// <summary>Borrows the underlying Xlib display handle.</summary>
        [LibraryImport("libgdk-3.so.0")] public static partial nint gdk_x11_display_get_xdisplay(nint display);
        /// <summary>Returns the X11 identifier for a GDK window.</summary>
        [LibraryImport("libgdk-3.so.0")] public static partial nint gdk_x11_window_get_xid(nint window);
        /// <summary>Tests whether a main context has work ready to dispatch.</summary>
        [LibraryImport("libglib-2.0.so.0")] public static partial int g_main_context_pending(nint context);
        /// <summary>Dispatches one main-context iteration, optionally blocking.</summary>
        [LibraryImport("libglib-2.0.so.0")] public static partial int g_main_context_iteration(nint context, int mayBlock);
        /// <summary>Changes an X11 window's position and dimensions in pixels.</summary>
        [LibraryImport("libX11.so.6")] public static partial int XMoveResizeWindow(nint display, nint window, int x, int y, uint width, uint height);
        /// <summary>Sends queued X11 requests to the server.</summary>
        [LibraryImport("libX11.so.6")] public static partial int XFlush(nint display);
        /// <summary>Moves an X11 window relative to its parent.</summary>
        [LibraryImport("libX11.so.6")] public static partial int XMoveWindow(nint display, nint window, int x, int y);
        /// <summary>Temporarily suspends other clients during a coordinated X11 update.</summary>
        [LibraryImport("libX11.so.6")] public static partial int XGrabServer(nint display);
        /// <summary>Allows the X server to resume processing other clients.</summary>
        [LibraryImport("libX11.so.6")] public static partial int XUngrabServer(nint display);
        /// <summary>Returns the default screen number for the display.</summary>
        [LibraryImport("libX11.so.6")] public static partial int XDefaultScreen(nint display);
        /// <summary>Borrows the screen's default X11 visual.</summary>
        [LibraryImport("libX11.so.6")] public static partial nint XDefaultVisual(nint display, int screen);
        /// <summary>Creates an X11 image descriptor for caller-supplied pixel storage.</summary>
        [LibraryImport("libX11.so.6")] public static partial nint XCreateImage(nint display, nint visual, uint depth, int format, int offset, nint data, uint width, uint height, int pad, int stride);
        /// <summary>Allocates a graphics context compatible with the target drawable.</summary>
        [LibraryImport("libX11.so.6")] public static partial nint XCreateGC(nint display, nint window, nuint mask, nint values);
        /// <summary>Releases a graphics context on its owning display.</summary>
        [LibraryImport("libX11.so.6")] public static partial int XFreeGC(nint display, nint gc);
        /// <summary>Copies a rectangle of image pixels to the drawable.</summary>
        [LibraryImport("libX11.so.6")] public static partial int XPutImage(nint display, nint window, nint gc, nint image, int sourceX, int sourceY, int x, int y, uint width, uint height);
        /// <summary>Releases the image descriptor and its attached data.</summary>
        [LibraryImport("libX11.so.6")] public static partial int XDestroyImage(nint image);
        /// <summary>Queries drawable geometry and pixel depth.</summary>
        [LibraryImport("libX11.so.6")] public static partial int XGetGeometry(nint display, nint window, out nint root, out int x, out int y, out uint width, out uint height, out uint border, out uint depth);
        /// <summary>Allocates native storage compatible with the X11 image deallocator.</summary>
        [LibraryImport("libc")] public static partial nint malloc(nuint size);
        /// <summary>Releases native storage whose ownership was retained by the caller.</summary>
        [LibraryImport("libc")] public static partial void free(nint pointer);
        /// <summary>Maps the window above its siblings.</summary>
        [LibraryImport("libX11.so.6")] public static partial int XMapRaised(nint display, nint window);
        /// <summary>Removes the window from display without destroying it.</summary>
        [LibraryImport("libX11.so.6")] public static partial int XUnmapWindow(nint display, nint window);
        /// <summary>Routes keyboard input to the selected X11 window.</summary>
        [LibraryImport("libX11.so.6")] public static partial int XSetInputFocus(nint display, nint window, int revert, nint time);
        /// <summary>Refuses the pending website permission request.</summary>
        [LibraryImport(WebKit)] public static partial void webkit_permission_request_deny(nint request);
        /// <summary>Borrows the target frame name of a navigation decision.</summary>
        [LibraryImport(WebKit)] public static partial nint webkit_navigation_policy_decision_get_frame_name(nint decision);
    }
}
