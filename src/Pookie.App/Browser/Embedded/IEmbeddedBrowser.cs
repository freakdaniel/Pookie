using Pookie.Localization;
using Aprillz.MewUI;

namespace Pookie.App.Browser;

// All calls and callbacks belong to the MewUI UI thread. Browser engines own
// their renderer processes; no second application window or message loop is run.
internal interface IEmbeddedBrowser : IDisposable
{
    /// <summary>Creates a browser for the native parent and installs the supplied document script</summary>
    /// <param name="parent">Native parent window</param>
    /// <param name="profile">Website storage profile</param>
    /// <param name="script">JavaScript to run in the page</param>
    /// <param name="isolated">Whether to isolate the browser session</param>
    /// <returns>A task that completes when the view is initialized</returns>
    Task InitializeAsync(nint parent, string profile, string script, bool isolated);
    /// <summary>Starts loading a new top-level document</summary>
    /// <param name="url">Address of the resource to load</param>
    void Navigate(string url);
    /// <summary>Evaluates a script in the current document on the UI thread</summary>
    /// <param name="script">JavaScript to run in the page</param>
    /// <returns>A task representing execution of the page script</returns>
    Task ExecuteAsync(string script);
    /// <summary>Positions the native view using logical bounds and the current display scale</summary>
    /// <param name="bounds">Target rectangle in logical units</param>
    /// <param name="scale">Device pixels per logical unit</param>
    void SetBounds(Rect bounds, double scale);
    /// <summary>Shows or hides the native browser surface</summary>
    /// <param name="visible">Whether to show the browser view</param>
    void SetVisible(bool visible);
    /// <summary>Captures the current browser frame as encoded image bytes</summary>
    /// <returns>Encoded image of the browser view</returns>
    Task<byte[]> CaptureAsync();
    /// <summary>Attempts to replace the native child with a decoded BGRA frame while moving it offscreen</summary>
    /// <param name="bounds">Target rectangle in logical units</param>
    /// <param name="scale">Device pixels per logical unit</param>
    /// <param name="bgra">Decoded snapshot pixels in BGRA order</param>
    /// <param name="width">Snapshot width in pixels</param>
    /// <param name="height">Snapshot height in pixels</param>
    /// <returns>True if the snapshot replaced the native view</returns>
    bool TryParkWithSnapshot(Rect bounds, double scale, byte[] bgra, int width, int height) => false;
    /// <summary>Releases the native surface and waits for platform shutdown where required</summary>
    /// <returns>A task that completes after native resources are released</returns>
    Task ShutdownAsync() { Dispose(); return Task.CompletedTask; }
}

internal sealed record EmbeddedBrowserEvents(
    Func<string, bool, bool> Navigate,
    Action<string, string> Message,
    Action<string> SourceChanged,
    Action Ready,
    Action<Exception> Failed);

internal static class EmbeddedBrowserFactory
{
    internal static IEmbeddedBrowser Create(EmbeddedBrowserEvents events)
    {
#if WINDOWS
        if (OperatingSystem.IsWindows()) return new WindowsEmbeddedBrowser(events);
#endif
        if (OperatingSystem.IsLinux()) return new GtkEmbeddedBrowser(events);
        if (OperatingSystem.IsMacOS()) return new MacEmbeddedBrowser(events);
        throw new PlatformNotSupportedException(UiText.Get("auth.platform.unsupported"));
    }
}
