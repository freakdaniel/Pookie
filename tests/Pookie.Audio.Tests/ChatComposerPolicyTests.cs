using Aprillz.MewUI;
using Pookie.App;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ChatComposerPolicyTests
{
    [Theory]
    [InlineData(Key.Enter, ModifierKeys.None, true, true)]
    [InlineData(Key.Enter, ModifierKeys.None, false, false)]
    [InlineData(Key.Enter, ModifierKeys.Control, false, true)]
    [InlineData(Key.Enter, ModifierKeys.Shift, true, false)]
    [InlineData(Key.Enter, ModifierKeys.Shift | ModifierKeys.Control, false, false)]
    [InlineData(Key.Escape, ModifierKeys.Control, true, false)]
    public void OnlyConfiguredEnterSends(Key key, ModifierKeys modifiers, bool sendOnEnter, bool expected) =>
        Assert.Equal(expected, ChatComposerPolicy.ShouldSend(key, modifiers, sendOnEnter));

    [Theory]
    [InlineData("", "https://soundcloud.com/a/b")]
    [InlineData("  \n  ", "https://soundcloud.com/a/b")]
    [InlineData("  Трек 🎧\n \n", "  Трек 🎧\nhttps://soundcloud.com/a/b")]
    public void MusicLinkStartsOnItsOwnLine(string draft, string expected) =>
        Assert.Equal(expected, ChatComposerPolicy.AppendLink(draft, "https://soundcloud.com/a/b"));
}
