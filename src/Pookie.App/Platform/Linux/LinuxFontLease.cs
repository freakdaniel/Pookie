using System.Runtime.CompilerServices;
using Aprillz.MewUI;
using Microsoft.Win32.SafeHandles;
using Pookie.Logging;

namespace Pookie.App;

// FreeType reopens a font for each new size and weight. Keep the original file
// accessible to those later opens even if its cache entry is unlinked.
internal sealed class LinuxFontLease(SafeFileHandle file, string path) : IDisposable
{
    // Both FreeType errors originate in FaceEntry.Create. Keep the native
    // operation and code in diagnostics without logging the path or message.
    internal static void LogFailure(Exception error)
    {
        if (error is not InvalidOperationException) return;
        var fields = error.Message.Split(' ', 4);
        if (fields is [("FT_New_Face" or "FT_Set_Pixel_Sizes"), "failed:", var code, ..] &&
            int.TryParse(code, out var number))
            AppLog.For("Pookie.UI").Error("FreeType {Operation} вернул код {ErrorCode}", fields[0], number);
    }

    internal static LinuxFontLease? Acquire(FontResource font)
    {
        if (!OperatingSystem.IsLinux()) return null;
        var handle = File.OpenHandle(font.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        try
        {
            var descriptor = $"/proc/self/fd/{handle.DangerousGetHandle()}";
            if (!File.Exists(descriptor))
            {
                // Without procfs, keep MewUI's per-process registration.
                handle.Dispose();
                return null;
            }
            Register(null, font.FontFamily, descriptor);
            Unregister(null, font.FilePath);
            return new(handle, descriptor);
        }
        catch { handle.Dispose(); throw; }
    }

    // Keep the real family name for fallback, shaping and font metrics.
    private const string Registry = "Aprillz.MewUI.Resources.FontRegistry, Aprillz.MewUI";

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "Register")]
    private static extern void Register([UnsafeAccessorType(Registry)] object? declaringType, string family, string path);

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "Unregister")]
    private static extern void Unregister([UnsafeAccessorType(Registry)] object? declaringType, string path);

    /// <inheritdoc/>
    public void Dispose()
    {
        try { Unregister(null, path); }
        finally { file.Dispose(); }
    }
}
