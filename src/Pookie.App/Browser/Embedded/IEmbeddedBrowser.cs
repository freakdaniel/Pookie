using Pookie.Localization;
using Aprillz.MewUI;

namespace Pookie.App.Browser;

// All calls and callbacks belong to the MewUI UI thread. Browser engines own
// their renderer processes; no second application window or message loop is run.
internal interface IEmbeddedBrowser : IDisposable
{
    /// <summary>Creates a browser for the native parent and installs the supplied document script.</summary>
    Task InitializeAsync(nint parent, string profile, string script, bool isolated);
    /// <summary>Starts loading a new top-level document.</summary>
    void Navigate(string url);
    /// <summary>Evaluates a script in the current document on the UI thread.</summary>
    Task ExecuteAsync(string script);
    /// <summary>Positions the native view using logical bounds and the current display scale.</summary>
    void SetBounds(Rect bounds, double scale);
    /// <summary>Shows or hides the native browser surface.</summary>
    void SetVisible(bool visible);
    /// <summary>Captures the current browser frame as encoded image bytes.</summary>
    Task<byte[]> CaptureAsync();
    /// <summary>Attempts to replace the native child with a decoded BGRA frame while moving it offscreen.</summary>
    bool TryParkWithSnapshot(Rect bounds, double scale, byte[] bgra, int width, int height) => false;
    /// <summary>Releases the native surface and waits for platform shutdown where required.</summary>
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
        if (OperatingSystem.IsLinux()) return new WebKitLoginWindow.EmbeddedBrowser(events);
        if (OperatingSystem.IsMacOS()) return new MacEmbeddedBrowser(events);
        throw new PlatformNotSupportedException(UiText.Get("auth.platform.unsupported"));
    }
}
