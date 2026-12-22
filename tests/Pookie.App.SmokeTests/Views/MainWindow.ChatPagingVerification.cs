using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatAutomaticHistoryAsync(ChatFixtureTransport transport, ScrollViewer viewer)
    {
        transport.DelayOlder = true; transport.OlderReady = null;
        viewer.SetScrollOffsets(0, 0);
        await WaitForLikedLayoutAsync(() => transport.OlderReady != null && chats.Data.ThreadBusy);
        var canceled = transport.OlderReady;
        await chats.Data.SelectAsync(transport.Third);
        canceled!.TrySetResult();
        await WaitForLikedLayoutAsync(() => chats.Data.Recipient?.Id == transport.Third.Id && !chats.Data.ThreadBusy);
        if (chats.Data.WindowBusy || chats.Data.Messages.Count != 0)
            throw new InvalidOperationException("Switching chats retained a canceled history read or leaked the previous conversation.");
        transport.DelayOlder = true; transport.OlderReady = null;
        await chats.Data.SelectAsync(transport.Other);
        await WaitForLikedLayoutAsync(() => transport.OlderReady != null && chats.Data.ThreadBusy);
        var anchor = chats.ChatRows.Where(row => row.Bound && row.Message != null && row.Root.Bounds.Bottom > viewer.Bounds.Y + 1 &&
            row.Root.Bounds.Y < viewer.Bounds.Bottom).OrderBy(row => row.Root.Bounds.Y).First();
        var id = anchor.Message!.Id; var y = anchor.Bubble.Bounds.Y - viewer.Bounds.Y;
        // The second page is held until the automatic read is observed. No
        // pagination command, button click or fixed network delay triggers it.
        transport.OlderReady!.SetResult();
        await WaitForLikedLayoutAsync(() => chats.Data.Messages.Count == 35 && chats.Data.MessageCursor == null &&
            !chats.Data.ThreadBusy && !chats.Data.WindowBusy && chats.chatScroll.RestoreOffset == null);
        var restored = chats.ChatRows.FirstOrDefault(row => row.Bound && row.Message?.Id == id);
        if (restored == null || Math.Abs(restored.Bubble.Bounds.Y - viewer.Bounds.Y - y) > 1.5 ||
            chats.Data.Messages.Select(message => message.Id).Distinct().Count() != 35)
            throw new InvalidOperationException("Automatic chat history paging moved the reading anchor or duplicated messages.");
        var reads = transport.OlderReads;
        viewer.SetScrollOffsets(0, 0);
        await WaitForLoginFrameAsync(); await WaitForLoginFrameAsync();
        if (transport.OlderReads != reads)
            throw new InvalidOperationException("Exhausted chat history restarted its network cursor.");
        chats.RequestChatBottom();
        await WaitForLikedLayoutAsync(() => !chats.chatScroll.ToBottom && SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 10);
        Console.WriteLine("CHAT_AUTOMATIC_HISTORY_OK: first 30 messages page without a button; canceled reads stay with the previous chat; returning resumes automatic paging; delayed older page preserves the anchor, no duplicate rows or exhausted-cursor reads");
        await VerifyChatBoundedHistoryAsync(viewer);
    }

    private async Task VerifyChatBoundedHistoryAsync(ScrollViewer viewer)
    {
        var originals=chats.Data.Messages.ToArray();var originalHistory=chats.Data.History;var originalCursor=chats.Data.MessageCursor;
        var fixtures=Enumerable.Range(0,300).Select(index=>new ChatMessage("window-"+index,90,"Cached history "+index,DateTimeOffset.UnixEpoch.AddMinutes(index))).ToArray();
        await using var store=new ChatHistoryStore(new Storage.AppDataPaths(Path.Combine(dataPaths.Root,"PagingFixture-"+Guid.NewGuid().ToString("N"))),42);
        await store.SavePageAsync(42,90,new(fixtures,null));
        try
        {
            chats.Data.History=store;chats.Data.OlderCacheBoundary=null;
            chats.Data.Thread.Replace(fixtures.Skip(100), null, false);chats.RefreshChatTimeline();chats.RequestChatBottom();
            await WaitForLikedLayoutAsync(()=>!chats.chatScroll.ToBottom&&!chats.Data.WindowBusy&&SmoothScroll.Maximum(viewer)-viewer.VerticalOffset<10);
            viewer.SetScrollOffsets(0,0);Window.PerformLayout();
            var anchor=chats.ChatRows.Where(row=>row.Bound&&row.Message!=null&&row.Root.Bounds.Bottom>viewer.Bounds.Y+1&&row.Root.Bounds.Y<viewer.Bounds.Bottom).OrderBy(row=>row.Root.Bounds.Y).First();
            var id=anchor.Message!.Id;var y=anchor.Bubble.Bounds.Y-viewer.Bounds.Y;
            var trace=new List<string>();
            void Trace()=>trace.Add($"offset={viewer.VerticalOffset:F2}, restore={chats.chatScroll.AnchorId}, target={chats.chatScroll.AnchorY:F2}, bubble={chats.chatScroll.BubbleAnchor}, pass={chats.chatScroll.RestorePasses}, row={chats.ChatRows.FirstOrDefault(row=>row.Bound&&row.Message?.Id==id)?.Bubble.Bounds.Y-viewer.Bounds.Y:F2}");
            Window.FrameRendered+=Trace;
            try
            {
            await WaitForLikedLayoutAsync(()=>!chats.Data.WindowBusy&&chats.chatScroll.RestoreOffset==null&&chats.Data.Messages[0].Id=="window-0");
            }
            finally { Window.FrameRendered-=Trace; }
            var restored=chats.ChatRows.FirstOrDefault(row=>row.Bound&&row.Message?.Id==id);
            if(chats.Data.Messages.Count!=200||!chats.Data.WindowHasNewer||restored==null||Math.Abs(restored.Bubble.Bounds.Y-viewer.Bounds.Y-y)>1.5)
                throw new InvalidOperationException($"Cached older paging exceeded the 200-message window or moved its reading anchor: count={chats.Data.Messages.Count}, newer={chats.Data.WindowHasNewer}, id={id}, before={y:F2}, after={restored?.Bubble.Bounds.Y-viewer.Bounds.Y:F2}; {string.Join(';',trace.Take(24))}");
            viewer.SetScrollOffsets(0,SmoothScroll.Maximum(viewer));
            await WaitForLikedLayoutAsync(()=>!chats.Data.WindowBusy&&chats.chatScroll.RestoreOffset==null&&chats.Data.Messages[^1].Id=="window-299");
            if(chats.Data.Messages.Count!=200||chats.Data.WindowHasNewer)
                throw new InvalidOperationException("Automatic forward paging failed to restore the newer cached window.");
            Console.WriteLine("CHAT_BOUNDED_HISTORY_OK: 300 cached messages page automatically in both directions, 200-message cap and stable visible anchor");
        }
        finally
        {
            chats.Data.History=originalHistory;chats.Data.OlderCacheBoundary=null;
            chats.chatScroll.CancelRestoration();chats.Data.Thread.Replace(originals, originalCursor, false);
            chats.RefreshChatTimeline();chats.RequestChatBottom();
        }
        await WaitForLikedLayoutAsync(()=>!chats.chatScroll.ToBottom&&!chats.Data.WindowBusy);
        chats.RememberChatThread();
    }
}
