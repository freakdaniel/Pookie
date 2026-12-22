using Pookie.Localization;
using Pookie.SoundCloud;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed record ChatMediaViewBindings(Func<Window> Window, Func<IEnumerable<ChatBubbleRow>> Rows,
    Func<long> ChatAccount, Func<ChatMessage?, ChatOutgoingItem?> Outgoing, Func<bool> Active,
    Func<ChatBubbleRow, bool> VideoVisible, Func<bool> AutoPlayVideo, Func<Image, bool> AnimationVisible,
    Func<bool> AtBottom, Func<bool> Following, Action RequestBottom, Action CaptureAnchor, Action RefreshInbox,
    Action InvalidateMessages, Action<string> SetStatus, Func<string, int, Task> ActivateAsync,
    Func<string, int, ChatVoiceMetadata, FrameworkElement> VoiceCard, Action<Grid> ReleaseMusic, Action<Task> TrackCleanup);

/// <summary>Renders attachment rows and discards late decodes after recycling or conversation changes.</summary>
internal sealed class ChatMediaPresenter(ChatMediaSession session, ChatMediaController downloads,
    ChatMediaViewBindings ui, ArtworkPresenter covers) : IDisposable
{
    internal readonly HashSet<ChatBubbleRow> PendingLayout = [];
    internal bool LayoutQueued;

    private void InvalidateChatMediaLayout(ChatBubbleRow row)
    {
        row.Root.InvalidateMeasure();
        PendingLayout.Add(row);
        if (LayoutQueued) return;
        LayoutQueued = true;
        // Cached media can replace a preview while the variable-height presenter
        // is binding/measuring it. That pass can consume the parent's dirty flag
        // before the new subtree is measured. Reassert once after the pass; never
        // re-enter layout from rendering or poll unchanged rows every frame.
        ui.Window().FrameRendered += CompleteChatMediaLayout;
        ui.Window().InvalidateVisual();
    }

    private void CompleteChatMediaLayout()
    {
        ui.Window().FrameRendered -= CompleteChatMediaLayout;
        Application.Current.Dispatcher!.BeginInvoke(() =>
        {
            LayoutQueued = false;
            foreach (var pending in PendingLayout)
                if (!session.Disposed() && pending.Bound && pending.Root.FindVisualRoot() == ui.Window())
                    pending.Root.InvalidateMeasure();
            PendingLayout.Clear();
        });
    }

    internal readonly Dictionary<Image, ChatGifAnimation> Animations = [];
    internal async Task OpenAsync(ChatBubbleRow row)
    {
        if (row.Message is not { } message || session.Peer() is not { } peer) return;
        row.Open.IsEnabled = false;
        if (await downloads.EnsureAsync(message, peer) && row.Message?.Id == message.Id && downloads.Cache.Find(message) is { } package)
            Render(row, package);
        if (row.Message?.Id == message.Id) row.Open.IsEnabled = true;
    }

    private void RenderChatMediaRetry(ChatBubbleRow row)
    {
        if (row.Message is not { } message) return;
        var files = downloads.Cache.SummaryFor(message, session.Peer() ?? 0)?.Files;
        row.FollowMediaResize = ui.AtBottom(); ui.CaptureAnchor(); row.Content.AnimateMediaChange();
        StopAnimations(row.Attachments); row.Attachments.Clear(); row.Attachments.IsVisible = true;
        row.ResetMediaLayout(); row.Open.IsVisible = false; row.MediaResolved = false;
        var descriptions = files is { Length: > 0 } ? files : [new MediaFile(UiText.Get("chats.attachment.label"), "application/octet-stream", 0)];
        foreach (var file in descriptions)
            row.Attachments.Add(new ChatFileCard(file.Name, UiText.Get("chats.media.downloadRetry"), message.SenderId == session.Account(), false,
                () => { if (row.Message?.Id == message.Id) session.Run(() => OpenAsync(row)); }));
        InvalidateChatMediaLayout(row); ui.InvalidateMessages();
    }

    private void RenderChatMediaAction(ChatBubbleRow row, string prompt)
    {
        if (row.Message is not { } message) return;
        StopAnimations(row.Attachments); row.Attachments.Clear(); row.Attachments.IsVisible = true;
        row.ResetMediaLayout(); row.MediaKey = ChatMediaCache.Key(message, session.Peer() ?? 0);
        row.MediaResolved = false; row.MediaLoading = false; row.Open.IsVisible = false;
        row.Body.Text = downloads.Cache.SummaryFor(message, session.Peer() ?? 0)?.Caption ?? "";
        row.Body.IsVisible = row.Body.Text.Length > 0;
        row.Attachments.Add(new ChatFileCard(UiText.Get("chats.attachment.label"), prompt, message.SenderId == session.Account(), false,
            () => { if (row.Message?.Id == message.Id) session.Run(() => OpenAsync(row)); }));
        row.RefreshDelivery(); row.Root.InvalidateMeasure();
    }

    internal void BindPreview(ChatBubbleRow row)
    {
        if (row.Message is not { } message) return;
        if (downloads.Cache.Find(message) is { } package) { Render(row, package); return; }
        var local = ui.Outgoing(message);
        if (local == null && !downloads.AllowsAutomatic(message) && !downloads.IsManual(ChatMediaCache.Key(message, session.Peer() ?? 0)))
        {
            RenderChatMediaAction(row, UiText.Get("chats.media.downloadManually"));
            return;
        }
        var summary = downloads.Cache.SummaryFor(message, session.Peer() ?? 0);
        row.MediaKey = ChatMediaCache.Key(message, session.Peer() ?? 0); row.MediaResolved = false;
        row.Attachments.IsVisible = true;
        var size = summary?.ImageSize ?? local?.ImageSize ?? new Size(240, 180);
        var source = summary?.Thumbnail ?? local?.Thumbnail;
        row.MediaLoading = summary == null && source == null;
        var allPhotos = summary?.Photos is { Length: > 0 } photos && photos.All(p => p != null);
        var descriptions = summary?.Files ?? (local?.Files.Any(path => local.Documents.Contains(path) || ChatAttachmentDraft.MediaType(path).StartsWith("video/", StringComparison.Ordinal)) == true
            ? local.Files.Select(path => new MediaFile(Path.GetFileName(path), ChatAttachmentDraft.MediaType(path), 0, local.Documents.Contains(path))).ToArray() : null);
        if (descriptions is { Length: > 0 } files)
        {
            for (var index = 0; index < files.Length; index++)
            {
                var file = files[index];
                if (file.Voice is { } voice) row.Attachments.Add(ui.VoiceCard(message.Id, index, voice));
                else if (!file.AsFile && file.Type.StartsWith("video/", StringComparison.Ordinal))
                {
                    row.Attachments.Add(CreateChatVideoFrame(row, file.Video, file.Length, index));
                }
                else if (!file.AsFile && summary?.Photos is { } imagePreviews && index < imagePreviews.Length && imagePreviews[index] is { } photo)
                {
                    var photoFrame = CreateChatPhoto(photo.Size);
                    if (!allPhotos) photoFrame.Width = ChatImagePreview.Fit(photo.Size).Width;
                    if (downloads.Cache.Photo(row.MediaKey!, index) is { } decoded) photoFrame.ShowImmediate(decoded.Source, decoded.Backdrop);
                    else photoFrame.ShowPreview(photo.Blurred, ArtworkBackdrop.Create(photo.Source, .6));
                    row.Attachments.Add(photoFrame);
                    if (local == null) BindChatPhotoInteraction(row, photoFrame, index);
                }
                else
                {
                    var slot = index;
                    var subtitle = summary == null && local != null ? UiText.Get("common.preparing") : FormatFileSize(file.Length);
                    var pendingFile = new ChatFileCard(file.Name, subtitle, message.SenderId == session.Account(),
                        !file.AsFile && file.Type.StartsWith("video/", StringComparison.Ordinal), () => session.Run(() => ui.ActivateAsync(message.Id, slot)));
                    row.Attachments.Add(pendingFile);
                }
            }
        }
        else
        {
            var frame = CreateChatPhoto(size);
            if (source is ImageSource pixels) frame.ShowPreview(ArtworkBackdrop.Create(pixels, 1) ?? pixels, ArtworkBackdrop.Create(pixels, .6));
            row.Attachments.Add(frame);
            if (local == null) BindChatPhotoInteraction(row, frame, 0);
        }
        row.Body.Text = local?.Draft ?? summary?.Caption ?? "";
        if (ChatMediaReference.Parse(row.Body.Text) != null) row.Body.Text = "";
        row.Body.IsVisible = !string.IsNullOrWhiteSpace(row.Body.Text);
        if (descriptions is not { Length: > 0 } || allPhotos || descriptions.All(f => !f.AsFile && f.Type.StartsWith("video/", StringComparison.Ordinal))) row.SetPhotoLayout(size, descriptions?.Any(f => f.Type.StartsWith("video/", StringComparison.Ordinal)) == true);
        else row.ResetMediaLayout();
        row.Open.IsVisible = false;
        if (local == null && session.Peer() is { } peer) downloads.QueuePreview(message, peer);
    }

    private ChatVideoFrame CreateChatVideoFrame(ChatBubbleRow row, ChatVideoInfo? info, int bytes, int index)
    {
        var message = row.Message!; var peer = session.Peer(); var generation = row.MediaGeneration;
        var frame = new ChatVideoFrame(info, bytes,
            () => !session.Disposed() && row.Bound && row.MediaGeneration == generation &&
                session.Peer() == peer && ui.VideoVisible(row),
            () => row.Message is { } current ? downloads.Cache.Find(current)?.Attachments.ElementAtOrDefault(index)?.Data : null,
            () => { if (row.Message is { } current) session.Run(() => ui.ActivateAsync(current.Id, index)); },
            ui.AutoPlayVideo, ui.TrackCleanup);
        if (downloads.Cache.SummaryFor(message, peer ?? 0)?.Photos?.ElementAtOrDefault(index) is { } photo)
            frame.ShowPoster(photo.Source, photo.Blurred);
        return frame;
    }

    private ChatPhotoFrame CreateChatPhoto(Size size) => new(size,
        () => !session.Disposed() && ui.Active());

    private void BindChatPhotoInteraction(ChatBubbleRow row, ChatPhotoFrame frame, int index)
    {
        var id = row.Message!.Id; var peer = session.Peer(); var generation = row.MediaGeneration;
        frame.Focusable = true; frame.Cursor = CursorType.Hand;
        void Open()
        {
            if (row.Bound && row.Message?.Id == id && row.MediaGeneration == generation && session.Peer() == peer)
                session.Run(() => ui.ActivateAsync(id, index));
        }
        frame.MouseDown += args =>
        {
            if (args.Handled || args.Button != MouseButton.Left) return;
            args.Handled = true; Open();
        };
        frame.KeyDown += args =>
        {
            if (args.Handled || args.Key is not (Key.Enter or Key.Space)) return;
            args.Handled = true; Open();
        };
    }

    internal void Render(ChatBubbleRow row, ChatMediaPackage package)
    {
        row.RefreshExtensions();
        var mediaKey = ChatMediaCache.Key(row.Message!, session.Peer() ?? 0);
        if (row.MediaKey == mediaKey && row.MediaResolved) { row.RefreshDelivery(); return; }
        if (session.Settings().KlipyEnabled && package.Attachments.Length == 0 && package.GifUrl != null &&
            !downloads.AllowsAutomatic(row.Message!) && !downloads.IsManual(mediaKey) && downloads.Cache.Photo(mediaKey, 0) == null)
        { RenderChatMediaAction(row, UiText.Get("chats.media.downloadManually")); return; }
        var follow = ui.AtBottom();
        row.FollowMediaResize = follow; if (row.MediaKey != null) { ui.CaptureAnchor(); row.Content.AnimateMediaChange(); }
        row.MediaKey = mediaKey; row.MediaResolved = true; ++row.MediaGeneration;
        row.Load?.Cancel(); row.Load?.Dispose(); row.Load = null;
        StopAnimations(row.Attachments); row.Attachments.Clear(); row.Attachments.IsVisible = true;
        row.Body.Text = package.Caption;
        row.Body.IsVisible = !string.IsNullOrWhiteSpace(package.Caption);
        row.ResetMediaLayout();
        row.Open.IsVisible = false;
        var messageId = row.Message!.Id;
        var allPhotos = package.Attachments.Length > 0 && package.GifUrl == null &&
            package.Attachments.All(a => !a.AsFile && (a.MediaType.StartsWith("image/", StringComparison.Ordinal) && ChatImagePreview.ReadSize(a.Data) != null ||
                a.MediaType.StartsWith("video/", StringComparison.Ordinal)));
        Size? MediaSize(ChatAttachment a) => a.Video is { } video ? new Size(video.Width, video.Height) : ChatImagePreview.ReadSize(a.Data);
        if (allPhotos) row.SetPhotoLayout(MediaSize(package.Attachments[0]) ?? new Size(240, 180), package.Attachments[0].MediaType.StartsWith("video/", StringComparison.Ordinal));
        else if (package.Attachments.Length == 0 && package.GifUrl != null) row.SetPhotoLayout(downloads.Cache.SummaryFor(row.Message!, session.Peer() ?? 0)?.ImageSize ?? new Size(260, 190));
        for (var index = 0; index < package.Attachments.Length; index++)
        {
            var attachment = package.Attachments[index];
            var slot = index;
            var body = new StackPanel().Vertical().Spacing(8);
            ChatFileCard FileCard() => new(attachment.Name, FormatFileSize(attachment.Data.Length),
                row.Message!.SenderId == session.Account(),
                !attachment.AsFile && attachment.MediaType.StartsWith("video/", StringComparison.Ordinal), () => session.Run(() => ui.ActivateAsync(messageId, slot)));
            if (attachment.Voice is { } voice) body.Add(ui.VoiceCard(messageId, index, voice));
            else if (!attachment.AsFile && attachment.MediaType.StartsWith("video/", StringComparison.Ordinal))
                body.Add(CreateChatVideoFrame(row, attachment.Video, attachment.Data.Length, index));
            else if (!attachment.AsFile && attachment.MediaType.StartsWith("image/", StringComparison.Ordinal) && ChatImagePreview.ReadSize(attachment.Data) is { } original)
            {
                var frame = CreateChatPhoto(original);
                if (downloads.Cache.SummaryFor(row.Message!, session.Peer() ?? 0)?.Photos is { } previews && index < previews.Length && previews[index] is { } earlyPhoto)
                    frame.ShowPreview(earlyPhoto.Blurred, ArtworkBackdrop.Create(earlyPhoto.Source, .6));
                else if (index == 0 && downloads.Cache.SummaryFor(row.Message!, session.Peer() ?? 0)?.Thumbnail is ImageSource thumbnail)
                    frame.ShowPreview(ArtworkBackdrop.Create(thumbnail, 1) ?? thumbnail, ArtworkBackdrop.Create(thumbnail, .6));
                if (!allPhotos) frame.Width = ChatImagePreview.Fit(original).Width;
                body.Add(frame);
                BindChatPhotoInteraction(row, frame, index);
                LoadChatImage(row, frame, attachment.Data, index, attachment.MediaType == "image/gif", () =>
                {
                    row.FollowMediaResize = ui.AtBottom(); ui.CaptureAnchor(); row.Content.AnimateMediaChange();
                    frame.Stop(); body.Clear(); body.Add(FileCard()); row.ResetMediaLayout(); row.Root.InvalidateMeasure();
                });
            }
            else body.Add(FileCard());
            row.Attachments.Add(body);
        }
        if (package.GifUrl is { } gif)
        {
            var summary = downloads.Cache.SummaryFor(row.Message!, session.Peer() ?? 0);
            var frame = CreateChatPhoto(summary?.ImageSize ?? new(260, 190));
            if (summary?.Thumbnail is ImageSource thumbnail) frame.ShowPreview(ArtworkBackdrop.Create(thumbnail, 1) ?? thumbnail, ArtworkBackdrop.Create(thumbnail, .6));
            if (!session.Settings().KlipyEnabled)
                row.Attachments.Add(new ChatFileCard("GIF · KLIPY", UiText.Get("chats.gifs.disabled"), row.Message!.SenderId == session.Account(), false,
                    () => ui.SetStatus(UiText.Get("chats.gifs.enableProvider"))));
            else
            {
                row.Attachments.Add(frame);
                LoadKlipyImage(row, frame, gif);
            }
        }
        // Metadata and the decoded package may arrive within the same binding
        // pass. Keep the final replacement in the coalesced layout request too.
        InvalidateChatMediaLayout(row); ui.InvalidateMessages();
        if (follow) ui.RequestBottom();
    }

    private async void LoadChatImage(ChatBubbleRow row, ChatPhotoFrame frame, byte[] bytes, int index, bool animated, Action unavailable)
    {
        var message = row.Message; var revision = session.Revision(); var generation = row.MediaGeneration;
        row.Load ??= CancellationTokenSource.CreateLinkedTokenSource(session.ReadToken());
        var token = row.Load.Token;
        var image = frame.Picture;
        var mediaKey = ChatMediaCache.Key(message!, session.Peer() ?? 0);
        if (downloads.Cache.Photo(mediaKey, index) is { } cached)
        {
            frame.ShowImmediate(cached.Source, cached.Backdrop);
            row.MediaLoading = false; row.RefreshDelivery();
            if (animated) StartAnimation(image, bytes);
            return;
        }
        var encoded = bytes.ToArray();
        try
        {
            var (source, backdrop) = await downloads.DecodePhotoAsync(encoded, token);
            if (!session.Disposed() && !token.IsCancellationRequested && row.MediaGeneration == generation && session.Revision() == revision && row.Attachments.IsAncestorOf(image))
            {
                if (source != null)
                {
                    downloads.Cache.StorePhoto(row.MediaKey ?? mediaKey, index, new(source, backdrop));
                    frame.Show(source, backdrop);
                    row.MediaLoading = false; row.RefreshDelivery();
                    var follow = ui.AtBottom();
                    row.Root.InvalidateMeasure(); ui.InvalidateMessages();
                    if (follow) ui.RequestBottom();
                }
                else unavailable();
                if (animated && source != null) StartAnimation(image, encoded);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!session.Disposed() && !token.IsCancellationRequested && row.MediaGeneration == generation && session.Revision() == revision && row.Attachments.IsAncestorOf(image)) unavailable();
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(encoded); }
    }

    private async void LoadKlipyImage(ChatBubbleRow row, ChatPhotoFrame frame, string url)
    {
        if (!session.Settings().KlipyEnabled || row.Message == null) return;
        var message = row.Message; var revision = session.Revision(); var generation = row.MediaGeneration;
        row.Load ??= CancellationTokenSource.CreateLinkedTokenSource(session.ReadToken());
        using var gifRead = CancellationTokenSource.CreateLinkedTokenSource(row.Load.Token, downloads.KlipyToken());
        var token = gifRead.Token;
        var mediaKey = row.MediaKey ?? ChatMediaCache.Key(message!, session.Peer() ?? 0);
        if (downloads.Cache.Photo(mediaKey, 0) is { } cached)
        {
            frame.IntrinsicSize = cached.Gif == null ? new(cached.Source.PixelWidth, cached.Source.PixelHeight) : ChatImagePreview.ReadSize(cached.Gif) ?? frame.IntrinsicSize;
            if (row.Content.PhotoMode) row.SetPhotoLayout(frame.IntrinsicSize);
            frame.ShowImmediate(cached.Source, cached.Backdrop);
            if (cached.Gif != null) StartAnimation(frame.Picture, cached.Gif);
            return;
        }
        try
        {
            var peer = session.Peer() ?? 0;
            var target = message.SenderId == ui.ChatAccount() ? peer : ui.ChatAccount();
            var reference = ChatMediaReference.Parse(message.Body);
            var loader = downloads.GifMedia;
            var bytes = reference == null ? await session.Klipy().DownloadAsync(url, token) :
                await loader.GetAsync(reference, url, message.SenderId, target, downloads.KlipyToken(), token);
            var (source, backdrop, size, thumbnail) = await Task.Run(() =>
            {
                var decoded = ChatImagePreview.Decode(bytes);
                return (decoded, decoded == null ? null : ArtworkBackdrop.Create(decoded, .6), ChatImagePreview.ReadSize(bytes), ChatImagePreview.Decode(bytes, 72, 72));
            }, token);
            if (!session.Disposed() && !token.IsCancellationRequested && row.MediaGeneration == generation && session.Revision() == revision && row.Attachments.IsAncestorOf(frame))
            {
                if (source == null) throw new InvalidDataException("GIF could not be decoded.");
                row.FollowMediaResize = ui.Following() || ui.AtBottom();
                ui.CaptureAnchor(); row.Content.AnimateMediaChange();
                frame.IntrinsicSize = size ?? new(source.PixelWidth, source.PixelHeight);
                if (row.Content.PhotoMode) row.SetPhotoLayout(frame.IntrinsicSize);
                downloads.Cache.StorePhoto(row.MediaKey ?? mediaKey, 0, new(source, backdrop, ChatGifAnimation.CanAnimate(bytes) ? bytes.ToArray() : null));
                var key = row.MediaKey ?? mediaKey;
                if (downloads.Cache.Summaries.TryGetValue(key, out var summary)) downloads.Cache.SetSummary(key, summary with { Thumbnail = thumbnail, ImageSize = frame.IntrinsicSize });
                frame.Show(source, backdrop); StartAnimation(frame.Picture, bytes);
                row.Root.InvalidateMeasure(); ui.InvalidateMessages();
                if (row.FollowMediaResize) ui.RequestBottom();
                if (reference == null && ChatMediaReference.Parse(row.Message!.Body) is { } confirmed)
                    await loader.StoreAsync(confirmed, url, message.SenderId, target, bytes, token);
            }
        }
        catch (OperationCanceledException) { }
        catch
        {
            if (!session.Disposed() && row.MediaGeneration == generation && row.Attachments.IsAncestorOf(frame))
            { frame.Stop(); RenderChatMediaRetry(row); }
        }
    }

    private static string FormatFileSize(long size) => size switch
    {
        >= 1024 * 1024 => UiText.Format("units.megabytes", size / (1024d * 1024)),
        >= 1024 => UiText.Format("units.kilobytes", size / 1024d),
        _ => UiText.Format("units.bytes", size)
    };

    internal void StartAnimation(Image image, byte[] bytes)
    {
        if (!session.Settings().ChatAnimateGifs || !ChatGifAnimation.CanAnimate(bytes)) return;
        if (Animations.Remove(image, out var old)) old.Dispose();
        while (Animations.Count >= 6) { var first = Animations.First(); first.Value.Dispose(); Animations.Remove(first.Key); }
        Animations[image] = new(image, bytes, () =>
        {
            if (!session.Settings().ChatAnimateGifs || session.Disposed() || !ui.Active() || !image.IsVisible || image.ActualHeight <= 0) return false;
            return ui.AnimationVisible(image);
        });
    }

    internal void StopAnimations(FrameworkElement element)
    {
        VisualTree.Visit(element, child =>
        {
            if (child is ChatMediaSkeleton skeleton) skeleton.SetActive(false);
            if (child is ChatPhotoFrame frame) frame.Stop();
            if (child is ChatVideoFrame video) video.Stop();
            if (child is ChatMusicLoading loading) loading.Stop();
            if (child is Grid grid) ui.ReleaseMusic(grid);
            if (child is Image image)
            { covers.StopCardArtwork(image); if (Animations.Remove(image, out var animation)) animation.Dispose(); image.Source = null; }
        });
    }

    internal void ShowPreview(string key)
    {
        foreach (var row in MatchingRows(key).ToArray())
        {
            row.FollowMediaResize = ui.AtBottom();
            ui.CaptureAnchor();
            row.Content.AnimateMediaChange();
            StopAnimations(row.Attachments);
            row.Attachments.Clear();
            BindPreview(row);
            row.RefreshExtensions();
        }
        ui.RefreshInbox();
    }

    private IEnumerable<ChatBubbleRow> MatchingRows(string key) =>
        ui.Rows().Where(row => row.Bound && row.Message != null &&
            ChatMediaCache.Key(row.Message, session.Peer() ?? 0) == key);

    internal void ShowPackage(string key, ChatMediaPackage package)
    {
        foreach (var row in MatchingRows(key).ToArray()) Render(row, package);
        ui.RefreshInbox();
    }

    internal void ShowFailure(string key)
    {
        foreach (var row in MatchingRows(key))
        {
            RenderChatMediaRetry(row);
            row.MediaLoading = false;
            row.RefreshDelivery();
            VisualTree.Visit(row.Attachments, child => { if (child is ChatPhotoFrame frame) frame.Stop(); });
            row.Root.InvalidateMeasure();
        }
    }

    internal void ShowOutgoing(long peer, string id, ChatMediaPackage package)
    {
        if (session.Peer() != peer) return;
        foreach (var row in ui.Rows().Where(row => row.Bound && row.Message?.Id == id).ToArray())
            Render(row, package);
    }

    internal void CommitOutgoing(long peer, string id, string newKey)
    {
        if (session.Peer() != peer) return;
        foreach (var row in ui.Rows().Where(row => row.Message?.Id == id)) row.MediaKey = newKey;
    }

    internal void RefreshPreferences()
    {
        foreach (var row in ui.Rows().Where(row => row.Bound && row.Message != null &&
            (ChatMediaReference.Parse(row.Message.Body) != null || ui.Outgoing(row.Message)?.HasMedia == true)).ToArray())
        {
            row.Load?.Cancel(); row.Load?.Dispose(); row.Load = null;
            ++row.MediaGeneration; row.MediaResolved = false;
            StopAnimations(row.Attachments); row.Attachments.Clear(); row.ResetMediaLayout();
            BindPreview(row); row.RefreshDelivery(); row.Root.InvalidateMeasure();
        }
        ui.InvalidateMessages();
    }

    internal void StopAll()
    {
        foreach (var animation in Animations.Values) animation.Dispose();
        Animations.Clear();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        ui.Window().FrameRendered -= CompleteChatMediaLayout;
        PendingLayout.Clear();
        StopAll();
    }
}
