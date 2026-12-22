using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    private TextBlock? chatCacheUsageLabel;
    internal FrameworkElement ChatCacheStatistics()
    {
        chatCacheUsageLabel = new TextBlock().Text(UiText.Get("settings.chats.cacheLimits")).FontSize(13).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap);
        app.Run(RefreshChatCacheStatisticsAsync);
        return chatCacheUsageLabel;
    }
    internal async Task RefreshChatCacheStatisticsAsync()
    {
        await Data.EnsureAccountAsync(); var account = Data.AccountId; var label = chatCacheUsageLabel;
        var history = Data.History == null ? 0 : await Data.History.SizeAsync();
        var media = chatMedia.DiskCache == null ? 0 : await chatMedia.DiskCache.SizeAsync();
        if (account == Data.AccountId && !app.Disposed() && label != null) label.Text = UiText.Format("settings.chats.cacheUsage", shell.Bytes(history), shell.Bytes(media));
    }
    internal Task ClearChatDiskCacheAsync(bool media) => shell.SettingsOperation(async () =>
    {
        await Data.EnsureAccountAsync(); var account = Data.AccountId;
        if (media) { if (chatMedia.DiskCache != null) await chatMedia.DiskCache.ClearAsync(); ClearChatMemoryCache(); }
        else { if (Data.History != null) await Data.History.ClearAsync(); Data.ThreadCache.Clear(); chatReplyLookups.Clear(); }
        if (account != Data.AccountId) return UiText.Get("account.status.changed");
        await RefreshChatCacheStatisticsAsync();
        return media ? UiText.Get("chats.cache.attachmentsCleared") : UiText.Get("chats.cache.historyCleared");
    });
}
