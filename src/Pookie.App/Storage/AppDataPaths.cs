namespace Pookie.App.Storage;

internal sealed class AppDataPaths
{
    /// <summary>Absolute base directory for application data</summary>
    public string Root { get; }
    /// <summary>Directory containing persistent settings</summary>
    public string Config => Path.Combine(Root, "Config");
    /// <summary>Root of disposable application caches</summary>
    public string Cache => Path.Combine(Root, "Cache");
    /// <summary>Directory reserved for downloaded files</summary>
    public string Downloads => Path.Combine(Root, "Downloads");
    internal const string BrowserDirectory = "Browser";
    /// <summary>Durable website profile directory kept outside the disposable cache</summary>
    public string Browser => Path.Combine(Root, BrowserDirectory);
    /// <summary>Cached waveform envelopes under the application cache</summary>
    public string Waveforms => Path.Combine(Cache, "Waveforms");
    /// <summary>Cached artwork under the application cache</summary>
    public string Images => Path.Combine(Cache, "Images");

    /// <summary>Resolves persistent storage locations for this installation</summary>
    /// <param name="root">Optional override for the application data directory</param>
    public AppDataPaths(string? root = null)
    {
        Root = Path.GetFullPath(root ?? DefaultRoot());
        foreach (var directory in new[] { Root, Config, Cache, Downloads, Browser, Images, Waveforms }) CreatePrivateDirectory(directory);
    }

    internal static string DefaultRoot() => ResolveRoot(
        OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux",
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable("XDG_DATA_HOME"), AppContext.BaseDirectory);

    internal static string ResolveRoot(string platform, string home, string localData, string? xdgData,
        string? executableDirectory = null) => platform switch
    {
        "windows" when executableDirectory != null && File.Exists(Path.Combine(executableDirectory, "pookie.portable"))
            => Path.Combine(executableDirectory, "Data"),
        "windows" => Path.Combine(localData, "Pookie"),
        "macos" => Path.Combine(home, "Library", "Application Support", "Pookie"),
        _ => Path.Combine(!string.IsNullOrWhiteSpace(xdgData) && xdgData.StartsWith('/')
            ? xdgData : Path.Combine(home, ".local", "share"), "Pookie")
    };

    internal static void CreatePrivateDirectory(string path)
    {
        Directory.CreateDirectory(path);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}
