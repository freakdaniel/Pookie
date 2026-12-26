using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.Logging;

namespace Pookie.App;

internal sealed partial class SettingsPage
{
    private StackPanel GeneralSettingsView() => SettingsGroups(
        SettingsGroup(UiText.Get("settings.connections"),
            SettingsValue("SoundCloud", UiText.Get("settings.account.description"),
                () => Ui.Runtime.Demo ? UiText.Get("demo.mode") : Ui.Identity.SignedIn.Value ? Ui.Identity.ProfileName.Value : UiText.Get("auth.status.signedOut")),
            SettingsAction(UiText.Get("account.soundcloud"), UiText.Get("account.signOut.settingsDescription"), UiText.Get("account.signOut"),
                () => Ui.Runtime.Run(() => SettingsOperationAsync(async () =>
                {
                    var account = Ui.Identity.User?.Id;
                    if (!await WindowFeedback.ConfirmAsync(UiText.Get("account.signOut.confirmation"), detail: UiText.Get("account.signOut.description"), owner: Ui.Runtime.Window)) return "";
                    if (Ui.Identity.User?.Id != account) return UiText.Get("account.retryAfterChange");
                    await Ui.LogoutAsync(); return UiText.Get("account.status.sessionEnded");
                })), () => Ui.Identity.SignedIn.Value && !Ui.Runtime.Demo),
            SettingsToggle("discord", UiText.Get("settings.discord.showMusic"), UiText.Get("settings.discord.description"),
                () => Ui.PlaybackState.DiscordEnabled.Value, value => { Ui.PlaybackState.DiscordEnabled.Value = value; Ui.PlaybackState.Presence?.Enabled = value; }),
            SettingsToggle("system_media", UiText.Get("settings.playback.systemControls"), UiText.Get("settings.playback.systemControlsDescription"),
                () => Ui.Options.Preferences.SystemMediaEnabled, value => Ui.UpdatePreferences(p => p with { SystemMediaEnabled = value }))),
        SettingsGroup(UiText.Get("settings.interface.title"),
            SettingsChoiceWithContent("language", UiText.Get("settings.language.label"), "",
                () => Ui.Options.Preferences.InterfaceLanguage, value => Ui.UpdatePreferences(p => p with { InterfaceLanguage = value }), LanguageOption,
                [(UiText.Get("settings.language.system"), ""), .. UiText.Choices])),
        SettingsGroup(UiText.Get("settings.startup.heading"),
            SettingsChoice("startup", UiText.Get("settings.startup.page"), UiText.Get("settings.startup.pageDescription"),
                () => Ui.Options.Preferences.StartupPage, value => Ui.UpdatePreferences(p => p with { StartupPage = value }),
                (UiText.Get("header.home"), "home"), (UiText.Get("header.library"), "library")),
            SettingsToggle("remember_window_size", UiText.Get("settings.startup.rememberWindowSize"), UiText.Get("settings.startup.rememberWindowSizeDescription"),
                () => Ui.Options.Preferences.RememberWindowSize, value => Ui.UpdatePreferences(p => p with { RememberWindowSize = value }))));

    private static FrameworkElement LanguageOption(string title, string language)
    {
        var country = language switch { "en-US" => "us", "sv" => "se", _ => language };
        FrameworkElement icon = language.Length == 0 ? Icons.View("globe", 18, TrackButtons.OnSurface).Center() :
            new Border().Width(22).Height(16).CornerRadius(3).ClipToBounds().BorderThickness(0)
                .Child(new Image { Source = Icons.CountryFlag(country), VectorCacheMode = ImageVectorCacheMode.Direct }
                    .StretchMode(Stretch.UniformToFill));
        return new Grid().Columns("22,*").Rows("*").Spacing(9).Children(icon.Center(),
            new TextBlock().Text(title).FontSize(14).TextTrimming(TextTrimming.CharacterEllipsis).CenterVertical().Column(1));
    }

    private StackPanel InterfaceSettingsView() => SettingsGroups(
        SettingsGroup(UiText.Get("settings.libraryAndSearch"),
            SettingsChoice("likes", UiText.Get("settings.library.likedTrackLayout"), UiText.Get("settings.library.layoutDescription"),
                () => Ui.LibraryView.State.LikesMode.Value, value => Ui.LibraryView.State.LikesMode.Value = value, (UiText.Get("library.layout.square"), TrackViewMode.Cards),
                (UiText.Get("library.layout.waveform"), TrackViewMode.Waveform), (UiText.Get("library.layout.list"), TrackViewMode.List)),
            SettingsToggle("search_section", UiText.Get("settings.search.rememberCategory"), UiText.Get("settings.search.rememberCategoryDescription"),
                () => Ui.Options.Preferences.RememberSearchSection, value => Ui.UpdatePreferences(p => p with { RememberSearchSection = value })),
            SettingsToggle("smooth_scroll", UiText.Get("settings.interface.smoothScroll"), UiText.Get("settings.interface.smoothScrollDescription"),
                () => Ui.Options.Preferences.SmoothScrolling, value => Ui.UpdatePreferences(p => p with { SmoothScrolling = value }))),
        SettingsGroup(UiText.Get("settings.trackPage"),
            SettingsToggle("comment_markers", UiText.Get("settings.comments.waveformMarkers"), UiText.Get("settings.comments.markerDescription"),
                () => Ui.Options.Preferences.ShowCommentMarkers, value => Ui.UpdatePreferences(p => p with { ShowCommentMarkers = value })),
            SettingsChoice("comment_sort", UiText.Get("settings.comments.sortDefault"), UiText.Get("settings.comments.sortDescription"),
                () => Ui.Options.Preferences.CommentSort, value => Ui.UpdatePreferences(p => p with { CommentSort = value }),
                (UiText.Get("comments.sort.newest"), "NEWEST"), (UiText.Get("comments.sort.oldest"), "OLDEST"), (UiText.Get("comments.sort.trackTime"), "TIMESTAMP"))));

    private StackPanel PlaybackSettingsView() => SettingsGroups(
        SettingsGroup(UiText.Get("chats.media.music"),
            SettingsChoice("maximum_volume", UiText.Get("settings.volume.maximum"), UiText.Get("settings.volume.maximumDescription"),
                () => Ui.Options.Preferences.MaximumVolume, value => Ui.UpdatePreferences(p => p with { MaximumVolume = value }),
                ("100%", 100), ("150%", 150), ("200%", 200)),
            SettingsToggle("restore_last_track", UiText.Get("settings.playback.restoreLastTrack"), UiText.Get("settings.playback.restoreDescription"),
                () => Ui.Options.Preferences.RestoreLastTrack, value => Ui.UpdatePreferences(p => p with { RestoreLastTrack = value })),
            SettingsToggle("auto_continue", UiText.Get("settings.playback.autoContinue"), UiText.Get("settings.playback.autoContinueDescription"),
                () => Ui.Options.Preferences.AutoContinue, value => Ui.UpdatePreferences(p => p with { AutoContinue = value })),
            SettingsToggle("normalization", UiText.Get("settings.playback.normalizeVolume"), UiText.Get("settings.playback.normalizeDescription"),
                () => Ui.Options.Preferences.NormalizeVolume, value => Ui.UpdatePreferences(p => p with { NormalizeVolume = value }))),
        SettingsGroup(UiText.Get("lyrics.title"),
            SettingsToggle("lyrics", UiText.Get("settings.lyrics.find"), UiText.Get("settings.lyrics.providerDescription"),
                () => Ui.Options.Preferences.LyricsEnabled, value => Ui.UpdatePreferences(p => p with { LyricsEnabled = value })),
            SettingsToggle("lyrics_follow", UiText.Get("settings.lyrics.autoScroll"), UiText.Get("settings.lyrics.autoScrollDescription"),
                () => Ui.Options.Preferences.LyricsAutoScroll, value => Ui.UpdatePreferences(p => p with { LyricsAutoScroll = value }))));

    private StackPanel ChatSettingsView() => SettingsGroups(
        SettingsGroup(UiText.Get("header.messages"),
            SettingsAction(UiText.Get("settings.chats.sendShortcut"), UiText.Get("settings.chats.sendShortcutDescription"), UiText.Get("settings.shortcuts.title"),
                () => Ui.Runtime.Run(() => ShowSettingsAsync(SettingsSection.Shortcuts))),
            SettingsToggle("chat_drafts", UiText.Get("settings.chats.saveDrafts"), UiText.Get("settings.chats.draftsDescription"),
                () => Ui.Options.Preferences.ChatSaveDrafts, value => Ui.UpdatePreferences(p => p with { ChatSaveDrafts = value })),
            SettingsToggle("chat_background", UiText.Get("settings.chats.backgroundRefresh"), UiText.Get("settings.chats.backgroundRefreshDescription"),
                () => Ui.Options.Preferences.ChatBackgroundRefresh, value => Ui.UpdatePreferences(p => p with { ChatBackgroundRefresh = value }))),
        SettingsGroup(UiText.Get("chats.attachments.label"),
            SettingsChoice("chat_download", UiText.Get("settings.chats.downloadIncoming"), UiText.Get("settings.chats.autoDownloadDescription"),
                () => Ui.Options.Preferences.ChatAutoLoad, value => Ui.UpdatePreferences(p => p with { ChatAutoLoad = value }), (UiText.Get("settings.choice.automatic"), true), (UiText.Get("settings.chats.onClick"), false)),
            SettingsToggle("chat_gifs", UiText.Get("settings.chats.animateGifs"), UiText.Get("settings.chats.gifAnimationDescription"),
                () => Ui.Options.Preferences.ChatAnimateGifs, value => Ui.UpdatePreferences(p => p with { ChatAnimateGifs = value })),
            SettingsToggle("chat_video", UiText.Get("settings.chats.autoplayVideos"), UiText.Get("settings.chats.videoPreviewDescription"),
                () => Ui.Options.Preferences.ChatAutoPlayVideo, value => Ui.UpdatePreferences(p => p with { ChatAutoPlayVideo = value })),
            SettingsToggle("klipy", UiText.Get("settings.chats.gifSearch"), UiText.Get("settings.chats.gifProviderDescription"),
                () => Ui.Options.Preferences.KlipyEnabled, value => Ui.UpdatePreferences(p => p with { KlipyEnabled = value })),
            new TextBlock().Text(UiText.Get("settings.chats.attachmentHostingDescription"))
                .FontSize(13).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap).Margin(0, 14)),
        SettingsGroup(UiText.Get("settings.chats.extensions"),
            new TextBlock().Text(UiText.Get("settings.chats.compatibilityDescription")).FontSize(13).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap)),
        SettingsGroup(UiText.Get("settings.chats.cache"),
            Ui.ChatPreferences().BuildStatistics(),
            SettingsAction(UiText.Get("settings.history.title"), UiText.Get("settings.chats.clearHistoryDescription"), UiText.Get("history.clear"),()=>Ui.Runtime.Run(()=>Ui.ChatPreferences().ClearDiskCacheAsync(false)),()=>Ui.Identity.User!=null&&!Ui.Runtime.Demo),
            SettingsAction(UiText.Get("chats.attachments.fileFilter"), UiText.Get("settings.chats.encryptedCopies"), UiText.Get("chats.cache.clearMedia"),()=>Ui.Runtime.Run(()=>Ui.ChatPreferences().ClearDiskCacheAsync(true)),()=>Ui.Identity.User!=null&&!Ui.Runtime.Demo)),
        SettingsGroup(UiText.Get("settings.data.local"),
            SettingsAction(UiText.Get("settings.chats.deleteDrafts"), UiText.Get("settings.chats.clearDraftsDescription"), UiText.Get("settings.chats.deleteDrafts"),
                () => Ui.Runtime.Run(() => ConfirmChatClearAsync(drafts: true)), () => Ui.Identity.User != null && !Ui.Runtime.Demo),
            SettingsAction(UiText.Get("settings.chats.clearTemporary"), UiText.Get("settings.chats.clearTemporaryDescription"), UiText.Get("common.clear"),
                () => Ui.Runtime.Run(() => ConfirmChatClearAsync(drafts: false)))));

    private StackPanel DataSettingsView()
    {
        SettingsCacheUsage = new CacheUsageView();
        return SettingsGroups(
            SettingsGroup("",
                SettingsCacheUsage,
                SettingsAction(UiText.Get("cache.content.description"), UiText.Get("settings.cache.clearDescription"), UiText.Get("cache.clear"),
                    () => Ui.Runtime.Run(ClearSettingsCacheAsync))),
            SettingsGroup(UiText.Get("history.listening.title"),
                SettingsToggle("soundcloud_history", UiText.Get("settings.history.sendActivity"), UiText.Get("settings.history.activityDescription"),
                    () => Ui.Options.Preferences.SendPlaybackHistory, value => Ui.UpdatePreferences(p => p with { SendPlaybackHistory = value }))),
            SettingsGroup(UiText.Get("settings.diagnostics.folders"),
                SettingsAction(UiText.Get("settings.data.appData"), UiText.Get("settings.data.description"), UiText.Get("files.openFolder"), () => OpenSettingsPath(Ui.Runtime.DataPaths.Root)),
                SettingsAction(UiText.Get("settings.diagnostics.logs"), UiText.Get("settings.diagnostics.logsDescription"), UiText.Get("files.openFolder"), () => OpenSettingsPath(AppLog.DirectoryPath ?? Path.Combine(Ui.Runtime.DataPaths.Root, "Logs"))),
                SettingsAction(UiText.Get("settings.diagnostics.reportDetails"), UiText.Get("settings.diagnostics.reportDescription"), UiText.Get("clipboard.action.copy"), CopySettingsDiagnostics)),
            SettingsGroup(UiText.Get("settings.preferences"),
                SettingsAction(UiText.Get("settings.reset.appAction"), UiText.Get("settings.reset.summary"), UiText.Get("settings.reset.action"),
                    () => Ui.Runtime.Run(ResetSettingsAsync))));
    }

    private StackPanel AboutSettingsView() => SettingsGroups(
        SettingsGroup("Pookie",
            SettingsValue(UiText.Get("common.version"), UiText.Get("settings.about.tagline"), () => PookieVersion.Display),
            SettingsValue(UiText.Get("settings.about.platform"), "", () => System.Runtime.InteropServices.RuntimeInformation.OSDescription),
            SettingsValue(UiText.Get("common.audio"), UiText.Get("settings.playback.outputDeviceDescription"), () => Ui.PlaybackState.AudioStatus.Value),
            SettingsAction(UiText.Get("settings.about.sourceCode"), "github.com/freakdaniel/Pookie", UiText.Get("settings.about.openProject"), () => OpenSettingsUrl("https://github.com/freakdaniel/Pookie"), externalLink: true)),
        SettingsGroup(UiText.Get("settings.about.credits"),
            SettingsAction(UiText.Get("settings.about.illustrations"), "Icons8", UiText.Get("links.openWebsite"), Ui.OpenIllustrationCredits, externalLink: true),
            SettingsAction(UiText.Get("chats.emoji.label"), UiText.Get("credits.emoji.source"), UiText.Get("settings.about.openProject"), () => OpenSettingsUrl("https://github.com/samuelngs/apple-emoji-ttf"), externalLink: true),
            SettingsAction(UiText.Get("settings.about.componentLicenses"), UiText.Get("settings.about.licensesDescription"), UiText.Get("files.openFolder"),
                () => OpenSettingsPath(Path.Combine(AppContext.BaseDirectory, "licenses")))));
}
