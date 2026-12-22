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
        await WaitForLikedLayoutAsync(() => transport.OlderReady != null && _chat.Page.Data.ThreadBusy);
        var canceled = transport.OlderReady;
        await _chat.Page.Data.SelectAsync(transport.Third);
        canceled!.TrySetResult();
        await WaitForLikedLayoutAsync(() => _chat.Page.Data.Recipient?.Id == transport.Third.Id && !_chat.Page.Data.ThreadBusy);
        if (_chat.Page.Data.WindowBusy || _chat.Page.Data.Messages.Count != 0)
            throw new InvalidOperationException("Switching chats retained a canceled history read or leaked the previous conversation.");
        transport.DelayOlder = true; transport.OlderReady = null;
        await _chat.Page.Data.SelectAsync(transport.Other);
        await WaitForLikedLayoutAsync(() => transport.OlderReady != null && _chat.Page.Data.ThreadBusy);
        var anchor = _chat.Page.Messages.Rows.Where(row => row.Bound && row.Message != null && row.Root.Bounds.Bottom > viewer.Bounds.Y + 1 &&
            row.Root.Bounds.Y < viewer.Bounds.Bottom).OrderBy(row => row.Root.Bounds.Y).First();
        var id = anchor.Message!.Id; var y = anchor.Bubble.Bounds.Y - viewer.Bounds.Y;
        // The second page is held until the automatic read is observed. No
        // pagination command, button click or fixed network delay triggers it.
        transport.OlderReady!.SetResult();
        await WaitForLikedLayoutAsync(() => _chat.Page.Data.Messages.Count == 35 && _chat.Page.Data.MessageCursor == null &&
            !_chat.Page.Data.ThreadBusy && !_chat.Page.Data.WindowBusy && _chat.Page.Scroll.State.RestoreOffset == null);
        var restored = _chat.Page.Messages.Rows.FirstOrDefault(row => row.Bound && row.Message?.Id == id);
        if (restored == null || Math.Abs(restored.Bubble.Bounds.Y - viewer.Bounds.Y - y) > 1.5 ||
            _chat.Page.Data.Messages.Select(message => message.Id).Distinct().Count() != 35)
            throw new InvalidOperationException("Automatic chat history paging moved the reading anchor or duplicated messages.");
        var reads = transport.OlderReads;
        viewer.SetScrollOffsets(0, 0);
        await WaitForLoginFrameAsync(); await WaitForLoginFrameAsync();
        if (transport.OlderReads != reads)
            throw new InvalidOperationException("Exhausted chat history restarted its network cursor.");
        _chat.Page.Scroll.RequestBottom();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Scroll.State.ToBottom && SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 10);
        Console.WriteLine("CHAT_AUTOMATIC_HISTORY_OK: first 30 messages page without a button; canceled reads stay with the previous chat; returning resumes automatic paging; delayed older page preserves the anchor, no duplicate rows or exhausted-cursor reads");
        await VerifyChatBoundedHistoryAsync(viewer);
    }

    private async Task VerifyChatBoundedHistoryAsync(ScrollViewer viewer)
    {
        var originals=_chat.Page.Data.Messages.ToArray();var originalHistory=_chat.Page.Data.History;var originalCursor=_chat.Page.Data.MessageCursor;
        var fixtures=Enumerable.Range(0,300).Select(index=>new ChatMessage("window-"+index,90,"Cached history "+index,DateTimeOffset.UnixEpoch.AddMinutes(index))).ToArray();
        await using var store=new ChatHistoryStore(new Storage.AppDataPaths(Path.Combine(_runtime.DataPaths.Root,"PagingFixture-"+Guid.NewGuid().ToString("N"))),42);
        await store.SavePageAsync(42,90,new(fixtures,null));
        try
        {
            _chat.Page.Data.History=store;_chat.Page.Data.OlderCacheBoundary=null;
            _chat.Page.Data.Thread.Replace(fixtures.Skip(100), null, false);_chat.Page.Thread.Refresh();_chat.Page.Scroll.RequestBottom();
            await WaitForLikedLayoutAsync(()=>!_chat.Page.Scroll.State.ToBottom&&!_chat.Page.Data.WindowBusy&&SmoothScroll.Maximum(viewer)-viewer.VerticalOffset<10);
            viewer.SetScrollOffsets(0,0);Window.PerformLayout();
            var anchor=_chat.Page.Messages.Rows.Where(row=>row.Bound&&row.Message!=null&&row.Root.Bounds.Bottom>viewer.Bounds.Y+1&&row.Root.Bounds.Y<viewer.Bounds.Bottom).OrderBy(row=>row.Root.Bounds.Y).First();
            var id=anchor.Message!.Id;var y=anchor.Bubble.Bounds.Y-viewer.Bounds.Y;
            var trace=new List<string>();
            void Trace()=>trace.Add($"offset={viewer.VerticalOffset:F2}, restore={_chat.Page.Scroll.State.AnchorId}, target={_chat.Page.Scroll.State.AnchorY:F2}, bubble={_chat.Page.Scroll.State.BubbleAnchor}, pass={_chat.Page.Scroll.State.RestorePasses}, row={_chat.Page.Messages.Rows.FirstOrDefault(row=>row.Bound&&row.Message?.Id==id)?.Bubble.Bounds.Y-viewer.Bounds.Y:F2}");
            Window.FrameRendered+=Trace;
            try
            {
            await WaitForLikedLayoutAsync(()=>!_chat.Page.Data.WindowBusy&&_chat.Page.Scroll.State.RestoreOffset==null&&_chat.Page.Data.Messages[0].Id=="window-0");
            }
            finally { Window.FrameRendered-=Trace; }
            var restored=_chat.Page.Messages.Rows.FirstOrDefault(row=>row.Bound&&row.Message?.Id==id);
            if(_chat.Page.Data.Messages.Count!=200||!_chat.Page.Data.WindowHasNewer||restored==null||Math.Abs(restored.Bubble.Bounds.Y-viewer.Bounds.Y-y)>1.5)
                throw new InvalidOperationException($"Cached older paging exceeded the 200-message window or moved its reading anchor: count={_chat.Page.Data.Messages.Count}, newer={_chat.Page.Data.WindowHasNewer}, id={id}, before={y:F2}, after={restored?.Bubble.Bounds.Y-viewer.Bounds.Y:F2}; {string.Join(';',trace.Take(24))}");
            viewer.SetScrollOffsets(0,SmoothScroll.Maximum(viewer));
            await WaitForLikedLayoutAsync(()=>!_chat.Page.Data.WindowBusy&&_chat.Page.Scroll.State.RestoreOffset==null&&_chat.Page.Data.Messages[^1].Id=="window-299");
            if(_chat.Page.Data.Messages.Count!=200||_chat.Page.Data.WindowHasNewer)
                throw new InvalidOperationException("Automatic forward paging failed to restore the newer cached window.");
            Console.WriteLine("CHAT_BOUNDED_HISTORY_OK: 300 cached messages page automatically in both directions, 200-message cap and stable visible anchor");
        }
        finally
        {
            _chat.Page.Data.History=originalHistory;_chat.Page.Data.OlderCacheBoundary=null;
            _chat.Page.Scroll.State.CancelRestoration();_chat.Page.Data.Thread.Replace(originals, originalCursor, false);
            _chat.Page.Thread.Refresh();_chat.Page.Scroll.RequestBottom();
        }
        await WaitForLikedLayoutAsync(()=>!_chat.Page.Scroll.State.ToBottom&&!_chat.Page.Data.WindowBusy);
        _chat.Page.Scroll.Remember();
    }
}
