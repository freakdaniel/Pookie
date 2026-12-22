using Pookie.App.Storage;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class ApplicationSettings
{
    internal ConfigurationStore Configuration { get; private set; } = null!;

    private void RestoreConfiguration()
    {
        var saved = Configuration.Load();
        Ui.Options.Preferences = saved;
        Ui.PlayerControls.Volume.Value = saved.Volume; Ui.PlayerControls.PreviousVolume = saved.PreviousVolume; Ui.PlayerControls.IsMuted.Value = saved.Volume == 0;
        Ui.Queue.State.SetRepeat(saved.Repeat);
        Ui.PlaybackState.DiscordEnabled.Value = saved.DiscordEnabled; Ui.Queue.Shuffle.Value = saved.Shuffle;
        Ui.LibraryView.State.LikesMode.Value = saved.LikesView ?? (saved.LikesAsList ? TrackViewMode.Waveform : TrackViewMode.Cards);
        Ui.LibraryView.State.CollectionMode.Value = saved.PlaylistView;
    }

    private void ObserveConfiguration()
    {
        void Changed() { Ui.Options.ConfigurationTimer.Stop(); Ui.Options.ConfigurationTimer.Start(); Ui.SettingsView.RefreshSettingsControls(); }
        Ui.PlayerControls.Volume.Changed += Changed;
        Ui.PlaybackState.DiscordEnabled.Changed += Changed;
        Ui.Queue.Shuffle.Changed += Changed;
        Ui.LibraryView.State.LikesMode.Changed += Changed;
        Ui.LibraryView.State.CollectionMode.Changed += Changed;
    }

    internal void SaveConfiguration()
    {
        Ui.Options.ConfigurationTimer.Stop();
        try
        {
            Ui.Options.Preferences = Ui.Options.Preferences with { Volume = Ui.PlayerControls.Volume.Value, PreviousVolume = Ui.PlayerControls.PreviousVolume, DiscordEnabled = Ui.PlaybackState.DiscordEnabled.Value,
                Shuffle = Ui.Queue.Shuffle.Value, LikesAsList = Ui.LibraryView.State.LikesMode.Value != TrackViewMode.Cards, LikesView = Ui.LibraryView.State.LikesMode.Value,
                PlaylistView = Ui.LibraryView.State.CollectionMode.Value, Repeat = Ui.Queue.State.Repeat };
            var save = Configuration.SaveAsync(Ui.Options.Preferences);
            Ui.Runtime.Run(async () =>
            {
                try { await save; }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { if (!Ui.Runtime.IsDisposed) Ui.SettingsView.SettingsMessage.Value = Ui.Navigation.Status.Value = UiText.Get("settings.saveFailed"); }
            });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { if (!Ui.Runtime.IsDisposed) Ui.SettingsView.SettingsMessage.Value = Ui.Navigation.Status.Value = UiText.Get("settings.saveFailed"); }
    }

    internal void UpdatePreferences(Func<AppConfiguration, AppConfiguration> update)
    {
        var before = Ui.Options.Preferences;
        Ui.Options.Preferences = update(before).Normalize();
        if (Ui.Options.Preferences == before) return;
        if (before.InterfaceLanguage != Ui.Options.Preferences.InterfaceLanguage) ApplyInterfaceLanguage();
        if (before.ShortcutOverrides != Ui.Options.Preferences.ShortcutOverrides) Ui.SettingsView.RefreshShortcuts();
        Ui.ApplyChatPreferences(before);
        Ui.Playback.ApplyPlaybackPreferences(before);
        if (before.ShowCommentMarkers != Ui.Options.Preferences.ShowCommentMarkers && Ui.TrackComments().WaveformLayer != null) Ui.TrackComments().RenderMarkers();
        foreach (var scroll in Ui.Navigation.SmoothScrolls.Values) scroll.Enabled = Ui.Options.Preferences.SmoothScrolling;
        Ui.Options.ConfigurationTimer.Stop(); Ui.Options.ConfigurationTimer.Start();
        Ui.SettingsView.SettingsMessage.Value = "";
        Ui.SettingsView.RefreshSettingsControls();
    }

    private void ApplyInterfaceLanguage()
    {
        Hosting.SystemLanguage.Initialize(Ui.Options.Preferences.InterfaceLanguage);
        foreach (var source in new[] { Ui.Identity.ProfileName, Ui.Navigation.Status, Ui.Navigation.Heading, Ui.PlayerControls.Title, Ui.PlayerControls.Artist, Ui.PlaybackState.AudioStatus, Ui.Navigation.Eyebrow, Ui.Search.SearchHeading,
            Ui.Search.SearchStatus, Ui.LibraryView.State.Title, Ui.LibraryView.State.Status, Ui.LibraryView.State.LikesError, Ui.InboxStatus(), Ui.ThreadStatus(), Ui.Queue.QueueStatus })
            source.Value = UiText.Refresh(source.Value);
        Ui.Queue.RefreshQueue();
        LocalizedViews.Refresh(Ui.Runtime.Window);
        Ui.Runtime.Window.InvalidateMeasure();
    }
}
