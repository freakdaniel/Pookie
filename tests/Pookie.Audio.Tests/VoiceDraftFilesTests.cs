using Pookie.App.Messages;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class VoiceDraftFilesTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("pookie-voice-");
    private static ChatVoiceRecording Recording() => new([1, 2, 3], ".wav", "audio/wav", new(1, [5]));

    [Fact]
    public async Task DraftCanOnlyBeRestoredOrDeletedByItsOwnAccount()
    {
        var files = new VoiceDraftFiles(root.FullName);
        var path = await files.WriteAsync(10, Recording(), default);
        Assert.True(files.CanRestore(10, path));
        Assert.False(files.CanRestore(1, path));
        files.Delete(1, path);
        Assert.Equal(Recording().Data, await File.ReadAllBytesAsync(path));
        files.Delete(10, path);
        Assert.False(files.CanRestore(10, path));
    }

    [Fact]
    public async Task CleanupPreservesIndexedFreshAndUnrelatedFiles()
    {
        var files = new VoiceDraftFiles(root.FullName);
        var indexed = await files.WriteAsync(1, Recording(), default);
        var fresh = await files.WriteAsync(1, Recording(), default);
        var orphan = await files.WriteAsync(1, Recording(), default);
        var unrelated = Path.Combine(Path.GetDirectoryName(fresh)!, "notes.txt");
        await File.WriteAllTextAsync(unrelated, "fixture");
        foreach (var path in new[] { indexed, orphan, unrelated }) File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-2));
        files.Cleanup(1, [indexed], DateTime.UtcNow.AddDays(-1));
        Assert.False(File.Exists(orphan));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(indexed));
        Assert.True(File.Exists(unrelated));
    }

    [Fact]
    public async Task CancelledRecordingLeavesNoPartialFile()
    {
        var files = new VoiceDraftFiles(root.FullName);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => files.WriteAsync(1, Recording(), new(true)));
        Assert.Empty(root.EnumerateFiles("*", SearchOption.AllDirectories));
    }

    /// <summary>Removes the temporary recordings created by this test.</summary>
    public void Dispose() => root.Delete(recursive: true);
}
