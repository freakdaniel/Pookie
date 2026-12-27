using Pookie.App.Storage;
using Pookie.SoundCloud;
using System.Security.Cryptography;
using System.Text;

namespace Pookie.App.Auth;

internal interface ISessionVault : IDisposable
{
    /// <summary>Restores the saved session when the platform credential store has one</summary>
    /// <returns>Stored account session, or null if unavailable</returns>
    WebSession? Load();
    /// <summary>Persists a session in the platform credential store</summary>
    /// <param name="session">Authenticated web session to persist</param>
    void Save(WebSession session);
    /// <summary>Removes the saved session for this application</summary>
    void Delete();
}

internal static class SessionVault
{
    /// <summary>Selects the platform credential store for the application data paths</summary>
    /// <param name="paths">Storage locations for this installation</param>
    /// <returns>Credential store for the current platform</returns>
    public static ISessionVault Open(AppDataPaths paths) => OperatingSystem.IsWindows()
        ? new WindowsSessionVault(paths) : OperatingSystem.IsMacOS() ? new MacSessionVault(Scope(paths)) : new LinuxSessionVault(Scope(paths));

    internal static string Scope(AppDataPaths paths) => paths.Root == Path.GetFullPath(AppDataPaths.DefaultRoot()) ? "pookie" :
        "pookie-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(paths.Root)))[..16];
}
