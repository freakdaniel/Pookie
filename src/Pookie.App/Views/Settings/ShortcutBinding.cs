using Pookie.Localization;
using Aprillz.MewUI;

namespace Pookie.App;

internal enum ShortcutAction
{
    /// <summary>Toggle playback</summary>
    Play,
    /// <summary>Go to the previous track</summary>
    Previous,
    /// <summary>Advance to the next track</summary>
    Next,
    /// <summary>Raise playback volume</summary>
    VolumeUp,
    /// <summary>Lower playback volume</summary>
    VolumeDown,
    /// <summary>Toggle mute</summary>
    Mute,
    /// <summary>Toggle the playback queue</summary>
    Queue,
    /// <summary>Seek backward</summary>
    SeekBack,
    /// <summary>Seek forward</summary>
    SeekForward,
    /// <summary>Toggle the expanded player</summary>
    Expand,
    /// <summary>Toggle the lyrics panel</summary>
    Lyrics,
    /// <summary>Toggle the current track like</summary>
    Like,
    /// <summary>Toggle shuffle</summary>
    Shuffle,
    /// <summary>Cycle repeat modes</summary>
    Repeat,
    /// <summary>Open global search</summary>
    Search,
    /// <summary>Find within the current view</summary>
    Find,
    /// <summary>Open preferences</summary>
    Settings,
    /// <summary>Navigate to the previous page</summary>
    Back,
    /// <summary>Navigate to the next page</summary>
    Forward,
    /// <summary>Toggle repaint visualization</summary>
    RepaintOverlay
}

internal sealed record ShortcutBinding(ShortcutAction Action, string TitleKey, string GroupKey, string Default = "", bool Alternate = false)
{
    /// <summary>Localized name of the assigned action</summary>
    public string Title => UiText.Get(TitleKey);
    /// <summary>Stable settings key distinguishing primary and alternate gestures</summary>
    public string Id => Alternate ? Action + ".alternate" : Action.ToString();

    /// <summary>Checks availability in the expanded or standard player layout</summary>
    /// <param name="expanded">Whether the expanded player is open</param>
    /// <returns>True if the shortcut is available in this player mode</returns>
    public bool Supports(bool expanded) => GroupKey switch
    {
        Expanded => expanded,
        Navigation or Search => !expanded,
        _ => true
    };

    private const string Player = "player.title", Expanded = "player.expanded.heading",
        Navigation = "shortcuts.navigation", Search = "header.search";
    private static readonly string Primary = OperatingSystem.IsMacOS() ? "Meta+" : "Ctrl+";
    internal static readonly KeyGesture RepaintGesture = new(Key.D, ModifierKeys.Shift |
        (OperatingSystem.IsMacOS() ? ModifierKeys.Meta : ModifierKeys.Control));

    /// <summary>Built-in shortcut definitions in settings display order</summary>
    public static readonly ShortcutBinding[] All =
    [
        new(ShortcutAction.Back, "shortcuts.historyBack", Navigation, "Mouse4"),
        new(ShortcutAction.Back, "shortcuts.historyBackAlternate", Navigation, "Alt+Left", true),
        new(ShortcutAction.Forward, "shortcuts.historyForward", Navigation, "Mouse5"),
        new(ShortcutAction.Forward, "shortcuts.historyForwardAlternate", Navigation, "Alt+Right", true),
        new(ShortcutAction.Settings, "settings.open", Navigation, Primary + ","),
        new(ShortcutAction.Search, "shortcuts.openSearch", Search, Primary + "K"),
        new(ShortcutAction.Find, "shortcuts.findInPage", Search, Primary + "F"),
        new(ShortcutAction.Play, "playback.playPause", Player, "Space"),
        new(ShortcutAction.Previous, "playback.previousTrack", Player, "Ctrl+Left"),
        new(ShortcutAction.Next, "playback.nextTrack", Player, "Ctrl+Right"),
        new(ShortcutAction.VolumeUp, "shortcuts.volumeUp", Player, "Ctrl+Up"),
        new(ShortcutAction.VolumeDown, "shortcuts.volumeDown", Player, "Ctrl+Down"),
        new(ShortcutAction.Mute, "shortcuts.toggleMute", Player, "M"),
        new(ShortcutAction.Queue, "shortcuts.toggleQueue", Player, "Q"),
        new(ShortcutAction.Expand, "shortcuts.toggleExpandedPlayer", Player),
        new(ShortcutAction.Lyrics, "shortcuts.toggleLyrics", Player),
        new(ShortcutAction.Like, "shortcuts.likeCurrentTrack", Player),
        new(ShortcutAction.Shuffle, "shortcuts.toggleShuffle", Player),
        new(ShortcutAction.Repeat, "shortcuts.cycleRepeat", Player),
        new(ShortcutAction.SeekBack, "shortcuts.seekBack", Expanded, "Left"),
        new(ShortcutAction.SeekForward, "shortcuts.seekForward", Expanded, "Right"),
        new(ShortcutAction.RepaintOverlay, "settings.diagnostics.repaint", "settings.diagnostics.title", new KeySequence(RepaintGesture).ToString())
    ];

    /// <summary>Formats a stored gesture for display in shortcut settings</summary>
    /// <param name="binding">Shortcut to format for display</param>
    /// <returns>Formatted key combination</returns>
    public static string Display(string binding)
    {
        if (binding.Length == 0) return UiText.Get("shortcuts.assign");
        if (!KeyGesture.TryParse(binding, out var gesture)) return binding;
        var display = gesture.ToDisplayString();
        var label = gesture.Key switch
        {
            Key.Left => "←", Key.Right => "→", Key.Up => "↑", Key.Down => "↓", Key.Space => UiText.Get("key.space"),
            _ => null
        };
        return label == null ? display : display.Replace(gesture.Key.ToString(), label, StringComparison.Ordinal);
    }
}
