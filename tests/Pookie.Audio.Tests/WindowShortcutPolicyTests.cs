using Aprillz.MewUI;
using Pookie.App;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class WindowShortcutPolicyTests
{
    [Fact]
    public void EditingRetainsClipboardNavigationAndAltGr()
    {
        foreach (var key in new[] { Key.C, Key.V, Key.X, Key.A, Key.Left, Key.Home, Key.Backspace })
            Assert.False(WindowShortcutPolicy.AllowedInEditor(ShortcutAction.Find, key, primary: true, alt: false));

        Assert.False(WindowShortcutPolicy.AllowedInEditor(ShortcutAction.Find, Key.F, primary: true, alt: true));
        Assert.False(WindowShortcutPolicy.AllowedInEditor(ShortcutAction.Search, Key.F, primary: false, alt: false));
        Assert.False(WindowShortcutPolicy.AllowedInEditor(ShortcutAction.Play, Key.F, primary: true, alt: false));
        Assert.True(WindowShortcutPolicy.AllowedInEditor(ShortcutAction.Find, Key.F, primary: true, alt: false));
    }

    [Fact]
    public void OnlyVolumeAndSeekSupportKeyRepeat()
    {
        var repeatable = Enum.GetValues<ShortcutAction>().Where(WindowShortcutPolicy.Repeatable).ToHashSet();
        Assert.True(repeatable.SetEquals([ShortcutAction.SeekBack, ShortcutAction.SeekForward,
            ShortcutAction.VolumeUp, ShortcutAction.VolumeDown]));
    }
}
