using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    private void RefreshChatFavoriteMedia()
    {
        if (chatMedia.DiskCache is { } cache)
            app.Run(() => cache.SetPinnedAsync(Data.Workspace.Favorites.Select(f => ChatEnvelopeHosting.StorageCode(f.Message.Body)).Where(body => ChatMediaReference.Parse(body) != null).Distinct()));
    }

    internal (string Id, double Y, double Offset)? ReadChatReadingAnchor(ScrollViewer? viewer)
    {
        if (viewer == null) return null;
        var anchor = ChatRows.Where(r => r.Bound && r.Message != null && r.Root.Bounds.Bottom > viewer.Bounds.Y + 1 &&
            r.Root.Bounds.Y < viewer.Bounds.Bottom).OrderBy(r => r.Root.Bounds.Y).FirstOrDefault();
        if (anchor == null) return null;
        return (anchor.Message!.Id, anchor.Bubble.Bounds.Y - viewer.Bounds.Y, viewer.VerticalOffset);
    }

    internal bool CaptureChatReadingAnchor(ScrollViewer? viewer)
    {
        if (ReadChatReadingAnchor(viewer) is not { } anchor) return false;
        RestoreChatReadingAnchor(anchor); return true;
    }

    private void RestoreChatReadingAnchor((string Id, double Y, double Offset) anchor)
    {
        // Prepending can remove this row's date badge. Anchor the bubble itself
        // so the text stays put even when that decoration changes height.
        chatScroll.Restore(anchor.Id, anchor.Y, anchor.Offset, bubble: true);
    }

    private Task ShiftChatWindowAsync(bool older) => Data.ShiftWindowAsync(older,
        readAnchor: () => ReadChatReadingAnchor(chatMessagesView.FindVisualChild<ScrollViewer>() as ScrollViewer),
        present: anchor =>
        {
            if (anchor is { } reading) RestoreChatReadingAnchor(reading);
            RefreshChatTimeline();
            if (chatScroll.AnchorId != null)
            {
                var index = chatMessageItems.ToList().FindIndex(m => m.Id == chatScroll.AnchorId);
                if (index >= 0) chatMessagesView.ScrollIntoView(index);
            }
            app.Window().PerformLayout();
            RememberChatThread();
        },
        invalidate: () =>
        {
            chatPresentationDirty = true;
            chatViewport.InvalidateVisual();
        });

    private Task ShowLatestChatAsync() => Data.ShowLatestAsync(
        requestBottom: () => RequestChatBottom(animate: true),
        cancelRestore: chatScroll.CancelRestoration,
        present: () =>
        {
            RefreshChatTimeline();
            app.Window().PerformLayout();
        });
}
