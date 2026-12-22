using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.App.Storage;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Applies chat settings and coordinates cache invalidation for the active account.</summary>
internal sealed class ChatPreferencesController(ChatPageContext app, ChatPageShell shell, ChatDataController Data,
    ChatMessageList Messages, ChatThreadController Thread, ChatScrollCoordinator Scroll, ChatComposerController Composer,
    ChatQuoteController Quotes, ChatMusicController Music, ChatEmojiController Emoji, ChatMediaController Attachments,
    ChatMediaPresenter MediaView, Func<ChatMediaHosting> hosting, Action cancelReads)
{
    internal void ClearVisualCache()
    {
        Quotes.Clear();
        Music.ClearCache();
        Composer.ClearMusicCache();
        Attachments.Cache.ClearDecoded();
        Data.ThreadCache.Clear(); Scroll.State.CancelRestoration();
    }

    private TextBlock? usageLabel;
    internal FrameworkElement BuildStatistics()
    {
        usageLabel = new TextBlock().Text(UiText.Get("settings.chats.cacheLimits")).FontSize(13).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap);
        app.Run(RefreshStatisticsAsync);
        return usageLabel;
    }

    internal async Task RefreshStatisticsAsync()
    {
        await Data.EnsureAccountAsync(); var account = Data.AccountId; var label = usageLabel;
        var history = Data.History == null ? 0 : await Data.History.SizeAsync();
        var media = hosting().DiskCache is { } cache ? await cache.SizeAsync() : 0;
        if (account == Data.AccountId && !app.Disposed() && label != null) label.Text = UiText.Format("settings.chats.cacheUsage", shell.Bytes(history), shell.Bytes(media));
    }

    internal Task ClearDiskCacheAsync(bool media) => shell.SettingsOperation(async () =>
    {
        await Data.EnsureAccountAsync(); var account = Data.AccountId;
        if (media) { if (hosting().DiskCache is { } cache) await cache.ClearAsync(); ClearMemoryCache(); }
        else { if (Data.History != null) await Data.History.ClearAsync(); Data.ThreadCache.Clear(); Quotes.Clear(); }
        if (account != Data.AccountId) return UiText.Get("account.status.changed");
        await RefreshStatisticsAsync();
        return media ? UiText.Get("chats.cache.attachmentsCleared") : UiText.Get("chats.cache.historyCleared");
    });

    internal void Apply(AppConfiguration before)
    {
        if (before.ChatSaveDrafts != app.Settings().ChatSaveDrafts)
            app.Run(Composer.ApplyDraftPreferenceAsync);
        if (before.ChatBackgroundRefresh != app.Settings().ChatBackgroundRefresh)
        {
            if (!Data.MayRefresh) Data.Polling.Cancel();
            Data.Polling.ResetDeadline();
        }
        if (before.ChatAutoLoad != app.Settings().ChatAutoLoad) Attachments.CancelAutomatic();
        if (before.KlipyEnabled != app.Settings().KlipyEnabled && !app.Settings().KlipyEnabled)
            Emoji.DisableGifs();
        if (before.ChatAnimateGifs != app.Settings().ChatAnimateGifs)
        {
            MediaView.StopAll();
            Emoji.RefreshAnimations();
        }
        if (before.ChatAutoPlayVideo != app.Settings().ChatAutoPlayVideo)
            foreach (var row in Messages.Rows)
                VisualTree.Visit(row.Attachments, child => { if (child is ChatVideoFrame frame) frame.RefreshAutoPlay(); });
        if (before.ChatAutoLoad != app.Settings().ChatAutoLoad || before.KlipyEnabled != app.Settings().KlipyEnabled ||
            before.ChatAnimateGifs != app.Settings().ChatAnimateGifs)
            MediaView.RefreshPreferences();
        Composer.Refresh();
    }

    internal void ClearMemoryCache()
    {
        cancelReads();
        MediaView.StopAll();
        Attachments.Clear(clearSummaries: true); ClearVisualCache();
        if (app.Page.Value == Page.Chats) Thread.Refresh();
    }

    internal void RefreshFavorites()
    {
        if (hosting().DiskCache is { } cache)
            app.Run(() => cache.SetPinnedAsync(Data.Workspace.Favorites.Select(f => ChatEnvelopeHosting.StorageCode(f.Message.Body)).Where(body => ChatMediaReference.Parse(body) != null).Distinct()));
    }
}
