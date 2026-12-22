using System.Globalization;
using Pookie.App.Storage;

namespace Pookie.App.Messages;

/// <summary>Keeps recordings in a private account directory and removes incomplete writes.</summary>
internal sealed class VoiceDraftFiles(string root)
{
    private string Folder(long account) => Path.Combine(root, "Chats",
        account.ToString(CultureInfo.InvariantCulture), "VoiceDrafts");

    private bool BelongsTo(long account, string path) =>
        Path.GetFullPath(path).StartsWith(Folder(account) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    internal bool CanRestore(long account, string path) =>
        BelongsTo(account, path) && File.Exists(path) && new FileInfo(path).Length <= ChatMediaCrypto.MaxFileBytes;

    internal async Task<string> WriteAsync(long account, ChatVoiceRecording recording, CancellationToken token)
    {
        var folder = Folder(account);
        AppDataPaths.CreatePrivateDirectory(folder);
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + recording.Extension);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            await using var stream = new FileStream(path, options);
            await stream.WriteAsync(recording.Data, token);
            return path;
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    internal void Delete(long account, string path)
    {
        if (BelongsTo(account, path)) TryDelete(path);
    }

    internal void Cleanup(long account, HashSet<string> keep, DateTime cutoff)
    {
        var directory = Folder(account);
        try
        {
            if (!Directory.Exists(directory)) return;
            foreach (var path in Directory.EnumerateFiles(directory))
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out _) &&
                    !keep.Contains(path) && File.GetLastWriteTimeUtc(path) < cutoff)
                    TryDelete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
