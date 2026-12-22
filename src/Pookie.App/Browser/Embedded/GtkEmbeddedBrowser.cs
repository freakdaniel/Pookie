using Pookie.Localization;
using System.Runtime.InteropServices;
using Aprillz.MewUI;

namespace Pookie.App.Browser;

internal sealed partial class WebKitLoginWindow
{
    // MewUI's Linux backend is X11 (including XWayland). A GtkPlug embeds a
    // WebKit widget into that window. GLib is pumped by the existing UI dispatcher.
    internal sealed class EmbeddedBrowser : IEmbeddedBrowser
    {
        private readonly EmbeddedBrowserEvents events;
        private readonly DispatcherTimer pump = new(TimeSpan.FromMilliseconds(10));
        private readonly Native.MessageCallback message;
        private readonly Native.NotifyCallback source;
        private readonly Native.PolicyCallback policy;
        private readonly Native.CreateCallback create;
        private readonly Native.CloseCallback close;
        private readonly Native.DeleteCallback focus, permission;
        private readonly Native.LoadCallback loaded;
        private readonly List<nint> pages = [];
        private readonly HashSet<nint> managers = [];
        private nint plug, container, xid, display, parentWindow;
        private string script = "";
        private WebKitContentFilter? filter;
        private int width = 1, height = 1;
        private bool disposed;

        internal EmbeddedBrowser(EmbeddedBrowserEvents events)
        {
            this.events = events;
            message = Message; source = Source; policy = Policy; create = CreatePopup; close = ClosePopup;
            focus = (view, _, _) =>
            {
                if (!disposed && xid != 0) { _ = Native.XSetInputFocus(display, xid, 1, 0); Native.gtk_widget_grab_focus(view); }
                return 0;
            };
            permission = (_, request, _) => { Native.webkit_permission_request_deny(request); return 1; };
            loaded = (_, stage, _) => { if (!disposed && stage == 3) events.Ready(); };
            pump.Tick += Pump;
        }

        /// <inheritdoc/>
        public Task InitializeAsync(nint parent, string profile, string script, bool isolated)
        {
            parentWindow = parent;
            this.script = script;
            Native.gdk_set_allowed_backends("x11");
            if (Native.gtk_init_check(0, 0) == 0) throw new InvalidOperationException(UiText.Get("browser.linux.webKitRequirements"));
            filter = new WebKitContentFilter(profile);
            var data = Path.Combine(profile, "Data"); var cache = Path.Combine(profile, "Cache");
            Storage.AppDataPaths.CreatePrivateDirectory(data); Storage.AppDataPaths.CreatePrivateDirectory(cache);
            var manager = Native.webkit_website_data_manager_new("base-data-directory", data, "base-cache-directory", cache, 0);
            var cookies = Native.webkit_website_data_manager_get_cookie_manager(manager);
            Native.webkit_cookie_manager_set_persistent_storage(cookies, Path.Combine(data, "cookies.sqlite"), 1);
            var context = Native.webkit_web_context_new_with_website_data_manager(manager);
            Native.g_object_unref(manager);
            var view = Native.webkit_web_view_new_with_context(context); Native.g_object_unref(context);
            plug = Native.gtk_plug_new(parent);
            // A box allocates the page to the viewport. GtkFixed instead uses
            // its child's natural size, which can grow beyond the login panel.
            container = Native.gtk_box_new(1, 0); Native.gtk_container_add(plug, container);
            AddPage(view);
            Native.gtk_widget_realize(plug);
            var gdk = Native.gtk_widget_get_window(plug);
            xid = Native.gdk_x11_window_get_xid(gdk);
            display = Native.gdk_x11_display_get_xdisplay(Native.gdk_window_get_display(gdk));
            pump.Start();
            return Task.CompletedTask;
        }

        private void AddPage(nint view)
        {
            if (pages.Count > 0) Native.gtk_widget_hide(pages[^1]);
            var settings = Native.webkit_web_view_get_settings(view);
            DisableMediaCapture(settings);
            // This GtkPlug is hosted by a plain X11/GL window. Accelerated
            // WebKit surfaces can stay white on NVIDIA under XWayland even
            // though snapshots contain the loaded page. Paint this embedded
            // child through GTK instead, including related provider popups.
            Native.webkit_settings_set_hardware_acceleration_policy(settings, 2); // WEBKIT_HARDWARE_ACCELERATION_POLICY_NEVER
            Native.webkit_settings_set_user_agent(settings, null);
            Native.gtk_box_pack_start(container, view, 1, 1, 0);
            Native.gtk_widget_set_size_request(view, width, height);
            pages.Add(view);
            var manager = Native.webkit_web_view_get_user_content_manager(view);
            if (managers.Add(manager))
            {
                filter?.Attach(manager);
                Native.webkit_user_content_manager_register_script_message_handler(manager, "pookie");
                Connect(manager, "script-message-received::pookie", message);
                var userScript = Native.webkit_user_script_new(script, 1, 1, 0, 0);
                Native.webkit_user_content_manager_add_script(manager, userScript); Native.webkit_user_script_unref(userScript);
            }
            Connect(view, "decide-policy", policy); Connect(view, "notify::uri", source);
            Connect(view, "create", create); Connect(view, "close", close);
            Connect(view, "button-press-event", focus); Connect(view, "permission-request", permission);
            Connect(view, "load-changed", loaded);
            Native.gtk_widget_show_all(view);
        }

        private void Message(nint manager, nint result, nint data)
        {
            try
            {
                var value = Native.webkit_javascript_result_get_js_value(result);
                if (!disposed && Native.jsc_value_is_string(value) != 0 && pages.Count > 0)
                    events.Message(TakeString(Native.jsc_value_to_string(value)), Url(pages[^1]));
            }
            catch (Exception error) { events.Failed(error); }
        }

        private static string Url(nint view) => Marshal.PtrToStringUTF8(Native.webkit_web_view_get_uri(view)) ?? "";
        private void Source(nint view, nint spec, nint data) { if (!disposed && pages.Count > 0 && pages[^1] == view) events.SourceChanged(Url(view)); }
        private int Policy(nint view, nint decision, int kind, nint data)
        {
            if (kind is not (0 or 1)) return 0;
            try
            {
                var action = Native.webkit_navigation_policy_decision_get_navigation_action(decision);
                var request = Native.webkit_navigation_action_get_request(action);
                var url = Marshal.PtrToStringUTF8(Native.webkit_uri_request_get_uri(request)) ?? "";
                // Named subframes do not own the login callback. WebKitGTK 4.1's
                // policy API exposes target frame names rather than WKFrameInfo.
                var frame = Native.webkit_navigation_policy_decision_get_frame_name(decision);
                var main = frame == 0 || string.IsNullOrEmpty(Marshal.PtrToStringUTF8(frame));
                if (!disposed && events.Navigate(url, main)) return 0;
            }
            catch (Exception error) { events.Failed(error); }
            Native.webkit_policy_decision_ignore(decision); return 1;
        }

        private nint CreatePopup(nint view, nint action, nint data)
        {
            try { var popup = Native.webkit_web_view_new_with_related_view(view); AddPage(popup); return popup; }
            catch (Exception error) { events.Failed(error); return 0; }
        }
        private void ClosePopup(nint view, nint data)
        {
            if (disposed || pages.Count < 2 || pages[^1] != view) return;
            pages.RemoveAt(pages.Count - 1); Native.gtk_widget_destroy(view);
            Native.gtk_widget_show_all(pages[^1]); events.SourceChanged(Url(pages[^1]));
        }
        private void Pump()
        {
            if (disposed) return;
            for (var count = 0; count < 32 && Native.g_main_context_pending(0) != 0; count++)
                if (Native.g_main_context_iteration(0, 0) == 0) break;
        }
        /// <inheritdoc/>
        public void Navigate(string url) => Native.webkit_web_view_load_uri(pages[^1], url);
        /// <inheritdoc/>
        public Task ExecuteAsync(string script)
        {
            Native.webkit_web_view_run_javascript(pages[0], script, 0, 0, 0);
            return Task.CompletedTask;
        }
        /// <inheritdoc/>
        public void SetBounds(Rect bounds, double scale)
        {
            if (plug == 0 || disposed) return;
            var gtkScale = Math.Max(1, Native.gtk_widget_get_scale_factor(plug));
            width = Math.Max(1, (int)Math.Round(bounds.Width * scale / gtkScale));
            height = Math.Max(1, (int)Math.Round(bounds.Height * scale / gtkScale));
            // X11 positions are signed 16-bit values. In particular, staging at
            // -32000 DIPs must not wrap back onscreen at HiDPI.
            var x = Math.Clamp((int)Math.Round(bounds.X * scale), short.MinValue, short.MaxValue);
            var y = Math.Clamp((int)Math.Round(bounds.Y * scale), short.MinValue, short.MaxValue);
            // The MewUI viewport owns this child's size, including when page
            // content requests a larger natural size after navigation.
            var geometry = new Native.Geometry { MinWidth = width, MinHeight = height, MaxWidth = width, MaxHeight = height };
            Native.gtk_window_set_geometry_hints(plug, 0, ref geometry, 6); // GDK_HINT_MIN_SIZE | GDK_HINT_MAX_SIZE
            Native.gtk_window_resize(plug, width, height);
            foreach (var page in pages) Native.gtk_widget_set_size_request(page, width, height);
            _ = Native.XMoveResizeWindow(display, xid, x, y,
                (uint)Math.Max(1, Math.Round(bounds.Width * scale)), (uint)Math.Max(1, Math.Round(bounds.Height * scale)));
            _ = Native.XFlush(display);
        }
        /// <inheritdoc/>
        public void SetVisible(bool visible)
        {
            if (plug == 0 || disposed) return;
            // GtkPlug delegates X11 mapping to its XEmbed host. MewUI's parent
            // is a plain X11 window, not a GtkSocket, so we must map/unmap the
            // child ourselves in addition to updating GTK's widget visibility.
            if (visible)
            {
                Native.gtk_widget_show_all(plug);
                foreach (var page in pages.SkipLast(1)) Native.gtk_widget_hide(page);
                _ = Native.XMapRaised(display, xid);
            }
            else { Native.gtk_widget_hide(plug); _ = Native.XUnmapWindow(display, xid); }
            _ = Native.XFlush(display);
        }

        /// <inheritdoc/>
        public bool TryParkWithSnapshot(Rect bounds, double scale, byte[] bgra, int pixelWidth, int pixelHeight)
        {
            if (disposed || xid == 0 || parentWindow == 0 || !BitConverter.IsLittleEndian || bounds.X < 0 || bounds.Y < 0 ||
                pixelWidth != (int)Math.Round(bounds.Width * scale) || pixelHeight != (int)Math.Round(bounds.Height * scale) ||
                bgra.Length != (long)pixelWidth * pixelHeight * 4) return false;
            if (Native.XGetGeometry(display, parentWindow, out _, out _, out _, out _, out _, out _, out var depth) == 0 || depth is not (24 or 32)) return false;
            var data = Native.malloc((nuint)bgra.Length);
            if (data == 0) return false;
            Marshal.Copy(bgra, 0, data, bgra.Length);
            var image = Native.XCreateImage(display, Native.XDefaultVisual(display, Native.XDefaultScreen(display)), depth,
                2, 0, data, (uint)pixelWidth, (uint)pixelHeight, 32, pixelWidth * 4);
            if (image == 0) { Native.free(data); return false; }
            var gc = Native.XCreateGC(display, parentWindow, 0, 0);
            try
            {
                if (gc == 0) return false;
                // Moving a native child exposes/clears its old rectangle before
                // the next GL swap. Replace those front-buffer pixels in the
                // same X11 transaction; the compositor cannot see a dark hole.
                _ = Native.XGrabServer(display);
                try
                {
                    _ = Native.XMoveWindow(display, xid, short.MinValue, short.MinValue);
                    _ = Native.XPutImage(display, parentWindow, gc, image, 0, 0, (int)Math.Round(bounds.X * scale),
                        (int)Math.Round(bounds.Y * scale), (uint)pixelWidth, (uint)pixelHeight);
                }
                finally { _ = Native.XUngrabServer(display); _ = Native.XFlush(display); }
                return true;
            }
            finally { if (gc != 0) _ = Native.XFreeGC(display, gc); _ = Native.XDestroyImage(image); }
        }
    



        /// <inheritdoc/>
        public Task<byte[]> CaptureAsync()
        {
            var result = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            var handle = GCHandle.Alloc(result);
            Native.webkit_web_view_get_snapshot(pages[^1], 0, 0, 0, SnapshotReady, GCHandle.ToIntPtr(handle));
            return result.Task;
        }

        private static readonly Native.SnapshotCallback SnapshotReady = (view, operation, data) =>
        {
            var handle = GCHandle.FromIntPtr(data);
            var result = (TaskCompletionSource<byte[]>)handle.Target!;
            nint surface = 0;
            try
            {
                surface = Native.webkit_web_view_get_snapshot_finish(view, operation, out var error);
                if (error != 0) { Native.g_error_free(error); throw new InvalidOperationException(UiText.Get("browser.linux.animationFrameFailed")); }
                if (surface == 0) throw new InvalidOperationException(UiText.Get("browser.linux.emptySignInFrame"));
                using var buffer = new MemoryStream();
                Native.PngWriteCallback write = (_, bytes, length) =>
                {
                    try { var chunk = new byte[length]; Marshal.Copy(bytes, chunk, 0, chunk.Length); buffer.Write(chunk); return 0; }
                    catch (Exception failure) { result.TrySetException(failure); return 11; } // CAIRO_STATUS_WRITE_ERROR
                };
                var status = Native.cairo_surface_write_to_png_stream(surface, write, 0);
                GC.KeepAlive(write);
                if (status != 0) throw new InvalidOperationException(UiText.Get("browser.linux.frameSaveFailed"));
                result.TrySetResult(buffer.ToArray());
            }
            catch (Exception error) { result.TrySetException(error); }
            finally { if (surface != 0) Native.cairo_surface_destroy(surface); handle.Free(); }
        };
        /// <inheritdoc/>
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; pump.Dispose();
            if (plug != 0) Native.gtk_widget_destroy(plug);
            plug = 0; pages.Clear(); managers.Clear(); filter?.Dispose(); filter = null;
        }
    }

    private static partial class Native
    {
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
