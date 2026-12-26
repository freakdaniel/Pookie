using System.Security.Cryptography;
using System.Text;
using Pookie.App.Browser;
using Pookie.App.Storage;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class BrowserProfileMigrationTests : IDisposable
{
    private readonly AppDataPaths paths = new(Directory.CreateTempSubdirectory("pookie-migration-").FullName);
    private string Legacy => Path.Combine(paths.Browser, "InfiniFrame");
    private string Current => Path.Combine(paths.Browser, "Default");
    private string Linux => Path.Combine(paths.Browser, "WebKit");
    private string Resolve(bool linux = false, string? engine = null) => BrowserProfile.ResolvePath(paths, linux, engine);

    [Fact]
    public void FreshProfilesDoNotCreateLegacyDirectories()
    {
        Assert.Equal(Current, Resolve());
        Assert.Equal(Current, Resolve(true));
        Assert.Equal(Current, Resolve(true, "infiniframe"));
        Assert.Empty(Directory.GetFileSystemEntries(paths.Browser));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RenameKeepsNestedDataAndMacWebsiteStoreAcrossRestarts(bool emptyDestination)
    {
        if (emptyDestination) Directory.CreateDirectory(Current);
        var data = Directory.CreateDirectory(Path.Combine(Legacy, "Data")).FullName;
        File.WriteAllText(Path.Combine(data, "cookies.sqlite"), "cookies");
        File.WriteAllText(Path.Combine(data, "cookies.sqlite-wal"), "journal");
        File.WriteAllText(Path.Combine(Legacy, ".pookie-webkit-data"), "identifier-store");
        // Compute the previous release's UUID independently of the current resolver.
        var identifier = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(Legacy))[..16]).ToString("D");

        Assert.Equal(Current, Resolve());
        Assert.False(Directory.Exists(Legacy));
        Assert.Equal("cookies", File.ReadAllText(Path.Combine(Current, "Data", "cookies.sqlite")));
        Assert.Equal("journal", File.ReadAllText(Path.Combine(Current, "Data", "cookies.sqlite-wal")));
        Assert.True(MacEmbeddedBrowser.OwnsProfileData(Current));
        Assert.Equal(identifier, MacEmbeddedBrowser.ProfileIdentifier(Resolve()));
        Assert.NotEqual(identifier, MacEmbeddedBrowser.ProfileIdentifier(Linux));
        Assert.NotEqual(identifier, MacEmbeddedBrowser.ProfileIdentifier(Path.Combine(paths.Root, "Other", "Browser", "Default")));
        Assert.Equal(Current, Resolve(true));
        Assert.False(Directory.Exists(Legacy));
    }

    [Theory]
    [InlineData(null, "WebKit", "InfiniFrame")]
    [InlineData("infiniframe", "InfiniFrame", "WebKit")]
    public void LinuxMigratesOnlyThePreviouslySelectedProfile(string? engine, string selected, string other)
    {
        var source = Path.Combine(paths.Browser, selected);
        var untouched = Path.Combine(paths.Browser, other);
        foreach (var profile in new[] { source, untouched })
        {
            Directory.CreateDirectory(profile);
            File.WriteAllText(Path.Combine(profile, "session"), profile);
        }
        Assert.Equal(Current, Resolve(true, engine));
        Assert.False(Directory.Exists(source));
        Assert.Equal(Current, Resolve(true));
        Assert.Equal(source, File.ReadAllText(Path.Combine(Current, "session")));
        Assert.Equal(untouched, File.ReadAllText(Path.Combine(untouched, "session")));
    }

    [Fact]
    public void WebKitMovesIntoAnEmptyDefaultAndRetainsItsDatabaseJournal()
    {
        var data = Directory.CreateDirectory(Path.Combine(Linux, "Data")).FullName;
        File.WriteAllText(Path.Combine(data, "cookies.sqlite"), "cookies");
        File.WriteAllText(Path.Combine(data, "cookies.sqlite-wal"), "journal");
        Directory.CreateDirectory(Current);
        Assert.Equal(Current, Resolve(true));
        Assert.False(Directory.Exists(Linux));
        Assert.Equal(Current, Resolve(true));
        Assert.Equal("cookies", File.ReadAllText(Path.Combine(Current, "Data", "cookies.sqlite")));
        Assert.Equal("journal", File.ReadAllText(Path.Combine(Current, "Data", "cookies.sqlite-wal")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LockedProfileIsLeftAloneUntilItsOwnerExits(bool linux)
    {
        var source = linux ? Linux : Legacy;
        using (BrowserProfile.Open(path: source))
        {
            File.WriteAllText(Path.Combine(source, "session"), "old");
            Assert.Equal(source, Resolve(linux));
            Assert.False(Directory.Exists(Current));
            Assert.Throws<InvalidOperationException>(() => BrowserProfile.Open(path: Resolve(linux)));
        }
        Assert.Equal(Current, Resolve(linux));
        Assert.Equal("old", File.ReadAllText(Path.Combine(Current, "session")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockedRenameReusesSavedDataAndRetriesAfterInterruption(bool linux)
    {
        var source = linux ? Linux : Legacy;
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "session"), "saved");
        File.WriteAllText(Current, "unrelated");
        Assert.Equal(source, Resolve(linux));
        Assert.Equal("saved", File.ReadAllText(Path.Combine(source, "session")));
        Assert.Equal("unrelated", File.ReadAllText(Current));
        File.Delete(Current);
        Assert.Equal(Current, Resolve(linux));
        Assert.Equal("saved", File.ReadAllText(Path.Combine(Current, "session")));
    }

    [Fact]
    public async Task ExistingProfilesNeverMergeAndLogoutClearsAllCopies()
    {
        foreach (var path in new[] { Legacy, Current, Linux })
        {
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "session"), path);
        }
        Assert.Equal(Current, Resolve());
        Assert.Equal(Current, Resolve(true));
        Assert.Equal(Current, Resolve(true, "infiniframe"));
        foreach (var path in new[] { Legacy, Current, Linux })
            Assert.Equal(path, File.ReadAllText(Path.Combine(path, "session")));

        await BrowserProfile.ClearAsync(paths);
        foreach (var path in new[] { Legacy, Current, Linux })
            Assert.False(File.Exists(Path.Combine(path, "session")));
    }

    public void Dispose() => Directory.Delete(paths.Root, true);
}
