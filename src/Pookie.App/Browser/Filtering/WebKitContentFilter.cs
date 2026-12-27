using Pookie.Localization;
using Pookie.App.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Pookie.App.Storage;

namespace Pookie.App.Browser;

// WebKit compiles and caches native request rules before any SoundCloud document loads.
internal sealed partial class WebKitContentFilter : IDisposable
{
    private const string WebKit = "libwebkit2gtk-4.1.so.0";
    private const string GObject = "libgobject-2.0.so.0";
    private const string GLib = "libglib-2.0.so.0";
    private const string Gio = "libgio-2.0.so.0";
    private nint filter;

    /// <summary>Opens or compiles the browser content filter for this profile</summary>
    /// <param name="profilePath">Browser profile directory</param>
    /// <exception cref="InvalidOperationException">The filter cache cannot be opened or the rules cannot be compiled</exception>
    public WebKitContentFilter(string profilePath)
    {
        var rules = BrowserContentBlocker.CreateWebKitRules();
        var path = Path.Combine(profilePath, "ContentFilters");
        AppDataPaths.CreatePrivateDirectory(path);
        var store = webkit_user_content_filter_store_new(path);
        if (store == 0) throw new InvalidOperationException(UiText.Get("browser.filter.cacheOpenFailed"));
        try
        {
            var identifier = "pookie-network-" + Convert.ToHexStringLower(SHA256.HashData(rules));
            filter = Complete(store, identifier, null);
            if (filter == 0) filter = Complete(store, identifier, rules);
            if (filter == 0) throw new InvalidOperationException(UiText.Get("browser.filter.compileFailed"));
            StartupLog.Event("browser.content-filter-ready");
        }
        finally { g_object_unref(store); }
    }

    /// <summary>Installs the compiled website content filter on the target view</summary>
    /// <param name="manager">WebKit content manager for the view</param>
    public void Attach(nint manager) => webkit_user_content_manager_add_filter(manager, filter);
    /// <inheritdoc/>
    public void Dispose()
    {
        var handle = Interlocked.Exchange(ref filter, 0);
        if (handle != 0) webkit_user_content_filter_unref(handle);
    }

    private static nint Complete(nint store, string identifier, byte[]? rules)
    {
        var completed = false;
        var expired = false;
        nint result = 0;
        var cancellable = g_cancellable_new();
        AsyncReady ready = (source, operation, _) =>
        {
            result = rules == null
                ? webkit_user_content_filter_store_load_finish(source, operation, out var loadError)
                : webkit_user_content_filter_store_save_finish(source, operation, out loadError);
            if (loadError != 0) g_error_free(loadError);
            completed = true;
        };
        TimeoutCallback timeout = _ => { expired = true; g_cancellable_cancel(cancellable); return 0; };
        var timer = g_timeout_add(10000, timeout, 0);
        try
        {
            if (timer == 0) throw new InvalidOperationException(UiText.Get("browser.filter.setupTimeout"));
            if (rules == null) webkit_user_content_filter_store_load(store, identifier, cancellable, ready, 0);
            else
            {
                var bytes = g_bytes_new(rules, (nuint)rules.Length);
                try { webkit_user_content_filter_store_save(store, identifier, bytes, cancellable, ready, 0); }
                finally { g_bytes_unref(bytes); }
            }
            // Dispatch the filter compiler's completion and cancellation through GLib
            // while the embedded browser is waiting for its content filter.
            // An interrupted iteration can return false before the callback runs.
            while (!completed) _ = g_main_context_iteration(0, 1);
            if (expired)
            {
                if (result != 0) webkit_user_content_filter_unref(result);
                throw new TimeoutException(UiText.Get("browser.filter.setupTimeout"));
            }
            return result;
        }
        finally
        {
            if (!expired && timer != 0 && g_source_remove(timer) == 0)
                StartupLog.Event("browser.filter-timer-missing");
            g_object_unref(cancellable);
            GC.KeepAlive(ready);
            GC.KeepAlive(timeout);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void AsyncReady(nint source, nint result, nint data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int TimeoutCallback(nint data);
    [LibraryImport(WebKit)] private static partial nint webkit_user_content_filter_store_new([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [LibraryImport(WebKit)] private static partial void webkit_user_content_filter_store_load(nint store, [MarshalAs(UnmanagedType.LPUTF8Str)] string identifier, nint cancellable, AsyncReady callback, nint data);
    [LibraryImport(WebKit)] private static partial nint webkit_user_content_filter_store_load_finish(nint store, nint result, out nint error);
    [LibraryImport(WebKit)] private static partial void webkit_user_content_filter_store_save(nint store, [MarshalAs(UnmanagedType.LPUTF8Str)] string identifier, nint source, nint cancellable, AsyncReady callback, nint data);
    [LibraryImport(WebKit)] private static partial nint webkit_user_content_filter_store_save_finish(nint store, nint result, out nint error);
    [LibraryImport(WebKit)] private static partial void webkit_user_content_manager_add_filter(nint manager, nint filter);
    [LibraryImport(WebKit)] private static partial void webkit_user_content_filter_unref(nint filter);
    [LibraryImport(GLib)] private static partial nint g_bytes_new(byte[] data, nuint size);
    [LibraryImport(GLib)] private static partial void g_bytes_unref(nint bytes);
    [LibraryImport(GLib)] private static partial void g_error_free(nint error);
    [LibraryImport(GLib)] private static partial int g_main_context_iteration(nint context, int mayBlock);
    [LibraryImport(GLib)] private static partial uint g_timeout_add(uint interval, TimeoutCallback callback, nint data);
    [LibraryImport(GLib)] private static partial int g_source_remove(uint tag);
    [LibraryImport(GObject)] private static partial void g_object_unref(nint obj);
    [LibraryImport(Gio)] private static partial nint g_cancellable_new();
    [LibraryImport(Gio)] private static partial void g_cancellable_cancel(nint cancellable);
}
