using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatCachingAsync(ChatFixtureTransport transport, ChatFixtureMediaHandler media)
    {
        byte[] photo;
        using (var resource = typeof(MainWindow).Assembly.GetManifestResourceStream("Pookie.TestFixtures.Media.chat-4k.jpg")!)
        using (var output = new MemoryStream()) { resource.CopyTo(output); photo = output.ToArray(); }
        var legacy = media.Add(new(90, 42, "Старое фото", [new("legacy.jpg", "image/jpeg", photo)]), legacy: true);
        media.DelayDownload = true; media.DownloadReady = null;
        transport.AddIncoming(legacy); await _chat.Page.Data.RefreshAsync();
        await WaitForLikedLayoutAsync(() => media.DownloadReady != null && _chat.Page.Messages.Rows.Any(r => r.Message?.Body == legacy &&
            r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Skeleton.Running: true, ActualHeight: > 0 }));
        var row = _chat.Page.Messages.Rows.First(r => r.Message?.Body == legacy);
        var skeleton = (ChatPhotoFrame)row.Attachments.FindVisualChild<ChatPhotoFrame>()!;
        if (skeleton.IntrinsicSize != new Size(240, 180) || row.Attachments.FindVisualChild<TextBlock>() != null)
            throw new InvalidOperationException("Unknown legacy media did not reserve a medium skeleton.");
        var before = row.Bubble.ActualWidth;
        CaptureUiPreview("chats-legacy-skeleton");
        // A busy dispatcher can resume a polling timer after the intermediate
        // frames have already been drawn. Sample the frames from the start.
        var widths = new List<double>();
        void SampleResize()
        {
            if (row.Content.IsResizing) widths.Add(row.Bubble.ActualWidth);
        }
        Window.FrameRendered += SampleResize;
        try
        {
            media.DownloadReady!.SetResult();
            await WaitForLikedLayoutAsync(() => !row.Content.IsResizing &&
                row.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null });
        }
        finally { Window.FrameRendered -= SampleResize; }
        if (!widths.Any(width => width > Math.Min(before, row.Bubble.ActualWidth) + 1 && width < Math.Max(before, row.Bubble.ActualWidth) - 1))
            throw new InvalidOperationException($"Legacy media size snapped instead of interpolating: {before} -> {row.Bubble.ActualWidth}, frames=[{string.Join(", ", widths)}].");
        CaptureUiPreview("chats-legacy-loaded");
        var viewer = (ScrollViewer)_chat.Page.Messages.Control.FindVisualChild<ScrollViewer>()!;
        await WaitForLikedLayoutAsync(() => !_chat.Page.Scroll.State.ToBottom);
        var source = ((ChatPhotoFrame)row.Attachments.FindVisualChild<ChatPhotoFrame>()!).Picture.Source;
        // Evict original files while their decoded display remains cached.
        for (var index = 0; index < 17; index++) _chat.Page.Attachments.Cache.Store("eviction-fixture-" + index, new(90, 42, "", [new("file.bin", "application/octet-stream", [1])]));
        if (!ReferenceEquals(source, ((ChatPhotoFrame)row.Attachments.FindVisualChild<ChatPhotoFrame>()!).Picture.Source))
            throw new InvalidOperationException("Original-file cache eviction tore down a visible image.");
        var downloads = media.Downloads;
        var messages = _chat.Page.Data.Messages.Select(m => m.Id).ToArray();
        viewer.SetScrollOffsets(0, Math.Max(0, SmoothScroll.Maximum(viewer) - 180));
        await WaitForLoginFrameAsync();
        var savedAnchor = _chat.Page.Messages.Rows.Where(r => r.Bound && r.Message != null && r.Root.Bounds.Bottom > viewer.Bounds.Y + 1 && r.Root.Bounds.Y < viewer.Bounds.Bottom)
            .OrderBy(r => r.Root.Bounds.Y).First();
        var savedAnchorId = savedAnchor.Message!.Id;
        var savedAnchorY = savedAnchor.Root.Bounds.Y - viewer.Bounds.Y;
        var avatars = _chat.Page.Inbox.View.Bindings.ToDictionary(p => p.Value.Recipient.Id, p => ((Image)p.Key.FindVisualChild<Image>()!).Source);
        await _chat.Page.Data.SelectAsync(transport.Third);
        transport.DelayThread = true; transport.ThreadReady = null;
        var openingFrames = new List<double>();
        void PaintOpening()
        {
            if (_chat.Page.Data.Recipient?.Id != transport.Other.Id) return;
            var anchor = _chat.Page.Messages.Rows.FirstOrDefault(r => r.Bound && r.Message?.Id == savedAnchorId);
            openingFrames.Add(anchor == null ? double.PositiveInfinity : anchor.Root.Bounds.Y - viewer.Bounds.Y);
            if(anchor==null||Math.Abs(anchor.Root.Bounds.Y-viewer.Bounds.Y-savedAnchorY)>1)
                Console.WriteLine($"CHAT_RESTORE_FRAME: restore={_chat.Page.Scroll.State.RestoreOffset}, id={_chat.Page.Scroll.State.AnchorId}, passes={_chat.Page.Scroll.State.RestorePasses}, offset={viewer.VerticalOffset}, max={SmoothScroll.Maximum(viewer)}, y={anchor?.Root.Bounds.Y-viewer.Bounds.Y}, target={savedAnchorY}, bottom={_chat.Page.Scroll.State.ToBottom}, wasBottom={_chat.Page.Scroll.State.WasAtBottom}, dirty={_chat.Page.Messages.Control.IsMeasureDirty}/{_chat.Page.Messages.Control.IsArrangeDirty}");
        }
        Window.FrameRendered += PaintOpening;
        var returning = _chat.Page.Data.SelectAsync(transport.Other);
        if (_chat.Page.Messages.Loading.Skeleton.IsVisible || !_chat.Page.Data.Messages.Select(m => m.Id).SequenceEqual(messages))
            throw new InvalidOperationException("Returning to a cached thread hid its messages behind a skeleton.");
        await WaitForLikedLayoutAsync(() => transport.ThreadReady != null && _chat.Page.Messages.Rows.Any(r => r.Bound && r.Message?.Id == savedAnchorId &&
            Math.Abs(r.Root.Bounds.Y - viewer.Bounds.Y - savedAnchorY) < 1));
        transport.ThreadReady!.SetResult(); await returning;
        await WaitForLoginFrameAsync(); Window.FrameRendered -= PaintOpening;
        if (openingFrames.Count == 0 || openingFrames.Any(y => Math.Abs(y - savedAnchorY) > 1))
            throw new InvalidOperationException($"Cached thread painted an intermediate scroll position: expected={savedAnchorY}, actual={string.Join(',', openingFrames)}");
        await WaitForLikedLayoutAsync(() => _chat.Page.Messages.Rows.Any(r => r.Message?.Body == legacy && r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null }));
        var restored = _chat.Page.Messages.Rows.First(r => r.Message?.Body == legacy);
        if (!ReferenceEquals(source, ((ChatPhotoFrame)restored.Attachments.FindVisualChild<ChatPhotoFrame>()!).Picture.Source) || media.Downloads != downloads)
            throw new InvalidOperationException("Switching chats redownloaded media or discarded cached decoded pixels.");
        await _chat.Page.Data.RefreshAsync();
        foreach (var pair in _chat.Page.Inbox.View.Bindings)
            if (avatars.TryGetValue(pair.Value.Recipient.Id, out var avatar) && !ReferenceEquals(avatar, ((Image)pair.Key.FindVisualChild<Image>()!).Source))
                throw new InvalidOperationException("Inbox polling replaced an unchanged avatar.");
        _chat.Page.Scroll.RequestBottom(); await WaitForLikedLayoutAsync(() => !_chat.Page.Scroll.State.ToBottom);
        if (_chat.Page.Data.ThreadCache.Count > 8 || _chat.Page.Attachments.Cache.DecodedBytes > 24 * 1024 * 1024 || _chat.Page.Attachments.Cache.PackageBytes > ChatMediaCrypto.MaxPayloadBytes)
            throw new InvalidOperationException("Chat caches exceeded their memory bounds.");
    }
    private async Task VerifyChatTimestampAlignmentAsync(ChatFixtureTransport transport, ChatFixtureMediaHandler media)
    {
        byte[] photo;
        using (var resource = typeof(MainWindow).Assembly.GetManifestResourceStream("Pookie.App.Assets.Stickle.pixel-heart.png")!)
        using (var output = new MemoryStream()) { resource.CopyTo(output); photo = output.ToArray(); }
        transport.AddIncoming("Входящее"); transport.AddOwn("Исходящее");
        var code = media.Add(new(42, 90, "Подпись", [new("photo.png", "image/png", photo)]));
        transport.AddOwn(code); await _chat.Page.Data.RefreshAsync(); _chat.Page.Scroll.RequestBottom();
        await WaitForLikedLayoutAsync(() => _chat.Page.Messages.Rows.Any(r => r.Bound && r.Body.Text == "Подпись" && !r.Content.IsResizing && r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null }));
        await WaitForLoginFrameAsync();
        var rows = new[] { "Входящее", "Исходящее", "Подпись" }.Select(text => _chat.Page.Messages.Rows.First(r => r.Bound && r.Body.Text == text)).ToArray();
        var reference = rows[0].Time.Bounds.Bottom - rows[0].Body.Bounds.Bottom;
        if (Math.Abs(reference - 1) > .5 || rows.Any(row => !row.Content.InlineFooter || Math.Abs(row.Time.Bounds.Bottom - row.Body.Bounds.Bottom - reference) > .5))
            throw new InvalidOperationException($"Timestamp baselines differ: {string.Join(',', rows.Select(row => row.Time.Bounds.Bottom - row.Body.Bounds.Bottom))}");
        CaptureUiPreview("chats-timestamp-baselines");
    }

}
