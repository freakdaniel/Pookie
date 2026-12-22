using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.App.Storage;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    internal void ApplyChatPreferences(AppConfiguration before)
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
            foreach (var row in ChatRows)
                VisualTree.Visit(row.Attachments, child => { if (child is ChatVideoFrame frame) frame.RefreshAutoPlay(); });
        if (before.ChatAutoLoad != app.Settings().ChatAutoLoad || before.KlipyEnabled != app.Settings().KlipyEnabled ||
            before.ChatAnimateGifs != app.Settings().ChatAnimateGifs)
            MediaView.RefreshPreferences();
        Composer.Refresh();
    }

    internal void ClearChatMemoryCache()
    {
        CancelChatReads();
        MediaView.StopAll();
        Attachments.Clear(clearSummaries: true); ClearChatVisualCache();
        if (app.Page.Value == Page.Chats) RefreshChatTimeline();
    }
}
