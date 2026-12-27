using Pookie.Localization;
using Pookie.App.Storage;
using IOPath = System.IO.Path;

namespace Pookie.App.Browser;

// Login and the background website reuse one profile; fixtures use isolated temporary profiles.
internal sealed class BrowserProfile : IDisposable
{
    /// <summary>File system location for this profile</summary>
    public string Path { get; }
    internal bool Temporary { get; }
    private readonly FileStream lease;
    private const string LegacyDesktopProfile = "InfiniFrame";
    private const string LegacyLinuxProfile = "WebKit";
    private const string DefaultProfile = "Default";
    private const string LeaseFile = ".pookie-profile.lock";
    private BrowserProfile(string path, bool temporary, bool existingOnly = false)
    {
        Path = IOPath.TrimEndingDirectorySeparator(IOPath.GetFullPath(path));
        Temporary = temporary;
        // A concurrent migration can finish between resolution and lease acquisition.
        // Never recreate an empty legacy profile in that gap.
        if (!existingOnly) AppDataPaths.CreatePrivateDirectory(Path);
        try { lease = AcquireLease(Path); }
        catch (IOException error) { throw new InvalidOperationException(UiText.Get("auth.browser.profileInUse"), error); }
    }

    private static FileStream AcquireLease(string path) =>
        new(IOPath.Combine(path, LeaseFile), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    /// <summary>Acquires the website profile for the requested login or fixture</summary>
    /// <param name="fixture">Optional fixture selecting a temporary profile</param>
    /// <param name="path">Optional profile directory override</param>
    /// <returns>Persistent profile or isolated temporary fixture profile</returns>
    public static BrowserProfile Open(string? fixture = null, string? path = null)
    {
        if (path != null) return new(path, temporary: false);
        if (fixture != null) return new(Directory.CreateTempSubdirectory("pookie-browser-test-").FullName, temporary: true);
        var resolved = DefaultPath();
        return new(resolved, temporary: false, existingOnly: IOPath.GetFileName(resolved) != DefaultProfile);
    }

    /// <summary>Upgrades the persistent website profile on first use and returns its path</summary>
    /// <returns>Default website storage directory</returns>
    public static string DefaultPath() => ResolvePath(new AppDataPaths(), OperatingSystem.IsLinux(),
        Environment.GetEnvironmentVariable("POOKIE_LOGIN_ENGINE"));

    internal static string ResolvePath(AppDataPaths paths, bool linux, string? previousEngine)
    {
        var current = IOPath.Combine(paths.Browser, DefaultProfile);
        var legacy = IOPath.Combine(paths.Browser, LegacyDesktopProfile);
        // Choose the previously active profile before moving either directory.
        // Linux used WebKit unless the user explicitly selected the desktop profile.
        if (linux && (previousEngine != "infiniframe" || !Directory.Exists(legacy)))
        {
            var webKit = IOPath.Combine(paths.Browser, LegacyLinuxProfile);
            if (Directory.Exists(webKit)) legacy = webKit;
        }
        return MigrateProfile(legacy, current);
    }

    private static string MigrateProfile(string legacy, string current)
    {
        if (!Directory.Exists(legacy)) return current;
        try
        {
            var destinationExists = Directory.Exists(current);
            if (destinationExists && ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0 ||
                Directory.EnumerateFileSystemEntries(current).Any())) return current;
            if ((File.GetAttributes(legacy) & FileAttributes.ReparsePoint) != 0) return legacy;
            using var guard = AcquireLease(legacy);
            // A sibling rename keeps databases, journals and the profile lock together.
            // Windows blocks the rename while a file inside the directory is open.
            if (OperatingSystem.IsWindows()) guard.Dispose();
            if (destinationExists) Directory.Delete(current, recursive: false);
            Directory.Move(legacy, current);
            return current;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Another instance may have finished the rename. Otherwise retry on
            // the next open, keeping the populated profile available in place.
            return Directory.Exists(legacy) ? legacy : current;
        }
    }

    // WKWebsiteDataStore identifies the default account by a hash of the original
    // absolute path. Keep that logical key stable without recreating the directory.
    internal static string WebKitIdentityPath(string profile)
    {
        var path = IOPath.TrimEndingDirectorySeparator(IOPath.GetFullPath(profile));
        return IOPath.GetFileName(path) == DefaultProfile && IOPath.GetDirectoryName(path) is { } parent &&
            IOPath.GetFileName(parent) == AppDataPaths.BrowserDirectory ? IOPath.Combine(parent, LegacyDesktopProfile) : path;
    }

    internal static bool IsDefaultDesktopPath(string profile) =>
        WebKitIdentityPath(profile) == IOPath.Combine(IOPath.GetFullPath(AppDataPaths.DefaultRoot()), AppDataPaths.BrowserDirectory, LegacyDesktopProfile);

    /// <summary>Clears saved website state and waits for platform storage cleanup</summary>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>A task that completes after website storage is cleared</returns>
    /// <exception cref="OperationCanceledException">Cancellation was requested</exception>
    public async Task ResetAsync(CancellationToken token)
    {
        if (OperatingSystem.IsMacOS() && !Temporary && MacEmbeddedBrowser.OwnsProfileData(Path))
            await MacEmbeddedBrowser.ClearProfileAsync(Path, token).ConfigureAwait(false);
        // Keep the lease while clearing website data so a second instance cannot open a partially cleared profile.
        for (var attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                await Task.Run(() =>
                {
                    foreach (var entry in Directory.EnumerateFileSystemEntries(Path))
                    {
                        token.ThrowIfCancellationRequested();
                        if (IOPath.GetFileName(entry) == LeaseFile) continue;
                        var target = IOPath.GetFullPath(entry);
                        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                        if (!string.Equals(IOPath.GetDirectoryName(target), Path, comparison))
                            throw new InvalidOperationException(UiText.Get("cache.pathOutsideProfile"));
                        if (Directory.Exists(target)) Directory.Delete(target, recursive: true); else File.Delete(target);
                    }
                }, token).ConfigureAwait(false);
                return;
            }
            catch (Exception error) when (OperatingSystem.IsWindows() && attempt < 29 && error is IOException or UnauthorizedAccessException)
            {
                // WebView2 can retain profile files briefly after controller shutdown.
                // Retry only file access failures, bounded to three seconds, before opening a fresh login.
                await Task.Delay(100, token).ConfigureAwait(false);
            }
        }
    }

    internal static async Task ClearAsync(AppDataPaths paths, CancellationToken token = default)
    {
        foreach (var path in ProfilePaths(paths))
        {
            token.ThrowIfCancellationRequested();
            if (!Directory.Exists(path)) continue;
            using var profile = new BrowserProfile(path, temporary: false, existingOnly: true);
            await profile.ResetAsync(token).ConfigureAwait(false);
        }
    }

    private static IEnumerable<string> ProfilePaths(AppDataPaths paths)
    {
        yield return IOPath.Combine(paths.Browser, DefaultProfile);
        yield return IOPath.Combine(paths.Browser, LegacyLinuxProfile);
        yield return IOPath.Combine(paths.Browser, LegacyDesktopProfile);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lease.Dispose();
        if (Temporary)
            try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
