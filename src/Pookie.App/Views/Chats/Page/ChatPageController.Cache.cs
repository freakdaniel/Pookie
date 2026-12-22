using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    internal void RememberChatThread()
    {
        if (Data.Recipient == null || !Data.ThreadLoaded) return;
        var viewer = chatMessagesView.FindVisualChild<ScrollViewer>() as ScrollViewer;
        var anchor = viewer == null ? null : ChatRows.Where(r => r.Bound && r.Message != null && r.Root.Bounds.Bottom > viewer.Bounds.Y + 1 && r.Root.Bounds.Y < viewer.Bounds.Bottom)
            .OrderBy(r => r.Root.Bounds.Y).FirstOrDefault();
        var y = anchor == null || viewer == null ? 0 : anchor.Root.Bounds.Y - viewer.Bounds.Y;
        var bottom = ChatIsAtBottom();
        Data.RememberThread(chatScroll.RestoreOffset ?? viewer?.VerticalOffset ?? 0, bottom, anchor?.Message?.Id, y);
    }

    private void ClearChatVisualCache()
    {
        chatReplyLookups.Clear();
        Music.ClearCache();
        Composer.ClearMusicCache();
        Attachments.Cache.ClearDecoded();
        Data.ThreadCache.Clear(); chatScroll.CancelRestoration();
    }
}
