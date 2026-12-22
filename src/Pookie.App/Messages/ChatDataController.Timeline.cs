namespace Pookie.App.Messages;

internal sealed partial class ChatDataController
{
    private TaskCompletionSource? windowIdle;
    private CancellationTokenSource? activeWindowRead;
    internal bool JumpingLatest { get; private set; }

    internal void RememberThread(double offset, bool bottom, string? anchor, double y)
    {
        if (Recipient == null || !ThreadLoaded) return;
        ThreadCache.Remember(Recipient.Id, Thread.Snapshot(offset, bottom, anchor, y));
        Workspace.Positions[Recipient.Id] = new(anchor, y, bottom);
        SaveWorkspace();
    }

    internal void CancelJump()
    {
        if (!JumpingLatest) return;
        JumpingLatest = false;
        ++TimelineNavigation;
        TimelineRead?.Cancel();
        activeWindowRead?.Cancel();
    }

    internal async Task ShiftWindowAsync(bool older, Func<(string Id, double Y, double Offset)?> readAnchor,
        Action<(string Id, double Y, double Offset)?> present, Action invalidate)
    {
        if (ThreadBusy || WindowBusy || Recipient == null || Messages.Count == 0) return;
        var store = History;
        var revision = Revision;
        var peer = Recipient.Id;
        WindowBusy = true;
        var first = Messages[0].Id;
        var count = Messages.Count;
        var cursor = MessageCursor;
        var navigation = TimelineNavigation;
        bool Obsolete() => revision != Revision || History != store || navigation != TimelineNavigation;
        var idle = windowIdle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var windowRead = CancellationTokenSource.CreateLinkedTokenSource(ReadToken());
        activeWindowRead = windowRead;
        try
        {
            var segment = store == null || older && OlderCacheBoundary == first ? [] :
                older ? await store.BeforeAsync(peer, Messages[0], 100, windowRead.Token) : await store.AfterAsync(peer, Messages[^1], 100, windowRead.Token);
            if (Obsolete()) return;
            if (segment.Length == 0)
            {
                if (older) { OlderCacheBoundary = first; await RefreshThreadAsync(older: true); }
                else Thread.ReachedLatest();
                return;
            }
            var anchor = readAnchor();
            var window = Thread.Shift(segment, older, anchor?.Id);
            var newer = (await store!.AfterAsync(peer, window[^1], 1, windowRead.Token)).Length > 0;
            if (Obsolete()) return;
            // A background search may have filled the remaining server ranges.
            // Keep paging from the cache instead of reusing the old network cursor.
            var coverage = await store.LoadWindowAsync(peer, limit: 1, token: windowRead.Token);
            if (Obsolete()) return;
            var reactions = await store.ReactionsAsync(peer, window.Select(m => m.Id), windowRead.Token);
            if (Obsolete()) return;
            // Do not start restoring against the old item source while the
            // metadata reads are still in flight: painted frames would finish
            // that restoration before the new window had even been installed.
            if (Messages.Count != count || Messages[0].Id != first) return;
            anchor = readAnchor() ?? anchor;
            if (anchor is { } currentAnchor && !window.Any(message => message.Id == currentAnchor.Id)) return;
            Thread.Replace(window, coverage.Cursor, newer);
            Thread.Reactions = reactions;
            present(anchor);
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (ReferenceEquals(activeWindowRead, windowRead)) activeWindowRead = null;
            idle.TrySetResult();
            if (ReferenceEquals(windowIdle, idle)) windowIdle = null;
            if (revision == Revision)
            {
                WindowBusy = false;
                if (count != Messages.Count || first != Messages[0].Id || cursor != MessageCursor)
                    invalidate();
                else if (older && MessageCursor != null) OlderRetryAfter = DateTimeOffset.UtcNow.AddSeconds(5);
            }
        }
    }

    internal async Task ShowLatestAsync(Action requestBottom, Action cancelRestore, Action present)
    {
        var navigation = ++TimelineNavigation;
        var revision = Revision;
        var peer = Recipient?.Id;
        JumpingLatest = true;
        TimelineRead?.Cancel(); activeWindowRead?.Cancel();
        bool Current() => !app.Disposed() && Revision == revision && Recipient?.Id == peer &&
            TimelineNavigation == navigation;
        try
        {
            if (!WindowHasNewer) requestBottom();
            // Let an older read retire without applying its stale window. Do not
            // overlap two mutations of the bounded 200-message source.
            await Task.WhenAll(ThreadIdle?.Task ?? Task.CompletedTask, windowIdle?.Task ?? Task.CompletedTask);
            if (!Current()) return;
            if (WindowHasNewer && History is { } store && peer is { } recipient)
            {
                var window = await store.LoadWindowAsync(recipient, token: ReadToken());
                var reactions = await store.ReactionsAsync(recipient, window.Messages.Select(m => m.Id), ReadToken());
                if (!Current()) return;
                cancelRestore();
                Thread.Replace(window.Messages, window.Cursor, false);
                Thread.Reactions = reactions;
                present();
            }
            requestBottom();
            await RefreshThreadAsync();
        }
        finally { if (navigation == TimelineNavigation) JumpingLatest = false; }
    }
}
