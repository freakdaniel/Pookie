using Pookie.Localization;
using Aprillz.MewUI;
using Pookie.App.Storage;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly AppDataPaths dataPaths;
    private readonly ConfigurationStore configuration;
    private readonly ImageDiskCache imageDiskCache;
    private readonly DispatcherTimer configurationTimer;
    private AppConfiguration preferences = new();

    private void RestoreConfiguration()
    {
        var saved = configuration.Load();
        preferences = saved;
        volume.Value = saved.Volume; previousVolume = saved.PreviousVolume; muted.Value = saved.Volume == 0;
        playbackQueue.SetRepeat(saved.Repeat);
        discordEnabled.Value = saved.DiscordEnabled; shuffle.Value = saved.Shuffle;
        libraryState.LikesMode.Value = saved.LikesView ?? (saved.LikesAsList ? TrackViewMode.Waveform : TrackViewMode.Cards);
        libraryState.CollectionMode.Value = saved.PlaylistView;
    }

    private void ObserveConfiguration()
    {
        void Changed() { configurationTimer.Stop(); configurationTimer.Start(); RefreshSettingsControls(); }
        volume.Changed += Changed; discordEnabled.Changed += Changed; shuffle.Changed += Changed; libraryState.LikesMode.Changed += Changed; libraryState.CollectionMode.Changed += Changed;
    }

    private void SaveConfiguration()
    {
        configurationTimer.Stop();
        try
        {
            preferences = preferences with { Volume = volume.Value, PreviousVolume = previousVolume, DiscordEnabled = discordEnabled.Value,
                Shuffle = shuffle.Value, LikesAsList = libraryState.LikesMode.Value != TrackViewMode.Cards, LikesView = libraryState.LikesMode.Value,
                PlaylistView = libraryState.CollectionMode.Value, Repeat = playbackQueue.Repeat };
            var save = configuration.SaveAsync(preferences);
            Run(async () =>
            {
                try { await save; }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { if (!disposed) settingsMessage.Value = status.Value = UiText.Get("settings.saveFailed"); }
            });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { if (!disposed) settingsMessage.Value = status.Value = UiText.Get("settings.saveFailed"); }
    }

    private void UpdatePreferences(Func<AppConfiguration, AppConfiguration> update)
    {
        var before = preferences;
        preferences = update(before).Normalize();
        if (preferences == before) return;
        if (before.InterfaceLanguage != preferences.InterfaceLanguage) ApplyInterfaceLanguage();
        if (before.ShortcutOverrides != preferences.ShortcutOverrides) RefreshShortcuts();
        chats.ApplyChatPreferences(before);
        ApplyPlaybackPreferences(before);
        if (before.ShowCommentMarkers != preferences.ShowCommentMarkers && trackDetails.Comments.WaveformLayer != null) trackDetails.Comments.RenderMarkers();
        foreach (var scroll in smoothScrolls.Values) scroll.Enabled = preferences.SmoothScrolling;
        configurationTimer.Stop(); configurationTimer.Start();
        settingsMessage.Value = "";
        RefreshSettingsControls();
    }

    private void ApplyInterfaceLanguage()
    {
        Hosting.SystemLanguage.Initialize(preferences.InterfaceLanguage);
        foreach (var source in new[] { profile, status, heading, title, artist, audioStatus, eyebrow, searchHeading,
            searchStatus, libraryState.Title, libraryState.Status, libraryState.LikesError, chats.InboxStatus, chats.ThreadStatus, queueStatus })
            source.Value = UiText.Refresh(source.Value);
        RefreshQueue();
        LocalizedViews.Refresh(Window);
        Window.InvalidateMeasure();
    }
}
