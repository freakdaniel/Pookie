using Pookie.App;
using Pookie.SoundCloud;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class StudioReleaseTests
{
    private static StudioAudioFile File(string name, double? seconds, string? artist = null) => new()
    {
        Path = name + ".m4a", Title = name, Bytes = 100, Artist = artist,
        Duration = seconds is double duration ? TimeSpan.FromSeconds(duration) : null
    };

    [Fact]
    public void EditsFollowTheTrackThroughReorderReplacementAndModeChanges()
    {
        var draft = new StudioRelease([File("A", 30), File("B", 50)], "Creator");
        var first = draft.Tracks[0];
        var second = draft.Tracks[1];
        draft.Set(StudioField.Description, "shared");
        draft.Set(StudioField.Description, "", second);
        draft.Set(StudioField.Artist, "Guest", second);
        draft.Move(second, -1);
        draft.Set(StudioField.Description, "changed");
        draft.Set(StudioField.Artist, "Various");
        draft.Title = "Release";
        draft.Type = StudioReleaseType.Separate;
        Assert.False(draft.HasRelease);
        Assert.True(draft.IsPrivate);
        Assert.Equal("changed", draft.Get(StudioField.Description, first));
        Assert.Equal("", draft.Get(StudioField.Description, second));
        Assert.Equal("Various", draft.Get(StudioField.Artist, first));
        Assert.Equal("Guest", draft.Get(StudioField.Artist, second));
        Assert.Same(second, draft.Tracks[0]);
        second.File = File("C", 10);
        Assert.Equal("B", second.Title);
        Assert.Equal(TimeSpan.FromSeconds(40), draft.Duration);
        draft.Type = StudioReleaseType.Ep;
        Assert.True(draft.HasRelease);
        draft.Remove(first);
        draft.Remove(second);
        Assert.False(draft.Multiple);
        Assert.Equal("Guest", draft.Get(StudioField.Artist));
        Assert.Equal("", draft.Get(StudioField.Description));
        Assert.Single(draft.Tracks);
        draft.Add([File("D", 10)]);
        Assert.Equal("Release", draft.Title);
        Assert.True(draft.HasRelease);
    }

    [Fact]
    public void CombinesUnroundedDurationsAndPreservesAlbumOverrides()
    {
        var draft = new StudioRelease([File("A", 203.082), File("B", 166.139, "Guest")], "Creator");
        Assert.Equal(TimeSpan.FromMilliseconds(369221), draft.Duration);
        Assert.Equal(200, draft.Bytes);
        Assert.Equal("studio.batchQuota", draft.Warning(new(369)));
        Assert.Null(draft.Warning(new(370)));
        Assert.Null(draft.Warning(new(0, UnlimitedUploadDurationQuota: true)));
        Assert.Equal("Guest", draft.Get(StudioField.Artist, draft.Tracks[1]));
        draft.Add([File("C", null)]);
        Assert.Equal("studio.unknownDuration", draft.Warning(new(370)));
        Assert.Equal("studio.batchQuota", draft.Warning(new(300)));
    }

    [Fact]
    public void DurationLimitAppliesPerTrackEvenOnUnlimitedPlans()
    {
        var draft = new StudioRelease([File("A", 50000), File("B", 50000)], "Creator");
        var quota = new UploadQuota(UnlimitedUploadQuota: true);
        Assert.Null(draft.Warning(quota));
        draft.Add([File("C", 86401)]);
        Assert.Equal("studio.tooLong", draft.Warning(quota));
    }
}
