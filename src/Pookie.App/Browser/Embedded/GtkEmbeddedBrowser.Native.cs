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
        /// <summary>Handles a message posted by a page script</summary>
        /// <param name="manager">WebKit manager associated with the operation</param>
        /// <param name="result">JavaScript result supplied by WebKit</param>
        /// <param name="data">User data passed to the callback</param>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void MessageCallback(nint manager, nint result, nint data);
        /// <summary>Handles a window close request</summary>
        /// <param name="window">Native window handle</param>
        /// <param name="evt">Window deletion event</param>
        /// <param name="data">User data passed to the callback</param>
        /// <returns>Nonzero to prevent the default close action</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int DeleteCallback(nint window, nint evt, nint data);
        /// <summary>Responds to a WebKit property change</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <param name="spec">Descriptor of the changed property</param>
        /// <param name="data">User data passed to the callback</param>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void NotifyCallback(nint view, nint spec, nint data);
        /// <summary>Supplies a view for a new browsing context</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <param name="action">Navigation action that triggered the request</param>
        /// <param name="data">User data passed to the callback</param>
        /// <returns>New view handle, or zero to decline</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate nint CreateCallback(nint view, nint action, nint data);
        /// <summary>Handles a request to close a browser view</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <param name="data">User data passed to the callback</param>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void CloseCallback(nint view, nint data);
        /// <summary>Attempts to initialize GTK for the current display</summary>
        /// <param name="argc">Pointer to the argument count, or null</param>
        /// <param name="argv">Pointer to the argument vector, or null</param>
        /// <returns>Nonzero if GTK initialized successfully</returns>
        [LibraryImport(Gtk)] public static partial int gtk_init_check(nint argc, nint argv);
        /// <summary>Creates a GTK container with the given orientation and spacing</summary>
        /// <param name="orientation">Direction in which children are laid out</param>
        /// <param name="spacing">Gap between adjacent children in pixels</param>
        /// <returns>Handle to the new box</returns>
        [LibraryImport(Gtk)] public static partial nint gtk_box_new(int orientation, int spacing);
        /// <summary>Adds a child at the leading end of a GTK box</summary>
        /// <param name="box">Box receiving the child</param>
        /// <param name="child">Widget to insert</param>
        /// <param name="expand">Whether to allocate extra space to the child</param>
        /// <param name="fill">Whether the child fills its allocated space</param>
        /// <param name="padding">Extra space on each side of the child</param>
        [LibraryImport(Gtk)] public static partial void gtk_box_pack_start(nint box, nint child, int expand, int fill, uint padding);
        /// <summary>Attaches a child to its native container</summary>
        /// <param name="container">Parent GTK container</param>
        /// <param name="child">Widget to insert</param>
        [LibraryImport(Gtk)] public static partial void gtk_container_add(nint container, nint child);
        /// <summary>Shows the widget and its descendants</summary>
        /// <param name="widget">Target GTK widget</param>
        [LibraryImport(Gtk)] public static partial void gtk_widget_show_all(nint widget);
        /// <summary>Hides a widget without destroying it</summary>
        /// <param name="widget">Target GTK widget</param>
        [LibraryImport(Gtk)] public static partial void gtk_widget_hide(nint widget);
        /// <summary>Creates the native resources needed by the widget</summary>
        /// <param name="widget">Target GTK widget</param>
        [LibraryImport(Gtk)] public static partial void gtk_widget_realize(nint widget);
        /// <summary>Destroys the widget and disconnects it from its parent</summary>
        /// <param name="widget">Target GTK widget</param>
        [LibraryImport(Gtk)] public static partial void gtk_widget_destroy(nint widget);
        /// <summary>Releases one reference to a GLib object</summary>
        /// <param name="obj">Object whose reference count is decremented</param>
        [LibraryImport(GObject)] public static partial void g_object_unref(nint obj);
        /// <summary>Attaches a native callback and its data to a named signal</summary>
        /// <param name="instance">Object emitting the signal</param>
        /// <param name="signal">Detailed signal name</param>
        /// <param name="callback">Native function to invoke</param>
        /// <param name="data">User data passed to the callback</param>
        /// <param name="destroy">Cleanup function for the callback data</param>
        /// <param name="flags">Signal connection options</param>
        /// <returns>Signal handler identifier used for disconnection</returns>
        [LibraryImport(GObject)] public static partial ulong g_signal_connect_data(nint instance, [MarshalAs(UnmanagedType.LPUTF8Str)] string signal, nint callback, nint data, nint destroy, int flags);
        /// <summary>Releases a buffer allocated by GLib</summary>
        /// <param name="value">GLib allocation to release</param>
        [LibraryImport("libglib-2.0.so.0")] public static partial void g_free(nint value);
        /// <summary>Creates the storage manager for a website profile</summary>
        /// <param name="firstProperty">Name of the data directory property</param>
        /// <param name="dataPath">Directory for persistent website data</param>
        /// <param name="secondProperty">Name of the cache directory property</param>
        /// <param name="cachePath">Directory for cached resources</param>
        /// <param name="end">Null terminator for the property list</param>
        /// <returns>Handle to the new website data manager</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_website_data_manager_new(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string firstProperty, [MarshalAs(UnmanagedType.LPUTF8Str)] string dataPath,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string secondProperty, [MarshalAs(UnmanagedType.LPUTF8Str)] string cachePath, nint end);
        /// <summary>Creates a WebKit context backed by the supplied storage manager</summary>
        /// <param name="manager">WebKit manager associated with the operation</param>
        /// <returns>Browsing context backed by the supplied manager</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_web_context_new_with_website_data_manager(nint manager);
        /// <summary>Borrows the cookie manager belonging to this website profile</summary>
        /// <param name="manager">WebKit manager associated with the operation</param>
        /// <returns>Borrowed cookie manager handle</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_website_data_manager_get_cookie_manager(nint manager);
        /// <summary>Configures the cookie database location and format</summary>
        /// <param name="manager">WebKit manager associated with the operation</param>
        /// <param name="filename">Path to the cookie store</param>
        /// <param name="storage">Cookie storage format</param>
        [LibraryImport(WebKit)] public static partial void webkit_cookie_manager_set_persistent_storage(nint manager, [MarshalAs(UnmanagedType.LPUTF8Str)] string filename, int storage);
        /// <summary>Creates a view using the specified WebKit context</summary>
        /// <param name="context">WebKit browsing context</param>
        /// <returns>New view bound to the context</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_web_view_new_with_context(nint context);
        /// <summary>Creates a related view for a website popup</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <returns>New view sharing the related browsing context</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_web_view_new_with_related_view(nint view);
        /// <summary>Borrows the view's active WebKit settings</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <returns>Borrowed settings handle</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_web_view_get_settings(nint view);
        /// <summary>Controls the media stream feature for this view</summary>
        /// <param name="settings">Settings object to modify</param>
        /// <param name="enabled">Nonzero to enable the feature</param>
        [LibraryImport(WebKit)] public static partial void webkit_settings_set_enable_media_stream(nint settings, int enabled);
        /// <summary>Controls WebRTC availability for this view</summary>
        /// <param name="settings">Settings object to modify</param>
        /// <param name="enabled">Nonzero to enable the feature</param>
        [LibraryImport(WebKit)] public static partial void webkit_settings_set_enable_webrtc(nint settings, int enabled);
        /// <summary>Sets the user agent advertised to the website</summary>
        /// <param name="settings">Settings object to modify</param>
        /// <param name="userAgent">HTTP user agent string</param>
        [LibraryImport(WebKit)] public static partial void webkit_settings_set_user_agent(nint settings, [MarshalAs(UnmanagedType.LPUTF8Str)] string? userAgent);
        /// <summary>Borrows the view's script and message manager</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <returns>Borrowed content manager handle</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_web_view_get_user_content_manager(nint view);
        /// <summary>Borrows the current document address</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <returns>Borrowed URI string, or zero before navigation</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_web_view_get_uri(nint view);
        /// <summary>Starts navigating the view to the supplied address</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <param name="uri">Absolute navigation address</param>
        [LibraryImport(WebKit)] public static partial void webkit_web_view_load_uri(nint view, [MarshalAs(UnmanagedType.LPUTF8Str)] string uri);
        /// <summary>Schedules JavaScript evaluation in the current document</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <param name="script">Script to install or execute</param>
        /// <param name="cancellable">Optional cancellation handle</param>
        /// <param name="callback">Native function to invoke</param>
        /// <param name="data">User data passed to the callback</param>
        [LibraryImport(WebKit)] public static partial void webkit_web_view_run_javascript(nint view, [MarshalAs(UnmanagedType.LPUTF8Str)] string script, nint cancellable, nint callback, nint data);
        /// <summary>Registers a named channel for page messages</summary>
        /// <param name="manager">WebKit manager associated with the operation</param>
        /// <param name="name">Message channel exposed to the page</param>
        /// <returns>Nonzero if the channel was registered</returns>
        [LibraryImport(WebKit)] public static partial int webkit_user_content_manager_register_script_message_handler(nint manager, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        /// <summary>Creates an injected script with the given frame and timing restrictions</summary>
        /// <param name="source">JavaScript source text</param>
        /// <param name="frames">Frames into which the script is injected</param>
        /// <param name="injectionTime">Stage of document loading at which to run</param>
        /// <param name="allowList">Allowed URL patterns, or null</param>
        /// <param name="denyList">Excluded URL patterns, or null</param>
        /// <returns>Script handle to release after installation</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_user_script_new([MarshalAs(UnmanagedType.LPUTF8Str)] string source, int frames, int injectionTime, nint allowList, nint denyList);
        /// <summary>Adds a script to future documents managed by this view</summary>
        /// <param name="manager">WebKit manager associated with the operation</param>
        /// <param name="script">Script to install or execute</param>
        [LibraryImport(WebKit)] public static partial void webkit_user_content_manager_add_script(nint manager, nint script);
        /// <summary>Releases the caller's reference to the injected script</summary>
        /// <param name="script">Script to install or execute</param>
        [LibraryImport(WebKit)] public static partial void webkit_user_script_unref(nint script);
        /// <summary>Borrows the JavaScriptCore value carried by a script result</summary>
        /// <param name="result">JavaScript result supplied by WebKit</param>
        /// <returns>Borrowed JavaScript value handle</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_javascript_result_get_js_value(nint result);
        /// <summary>Checks whether a JavaScriptCore value is a string</summary>
        /// <param name="value">Native value to inspect</param>
        /// <returns>Nonzero for a JavaScript string</returns>
        [LibraryImport(Jsc)] public static partial int jsc_value_is_string(nint value);
        /// <summary>Converts the value to an allocated UTF-8 string</summary>
        /// <param name="value">Native value to inspect</param>
        /// <returns>UTF-8 string to release with g_free</returns>
        [LibraryImport(Jsc)] public static partial nint jsc_value_to_string(nint value);
        /// <summary>Selects the rendering acceleration policy for a WebKit view</summary>
        /// <param name="settings">Settings object to modify</param>
        /// <param name="policy">Hardware acceleration policy</param>
        [LibraryImport(WebKit)] public static partial void webkit_settings_set_hardware_acceleration_policy(nint settings, int policy);
        /// <summary>Handles a WebKit navigation policy decision</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <param name="decision">Pending navigation policy decision</param>
        /// <param name="kind">Type of policy decision</param>
        /// <param name="data">User data passed to the callback</param>
        /// <returns>Nonzero if the decision was handled</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int PolicyCallback(nint view, nint decision, int kind, nint data);
        /// <summary>Borrows the navigation action associated with a policy decision</summary>
        /// <param name="decision">Pending navigation policy decision</param>
        /// <returns>Borrowed navigation action handle</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_navigation_policy_decision_get_navigation_action(nint decision);
        /// <summary>Borrows the request associated with a navigation action</summary>
        /// <param name="action">Navigation action that triggered the request</param>
        /// <returns>Borrowed URI request handle</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_navigation_action_get_request(nint action);
        /// <summary>Gets the request's borrowed UTF-8 address</summary>
        /// <param name="request">Native WebKit request</param>
        /// <returns>Borrowed address string</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_uri_request_get_uri(nint request);
        /// <summary>Rejects the pending navigation or response</summary>
        /// <param name="decision">Pending navigation policy decision</param>
        [LibraryImport(WebKit)] public static partial void webkit_policy_decision_ignore(nint decision);
        /// <summary>Observes a page load transition</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <param name="stage">Current load event</param>
        /// <param name="data">User data passed to the callback</param>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void LoadCallback(nint view, int stage, nint data);
        /// <summary>Completes an asynchronous view capture</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <param name="operation">Asynchronous snapshot result</param>
        /// <param name="data">User data passed to the callback</param>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void SnapshotCallback(nint view, nint operation, nint data);
        /// <summary>Receives a chunk of PNG output from Cairo</summary>
        /// <param name="data">User data passed to the callback</param>
        /// <param name="bytes">Address of the encoded PNG chunk</param>
        /// <param name="length">Chunk length in bytes</param>
        /// <returns>Cairo status code for the write</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int PngWriteCallback(nint data, nint bytes, uint length);
        /// <summary>Starts an asynchronous capture of the WebKit surface</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <param name="region">Portion of the view to capture</param>
        /// <param name="options">Snapshot rendering options</param>
        /// <param name="cancel">Optional cancellation handle</param>
        /// <param name="callback">Native function to invoke</param>
        /// <param name="data">User data passed to the callback</param>
        [LibraryImport(WebKit)] public static partial void webkit_web_view_get_snapshot(nint view, int region, int options, nint cancel, SnapshotCallback callback, nint data);
        /// <summary>Retrieves the captured Cairo surface or an error from the pending snapshot</summary>
        /// <param name="view">WebKit view receiving the operation</param>
        /// <param name="operation">Asynchronous snapshot result</param>
        /// <param name="error">Native error pointer</param>
        /// <returns>Cairo surface to release after use, or zero on failure</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_web_view_get_snapshot_finish(nint view, nint operation, out nint error);
        /// <summary>Releases a GLib error returned by a native operation</summary>
        /// <param name="error">Native error pointer</param>
        [LibraryImport("libglib-2.0.so.0")] public static partial void g_error_free(nint error);
        /// <summary>Encodes a surface as PNG through the supplied output callback</summary>
        /// <param name="surface">Cairo surface handle</param>
        /// <param name="callback">Native function to invoke</param>
        /// <param name="data">User data passed to the callback</param>
        /// <returns>Cairo status code for the encoding operation</returns>
        [LibraryImport("libcairo.so.2")] public static partial int cairo_surface_write_to_png_stream(nint surface, PngWriteCallback callback, nint data);
        /// <summary>Releases a reference to a Cairo surface</summary>
        /// <param name="surface">Cairo surface handle</param>
        [LibraryImport("libcairo.so.2")] public static partial void cairo_surface_destroy(nint surface);
        /// <summary>Limits display backends before GTK initialization</summary>
        /// <param name="backends">Comma-separated backend names in preference order</param>
        [LibraryImport("libgdk-3.so.0")] public static partial void gdk_set_allowed_backends([MarshalAs(UnmanagedType.LPUTF8Str)] string backends);
        /// <summary>Creates a GTK child embedded in an X11 socket</summary>
        /// <param name="socket">X11 socket identifier</param>
        /// <returns>Widget handle for the embedded window</returns>
        [LibraryImport(Gtk)] public static partial nint gtk_plug_new(nint socket);
        /// <summary>Sets minimum widget dimensions in logical pixels</summary>
        /// <param name="widget">Target GTK widget</param>
        /// <param name="width">Width in pixels</param>
        /// <param name="height">Height in pixels</param>
        [LibraryImport(Gtk)] public static partial void gtk_widget_set_size_request(nint widget, int width, int height);
        /// <summary>Requests keyboard focus for the widget</summary>
        /// <param name="widget">Target GTK widget</param>
        [LibraryImport(Gtk)] public static partial void gtk_widget_grab_focus(nint widget);
        /// <summary>Gets the integer scale from logical to device pixels</summary>
        /// <param name="widget">Target GTK widget</param>
        /// <returns>Device pixels per logical pixel</returns>
        [LibraryImport(Gtk)] public static partial int gtk_widget_get_scale_factor(nint widget);
        /// <summary>Borrows the native window of a realized widget</summary>
        /// <param name="widget">Target GTK widget</param>
        /// <returns>Associated GDK window, or zero before realization</returns>
        [LibraryImport(Gtk)] public static partial nint gtk_widget_get_window(nint widget);
        /// <summary>Requests new client dimensions for a GTK window</summary>
        /// <param name="window">Native window handle</param>
        /// <param name="width">Width in pixels</param>
        /// <param name="height">Height in pixels</param>
        [LibraryImport(Gtk)] public static partial void gtk_window_resize(nint window, int width, int height);
        /// <summary>Window size constraints used by GTK</summary>
        [StructLayout(LayoutKind.Sequential)] public struct Geometry
        {
            /// <summary>Minimum, maximum and base dimensions followed by resize increments</summary>
            public int MinWidth, MinHeight, MaxWidth, MaxHeight, BaseWidth, BaseHeight, WidthIncrement, HeightIncrement;
            /// <summary>Lower and upper bounds on the window aspect ratio</summary>
            public double MinAspect, MaxAspect;
            /// <summary>Anchor point used when resizing the window</summary>
            public int Gravity;
        }
        /// <summary>Applies window manager constraints to the native window</summary>
        /// <param name="window">Native window handle</param>
        /// <param name="widget">Target GTK widget</param>
        /// <param name="geometry">Window size constraints</param>
        /// <param name="mask">Bit mask selecting the supplied fields</param>
        [LibraryImport(Gtk)] public static partial void gtk_window_set_geometry_hints(nint window, nint widget, ref Geometry geometry, int mask);
        /// <summary>Borrows the GDK display owning this window</summary>
        /// <param name="window">Native window handle</param>
        /// <returns>Display hosting the window</returns>
        [LibraryImport("libgdk-3.so.0")] public static partial nint gdk_window_get_display(nint window);
        /// <summary>Borrows the underlying Xlib display handle</summary>
        /// <param name="display">Native display connection</param>
        /// <returns>Underlying Xlib display handle</returns>
        [LibraryImport("libgdk-3.so.0")] public static partial nint gdk_x11_display_get_xdisplay(nint display);
        /// <summary>Returns the X11 identifier for a GDK window</summary>
        /// <param name="window">Native window handle</param>
        /// <returns>X11 window identifier</returns>
        [LibraryImport("libgdk-3.so.0")] public static partial nint gdk_x11_window_get_xid(nint window);
        /// <summary>Tests whether a main context has work ready to dispatch</summary>
        /// <param name="context">GLib main context, or null for the default</param>
        /// <returns>Nonzero if an event is ready to dispatch</returns>
        [LibraryImport("libglib-2.0.so.0")] public static partial int g_main_context_pending(nint context);
        /// <summary>Dispatches one main-context iteration, optionally blocking</summary>
        /// <param name="context">GLib main context, or null for the default</param>
        /// <param name="mayBlock">Whether to wait for an event when none is pending</param>
        /// <returns>Nonzero if an event was dispatched</returns>
        [LibraryImport("libglib-2.0.so.0")] public static partial int g_main_context_iteration(nint context, int mayBlock);
        /// <summary>Changes an X11 window's position and dimensions in pixels</summary>
        /// <param name="display">Native display connection</param>
        /// <param name="window">Native window handle</param>
        /// <param name="x">Horizontal window coordinate</param>
        /// <param name="y">Vertical window coordinate</param>
        /// <param name="width">Width in pixels</param>
        /// <param name="height">Height in pixels</param>
        /// <returns>Xlib status code</returns>
        [LibraryImport("libX11.so.6")] public static partial int XMoveResizeWindow(nint display, nint window, int x, int y, uint width, uint height);
        /// <summary>Sends queued X11 requests to the server</summary>
        /// <param name="display">Native display connection</param>
        /// <returns>Xlib status code</returns>
        [LibraryImport("libX11.so.6")] public static partial int XFlush(nint display);
        /// <summary>Moves an X11 window relative to its parent</summary>
        /// <param name="display">Native display connection</param>
        /// <param name="window">Native window handle</param>
        /// <param name="x">Horizontal window coordinate</param>
        /// <param name="y">Vertical window coordinate</param>
        /// <returns>Xlib status code</returns>
        [LibraryImport("libX11.so.6")] public static partial int XMoveWindow(nint display, nint window, int x, int y);
        /// <summary>Temporarily suspends other clients during a coordinated X11 update</summary>
        /// <param name="display">Native display connection</param>
        /// <returns>Xlib status code</returns>
        [LibraryImport("libX11.so.6")] public static partial int XGrabServer(nint display);
        /// <summary>Allows the X server to resume processing other clients</summary>
        /// <param name="display">Native display connection</param>
        /// <returns>Xlib status code</returns>
        [LibraryImport("libX11.so.6")] public static partial int XUngrabServer(nint display);
        /// <summary>Returns the default screen number for the display</summary>
        /// <param name="display">Native display connection</param>
        /// <returns>Default screen index</returns>
        [LibraryImport("libX11.so.6")] public static partial int XDefaultScreen(nint display);
        /// <summary>Borrows the screen's default X11 visual</summary>
        /// <param name="display">Native display connection</param>
        /// <param name="screen">X11 screen number</param>
        /// <returns>Default visual for the selected screen</returns>
        [LibraryImport("libX11.so.6")] public static partial nint XDefaultVisual(nint display, int screen);
        /// <summary>Creates an X11 image descriptor for caller-supplied pixel storage</summary>
        /// <param name="display">Native display connection</param>
        /// <param name="visual">Visual describing the pixel format</param>
        /// <param name="depth">Number of significant bits per pixel</param>
        /// <param name="format">X image storage format</param>
        /// <param name="offset">Horizontal offset in pixels</param>
        /// <param name="data">Address of the pixel storage</param>
        /// <param name="width">Width in pixels</param>
        /// <param name="height">Height in pixels</param>
        /// <param name="pad">Scanline alignment in bits</param>
        /// <param name="stride">Bytes per scanline</param>
        /// <returns>Native image descriptor, or zero on failure</returns>
        [LibraryImport("libX11.so.6")] public static partial nint XCreateImage(nint display, nint visual, uint depth, int format, int offset, nint data, uint width, uint height, int pad, int stride);
        /// <summary>Allocates a graphics context compatible with the target drawable</summary>
        /// <param name="display">Native display connection</param>
        /// <param name="window">Native window handle</param>
        /// <param name="mask">Bit mask selecting the supplied fields</param>
        /// <param name="values">Initial graphics context settings</param>
        /// <returns>New graphics context handle</returns>
        [LibraryImport("libX11.so.6")] public static partial nint XCreateGC(nint display, nint window, nuint mask, nint values);
        /// <summary>Releases a graphics context on its owning display</summary>
        /// <param name="display">Native display connection</param>
        /// <param name="gc">X11 graphics context</param>
        /// <returns>Xlib status code</returns>
        [LibraryImport("libX11.so.6")] public static partial int XFreeGC(nint display, nint gc);
        /// <summary>Copies a rectangle of image pixels to the drawable</summary>
        /// <param name="display">Native display connection</param>
        /// <param name="window">Native window handle</param>
        /// <param name="gc">X11 graphics context</param>
        /// <param name="image">X11 image handle</param>
        /// <param name="sourceX">Left edge of the source rectangle</param>
        /// <param name="sourceY">Top edge of the source rectangle</param>
        /// <param name="x">Horizontal window coordinate</param>
        /// <param name="y">Vertical window coordinate</param>
        /// <param name="width">Width in pixels</param>
        /// <param name="height">Height in pixels</param>
        /// <returns>Xlib status code</returns>
        [LibraryImport("libX11.so.6")] public static partial int XPutImage(nint display, nint window, nint gc, nint image, int sourceX, int sourceY, int x, int y, uint width, uint height);
        /// <summary>Releases the image descriptor and its attached data</summary>
        /// <param name="image">X11 image handle</param>
        /// <returns>Xlib status code</returns>
        [LibraryImport("libX11.so.6")] public static partial int XDestroyImage(nint image);
        /// <summary>Queries drawable geometry and pixel depth</summary>
        /// <param name="display">Native display connection</param>
        /// <param name="window">Native window handle</param>
        /// <param name="root">Receives the root window identifier</param>
        /// <param name="x">Horizontal window coordinate</param>
        /// <param name="y">Vertical window coordinate</param>
        /// <param name="width">Width in pixels</param>
        /// <param name="height">Height in pixels</param>
        /// <param name="border">Receives the border width in pixels</param>
        /// <param name="depth">Number of significant bits per pixel</param>
        /// <returns>Nonzero if the geometry was retrieved</returns>
        [LibraryImport("libX11.so.6")] public static partial int XGetGeometry(nint display, nint window, out nint root, out int x, out int y, out uint width, out uint height, out uint border, out uint depth);
        /// <summary>Allocates native storage compatible with the X11 image deallocator</summary>
        /// <param name="size">Allocation size in bytes</param>
        /// <returns>Address of the allocation, or zero on failure</returns>
        [LibraryImport("libc")] public static partial nint malloc(nuint size);
        /// <summary>Releases native storage whose ownership was retained by the caller</summary>
        /// <param name="pointer">Native allocation to release</param>
        [LibraryImport("libc")] public static partial void free(nint pointer);
        /// <summary>Maps the window above its siblings</summary>
        /// <param name="display">Native display connection</param>
        /// <param name="window">Native window handle</param>
        /// <returns>Xlib status code</returns>
        [LibraryImport("libX11.so.6")] public static partial int XMapRaised(nint display, nint window);
        /// <summary>Removes the window from display without destroying it</summary>
        /// <param name="display">Native display connection</param>
        /// <param name="window">Native window handle</param>
        /// <returns>Xlib status code</returns>
        [LibraryImport("libX11.so.6")] public static partial int XUnmapWindow(nint display, nint window);
        /// <summary>Routes keyboard input to the selected X11 window</summary>
        /// <param name="display">Native display connection</param>
        /// <param name="window">Native window handle</param>
        /// <param name="revert">Focus fallback when the target becomes unavailable</param>
        /// <param name="time">X server timestamp for the focus change</param>
        /// <returns>Xlib status code</returns>
        [LibraryImport("libX11.so.6")] public static partial int XSetInputFocus(nint display, nint window, int revert, nint time);
        /// <summary>Refuses the pending website permission request</summary>
        /// <param name="request">Native WebKit request</param>
        [LibraryImport(WebKit)] public static partial void webkit_permission_request_deny(nint request);
        /// <summary>Borrows the target frame name of a navigation decision</summary>
        /// <param name="decision">Pending navigation policy decision</param>
        /// <returns>Target frame name, or zero when unspecified</returns>
        [LibraryImport(WebKit)] public static partial nint webkit_navigation_policy_decision_get_frame_name(nint decision);
    }
}
