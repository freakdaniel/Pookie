namespace Pookie.App.Hosting;

internal sealed record AppRunOptions
{
    // Windows protected playback uses the system PlayReady backend.
    // Widevine installation and consent belong to the Linux/macOS startup path.
    internal bool RequireWidevineSetup { get; init; } = !OperatingSystem.IsWindows();
    internal Pookie.Audio.WidevineSetup? WidevineSetupOverride { get; init; }
    /// <summary>Enables the demo presentation without a live account</summary>
    public bool Preview { get; init; }
    /// <summary>Whether startup requires an authenticated account</summary>
    public bool RequireSignIn { get; init; } = true;
    /// <summary>Suppresses restoration of the previous login in guest mode</summary>
    public bool SkipSessionRestore { get; init; }
    /// <summary>Requests login as soon as the application starts</summary>
    public bool SignInImmediately { get; init; }
    /// <summary>Enables the audio backend for this run</summary>
    public bool AudioEnabled { get; init; } = true;
    /// <summary>Uses a silent output backend for isolated playback checks</summary>
    public bool SilentAudio { get; init; }
    /// <summary>Enables Discord integration for this run</summary>
    public bool DiscordPresence { get; init; } = true;
    /// <summary>Exposes playback controls to the operating system</summary>
    public bool SystemMediaSession { get; init; } = true;
    /// <summary>Keeps temporary run data separate from the user's profile</summary>
    public bool IsolatedData { get; init; }

    /// <summary>Maps command-line switches to startup options without opening platform services</summary>
    /// <param name="args">Command-line arguments</param>
    /// <returns>Startup settings parsed from the arguments</returns>
    public static AppRunOptions FromArgs(string[] args) => new()
    {
        Preview = args.Contains("--demo"),
        RequireSignIn = !args.Contains("--demo"),
        SkipSessionRestore = args.Contains("--guest"),
        SignInImmediately = args.Contains("--sign-in"),
        AudioEnabled = !args.Contains("--no-audio"),
        SilentAudio = args.Contains("--silent-audio"),
        DiscordPresence = !args.Contains("--demo"),
        SystemMediaSession = !args.Contains("--no-media-session"),
        IsolatedData = args.Contains("--demo")
    };
}
