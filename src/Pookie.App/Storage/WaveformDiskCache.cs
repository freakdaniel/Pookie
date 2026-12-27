using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Runtime.CompilerServices;
using Pookie.SoundCloud;

namespace Pookie.App.Storage;

internal sealed class WaveformDiskCache(AppDataPaths paths)
{
    /// <summary>Maximum encoded waveform size in bytes</summary>
    public const int MaxEntrySize = 256 * 1024;
    private string FileFor(string url) => Path.Combine(paths.Waveforms, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url))) + ".json");
    /// <summary>Looks up cached data for the source URL without contacting the remote service</summary>
    /// <param name="url">Address of the resource to load</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Resource bytes, or null if unavailable</returns>
    public Task<byte[]?> ReadAsync(string url, CancellationToken token) => ReadFileAsync(FileFor(url), token);

    private async Task<byte[]?> ReadFileAsync(string path, CancellationToken token)
    {
        using var lease = await CacheDirectoryGate.EnterAsync(paths.Waveforms, token).ConfigureAwait(false);
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length is <= 0 or > MaxEntrySize || file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-30)) return null;
            return await File.ReadAllBytesAsync(file.FullName, token);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    // Names are opaque URL hashes. Bound the search to recent entries and release
    // the directory lease before parsing or comparing each envelope.
    internal async IAsyncEnumerable<float[]> RecentAsync([EnumeratorCancellation] CancellationToken token)
    {
        string[] files;
        using (await CacheDirectoryGate.EnterAsync(paths.Waveforms, token).ConfigureAwait(false))
        {
            try
            {
                files = new DirectoryInfo(paths.Waveforms).EnumerateFiles("*.json")
                    .Where(file => file.Length is > 0 and <= 32768 && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    .OrderByDescending(file => file.LastWriteTimeUtc).Take(48).Select(file => file.FullName).ToArray();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { yield break; }
        }
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            if (await ReadFileAsync(file, token).ConfigureAwait(false) is not { } bytes) continue;
            float[] samples;
            try
            {
                using var json = JsonDocument.Parse(bytes);
                samples = WaveformData.Parse(json.RootElement);
            }
            catch (JsonException) { continue; }
            yield return samples;
        }
    }

    /// <summary>Stores the supplied bytes under the source URL's cache key</summary>
    /// <param name="url">Address of the resource to load</param>
    /// <param name="bytes">Encoded contents to cache</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>A task representing the cache write</returns>
    public async Task WriteAsync(string url, byte[] bytes, CancellationToken token)
    {
        if (bytes.Length is <= 0 or > MaxEntrySize) return;
        using var lease = await CacheDirectoryGate.EnterAsync(paths.Waveforms, token).ConfigureAwait(false);
        var file = FileFor(url);
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, token);
            File.Move(temporary, file, overwrite: true);
            long size = 0;
            foreach (var entry in new DirectoryInfo(paths.Waveforms).EnumerateFiles("*.json").OrderByDescending(entry => entry.LastWriteTimeUtc))
            {
                size += entry.Length;
                if (size > 32 * 1024 * 1024 || entry.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-30)) entry.Delete();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        finally { try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
