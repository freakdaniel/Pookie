using System.Diagnostics;
using Pookie.App.Storage;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class SettingsPage
{
    internal async Task SettingsOperationAsync(Func<Task<string>> operation)
    {
        if (SettingsBusy || Ui.Runtime.IsDisposed) return;
        SettingsBusy = true; SettingsMessage.Value = ""; RefreshSettingsControls();
        try { var result = await operation(); if (!Ui.Runtime.IsDisposed) SettingsMessage.Value = result; }
        catch (OperationCanceledException) when (Ui.Runtime.Lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!Ui.Runtime.IsDisposed) SettingsMessage.Value = WindowFeedback.FriendlyError(error).TrimEnd('.');
            Pookie.Logging.AppLog.Failure("Pookie.Settings", "Не удалось выполнить действие настроек", error);
        }
        finally { SettingsBusy = false; if (!Ui.Runtime.IsDisposed) RefreshSettingsControls(); }
    }

    internal void RefreshSettingsData()
    {
        var generation = ++settingsDataGeneration;
        if (SelectedSection.Value == SettingsSection.Data && SettingsCacheUsage != null)
            Ui.Runtime.Run(async () =>
            {
                var size = await new CacheMaintenance(Ui.Runtime.DataPaths).InspectAsync(Ui.Runtime.Lifetime.Token);
                if (Ui.Runtime.IsDisposed || generation != settingsDataGeneration) return;
                SettingsCacheUsage.Update(size);
            });
    }

    private Task ClearSettingsCacheAsync() => SettingsOperationAsync(async () =>
    {
        if (!await WindowFeedback.ConfirmAsync(UiText.Get("cache.confirmClear"), detail: UiText.Get("settings.cache.clearConfirmation"), owner: Ui.Runtime.Window)) return "";
        await Ui.Runtime.Api.ClearGoPlusCacheAsync(Ui.Runtime.Lifetime.Token);
        var result = await new CacheMaintenance(Ui.Runtime.DataPaths).ClearAsync(Ui.Runtime.Lifetime.Token);
        RefreshSettingsData();
        return result.RemainingBytes == 0 ? UiText.Format("cache.freed", CacheUsageView.FormatBytes(result.DeletedBytes)):
            UiText.Format("cache.freedPartial", CacheUsageView.FormatBytes(result.DeletedBytes));
    });

    private Task ConfirmChatClearAsync(bool drafts) => SettingsOperationAsync(async () =>
    {
        var account = Ui.Identity.User?.Id;
        if (!await WindowFeedback.ConfirmAsync(drafts ? UiText.Get("settings.chats.confirmDeleteDrafts") : UiText.Get("settings.chats.confirmClearTemporary"),
            detail: drafts ? UiText.Get("settings.chats.deleteDraftsConfirmation") :
                UiText.Get("settings.chats.clearTemporaryConfirmation"), owner: Ui.Runtime.Window)) return "";
        if (Ui.Identity.User?.Id != account) return UiText.Get("account.retryAfterChange");
        if (drafts) await Ui.ClearDraftsAsync(); else Ui.ChatPreferences().ClearMemoryCache();
        return drafts ? UiText.Get("settings.chats.draftsDeleted") : UiText.Get("chats.cache.cleared");
    });

    private Task ResetSettingsAsync() => SettingsOperationAsync(async () =>
    {
        if (!await WindowFeedback.ConfirmAsync(UiText.Get("settings.reset.confirmation"), detail: UiText.Get("settings.reset.description"), owner: Ui.Runtime.Window)) return "";
        Ui.UpdatePreferences(_ => new AppConfiguration());
        Ui.PlaybackState.DiscordEnabled.Value = true; Ui.PlaybackState.Presence?.Enabled = true;
        Ui.LibraryView.State.LikesMode.Value = TrackViewMode.Cards; Ui.LibraryView.State.CollectionMode.Value = TrackViewMode.List;
        Ui.Queue.Shuffle.Value = false; Ui.PlayerControls.Volume.Value = Ui.PlayerControls.PreviousVolume = 70;
        Ui.Queue.State.SetRepeat(Pookie.App.Playback.RepeatMode.Off); Ui.Queue.RefreshRepeatState(); Ui.Queue.RefreshQueue();
        Ui.SaveConfiguration(); RefreshSettingsControls();
        return UiText.Get("settings.reset.success");
    });

    private void OpenSettingsPath(string path)
    {
        try
        {
            if (!Directory.Exists(path) && !File.Exists(path)) { SettingsMessage.Value = UiText.Get("files.folder.notCreated"); return; }
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        { SettingsMessage.Value = UiText.Get("files.folder.openFailed"); }
    }

    internal void OpenSettingsUrl(string url) =>
        Ui.OpenExternalUrl(url, () => SettingsMessage.Value = UiText.Get("links.website.openFailed"));

    private void CopySettingsDiagnostics()
    {
        Ui.CopyText($"Pookie {PookieVersion.Display}\n{System.Runtime.InteropServices.RuntimeInformation.OSDescription}\n{System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}\n{Ui.PlaybackState.AudioStatus.Value}");
        SettingsMessage.Value = UiText.Get("settings.diagnostics.copied");
    }
}
