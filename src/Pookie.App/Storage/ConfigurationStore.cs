using System.Text.Json;
using Pookie.App.Playback;
using Pookie.SoundCloud;
using System.Text.Json.Serialization;

namespace Pookie.App.Storage;

internal sealed record AppConfiguration
{
    /// <summary>Creates the default configuration for deserialization</summary>
    [JsonConstructor]
    public AppConfiguration() { }

    /// <summary>Restores volume, integration and queue preferences</summary>
    /// <param name="volume">Initial output level</param>
    /// <param name="previousVolume">Level to restore after unmuting</param>
    /// <param name="discordEnabled">Whether to publish Discord activity</param>
    /// <param name="shuffle">Whether to shuffle the playback context</param>
    /// <param name="likesAsList">Whether liked tracks use the compact list</param>
    /// <param name="repeat">Initial repeat mode</param>
    public AppConfiguration(double volume, double previousVolume, bool discordEnabled, bool shuffle, bool likesAsList, RepeatMode repeat = RepeatMode.Off)
    {
        Volume = volume; PreviousVolume = previousVolume; DiscordEnabled = discordEnabled;
        Shuffle = shuffle; LikesAsList = likesAsList; Repeat = repeat;
    }

    /// <summary>Current output level in percent</summary>
    public double Volume { get; set; } = 70;
    /// <summary>Upper volume limit in percent. Supported values are 100, 150 and 200</summary>
    public int MaximumVolume { get; set; } = 100;
    /// <summary>Nonzero level restored after unmuting, in percent</summary>
    public double PreviousVolume { get; set; } = 70;
    /// <summary>Whether to publish listening activity to Discord</summary>
    public bool DiscordEnabled { get; set; } = true;
    /// <summary>Whether the queue uses shuffled playback</summary>
    public bool Shuffle { get; set; }
    /// <summary>Legacy layout preference used when migrating earlier settings</summary>
    public bool LikesAsList { get; set; }
    /// <summary>Display mode for liked tracks, or null before migration</summary>
    public TrackViewMode? LikesView { get; set; }
    /// <summary>Display mode for playlist tracks</summary>
    public TrackViewMode PlaylistView { get; set; } = TrackViewMode.List;
    /// <summary>Queue repeat policy</summary>
    public RepeatMode Repeat { get; set; } = RepeatMode.Off;
    /// <summary>Version of the persisted settings format</summary>
    public int SchemaVersion { get; set; } = 2;
    /// <summary>Enables operating system media controls</summary>
    public bool SystemMediaEnabled { get; set; } = true;
    /// <summary>Selected catalog code, or an empty string for system preferences</summary>
    public string InterfaceLanguage { get; set; } = "";
    /// <summary>Initial destination, either home or library</summary>
    public string StartupPage { get; set; } = "home";
    /// <summary>Reopen the main window at its last size</summary>
    public bool RememberWindowSize { get; set; } = true;
    /// <summary>Normal client dimensions in DIPs and whether the window was maximized</summary>
    public SavedWindowSize? LastWindowSize { get; set; }
    /// <summary>Enables animated scrolling</summary>
    public bool SmoothScrolling { get; set; } = true;
    /// <summary>Whether to restore the previous search category</summary>
    public bool RememberSearchSection { get; set; }
    /// <summary>Index of the most recently selected search category</summary>
    public int LastSearchSection { get; set; }
    /// <summary>Server sort order for track comments</summary>
    public string CommentSort { get; set; } = "NEWEST";
    /// <summary>Whether timed comments appear on the waveform</summary>
    public bool ShowCommentMarkers { get; set; } = true;
    /// <summary>Whether to restore the last paused track on startup</summary>
    public bool RestoreLastTrack { get; set; } = true;
    /// <summary>Metadata used to restore the paused player, when available</summary>
    public LastPlayerTrack? LastTrack { get; set; }
    /// <summary>Allows playback to continue past the source queue</summary>
    public bool AutoContinue { get; set; } = true;
    /// <summary>Enables per-track loudness correction</summary>
    public bool NormalizeVolume { get; set; } = true;
    /// <summary>Enables automatic lyric lookup and display</summary>
    public bool LyricsEnabled { get; set; } = true;
    /// <summary>Keeps the active lyric line in view during playback</summary>
    public bool LyricsAutoScroll { get; set; } = true;
    /// <summary>Whether qualifying listens can be reported to the account history</summary>
    public bool SendPlaybackHistory { get; set; } = true;
    /// <summary>User-defined key gestures indexed by stable binding ID</summary>
    public Dictionary<string, string> ShortcutOverrides { get; set; } = [];
    /// <summary>Whether Enter submits the current draft</summary>
    public bool ChatSendOnEnter { get; set; } = true;
    /// <summary>Enables automatic loading of chat media</summary>
    public bool ChatAutoLoad { get; set; } = true;
    /// <summary>Allows animated GIFs in conversations</summary>
    public bool ChatAnimateGifs { get; set; } = true;
    /// <summary>Allows automatic playback of chat video</summary>
    public bool ChatAutoPlayVideo { get; set; } = true;
    /// <summary>Whether unsent drafts are persisted</summary>
    public bool ChatSaveDrafts { get; set; } = true;
    /// <summary>Enables background conversation refresh</summary>
    public bool ChatBackgroundRefresh { get; set; } = true;
    /// <summary>Enables the external GIF search provider</summary>
    public bool KlipyEnabled { get; set; } = true;
    /// <summary>Unrecognized settings retained during JSON round trips</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalProperties { get; set; }

    /// <summary>Returns a migrated copy with supported enum values, language and volume limits</summary>
    /// <returns>Configuration with preferences constrained to supported values</returns>
    public AppConfiguration Normalize() => this with
    {
        ShortcutOverrides = ShortcutOverrides ?? [],
        SchemaVersion = Math.Max(2, SchemaVersion),
        Repeat = Enum.IsDefined(Repeat) ? Repeat : RepeatMode.Off,
        LikesView = LikesView is { } view && Enum.IsDefined(view) ? view : LikesAsList ? TrackViewMode.Waveform : TrackViewMode.Cards,
        LikesAsList = LikesView is { } legacyView && Enum.IsDefined(legacyView) ? legacyView != TrackViewMode.Cards : LikesAsList,
        PlaylistView = Enum.IsDefined(PlaylistView) ? PlaylistView : TrackViewMode.List,
        MaximumVolume = MaximumVolume is 150 or 200 ? MaximumVolume : 100,
        Volume = double.IsFinite(Volume) ? Math.Clamp(Volume, 0, MaximumVolume is 150 or 200 ? MaximumVolume : 100) : 70,
        PreviousVolume = double.IsFinite(PreviousVolume) && PreviousVolume > 0 ? Math.Clamp(PreviousVolume, 1, MaximumVolume is 150 or 200 ? MaximumVolume : 100) : 70,
        InterfaceLanguage = Pookie.Localization.UiText.Choices.Any(choice => choice.Code == InterfaceLanguage) ? InterfaceLanguage : "",
        StartupPage = StartupPage is "home" or "library" ? StartupPage : "home",
        LastWindowSize = RememberWindowSize && LastWindowSize is
            { Width: >= SavedWindowSize.MinWidth and <= 16384, Height: >= SavedWindowSize.MinHeight and <= 16384 }
            ? LastWindowSize : null,
        LastSearchSection = LastSearchSection is >= 0 and <= 4 ? LastSearchSection : 0,
        CommentSort = CommentSort is "NEWEST" or "OLDEST" or "TIMESTAMP" ? CommentSort : "NEWEST",
    };
}

internal sealed record SavedWindowSize(double Width, double Height, bool Maximized)
{
    internal const double MinWidth = 1000, MinHeight = 680;
}

// Only the metadata used to display the paused player belongs on disk.
internal sealed record LastPlayerTrack(long AccountId, long Id, string Title, double Duration, double FullDuration,
    string? ArtworkUrl, string? PermalinkUrl, long ArtistId, string Artist, string? ArtistUrl, string? AvatarUrl,
    string? Sharing, PublisherMetadata? PublisherMetadata, long? PlaybackCount = null, string? MonetizationModel = null);

internal sealed class ConfigurationStore(AppDataPaths paths)
{
    internal const string FileName = "settings.json";
    private readonly string file = Path.Combine(paths.Config, FileName);
    private SnapshotWriter<AppConfiguration>? writer;
    internal Task SaveAsync(AppConfiguration configuration) => (writer ??= new(Save)).SaveAsync(configuration.Normalize());
    internal Task FlushAsync() => writer?.FlushAsync() ?? Task.CompletedTask;
    /// <summary>Reads the user's saved application settings</summary>
    /// <returns>Stored preferences or their defaults</returns>
    public AppConfiguration Load() => Read(file);

    internal static AppConfiguration Read(string file)
    {
        try
        {
            if (!File.Exists(file)) return new AppConfiguration().Normalize();
            return (JsonSerializer.Deserialize(File.ReadAllText(file), StorageJson.Default.AppConfiguration) ?? new()).Normalize();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    /// <summary>Persists a snapshot of the supplied application settings</summary>
    /// <param name="configuration">Preferences to persist</param>
    public void Save(AppConfiguration configuration)
    {
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(configuration.Normalize(), StorageJson.Default.AppConfiguration));
            File.Move(temporary, file, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, WriteIndented = true)]
[JsonSerializable(typeof(AppConfiguration))]
internal partial class StorageJson : JsonSerializerContext;
