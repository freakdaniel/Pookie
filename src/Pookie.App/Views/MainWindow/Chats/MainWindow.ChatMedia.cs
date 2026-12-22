using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly SemaphoreSlim chatMediaGate = new(2, 2);
    private readonly SemaphoreSlim chatMediaPreviewGate = new(4, 4);
    private readonly HashSet<ChatBubbleRow> chatMediaLayoutPending = [];
    private bool chatMediaLayoutQueued;

    private void InvalidateChatMediaLayout(ChatBubbleRow row)
    {
        row.Root.InvalidateMeasure();
        chatMediaLayoutPending.Add(row);
        if (chatMediaLayoutQueued) return;
        chatMediaLayoutQueued = true;
        // Cached media can replace a preview while the variable-height presenter
        // is binding/measuring it. That pass can consume the parent's dirty flag
        // before the new subtree is measured. Reassert once after the pass; never
        // re-enter layout from rendering or poll unchanged rows every frame.
        Window.FrameRendered += CompleteChatMediaLayout;
        Window.InvalidateVisual();
    }

    private void CompleteChatMediaLayout()
    {
        Window.FrameRendered -= CompleteChatMediaLayout;
        Application.Current.Dispatcher!.BeginInvoke(() =>
        {
            chatMediaLayoutQueued = false;
            foreach (var pending in chatMediaLayoutPending)
                if (!disposed && pending.Bound && pending.Root.FindVisualRoot() == Window)
                    pending.Root.InvalidateMeasure();
            chatMediaLayoutPending.Clear();
        });
    }
    private readonly Dictionary<Image, ChatGifAnimation> chatAnimations = [];
    private ChatGifMediaCache? chatGifMedia;
    private ChatGifMediaCache GifMedia => chatGifMedia ??= new(chatMedia.DiskCache, (url, token) => klipy.DownloadAsync(url, token), chatAccountLifetime?.Token ?? lifetime.Token);
    private readonly Dictionary<string, ChatMediaPackage> chatMediaCache = [];
    private readonly LinkedList<string> chatMediaOrder = [];
    private long chatMediaBytes, chatMediaCacheGeneration;

    private sealed record ChatMediaPhoto(Size Size, ImageSource Source, ImageSource Blurred);
    private sealed record ChatMediaSummary(string Label, IImageSource? Thumbnail, Size? ImageSize, string Caption, ChatMediaPhoto?[]? Photos = null, MediaFile[]? Files = null,ChatReplyReference? Reply=null)
    {
        /// <summary>Display label refreshed for the current interface language.</summary>
        public string Label { get => UiText.Refresh(field); init; } = Label;
    }
    private readonly Dictionary<string, ChatMediaSummary> chatMediaSummaries = [];
    private readonly Queue<string> chatMediaSummaryOrder = [];
    private readonly HashSet<string> chatMediaAutoRequested = [];
    private readonly Queue<string> chatMediaAutoOrder = [];
    private readonly Dictionary<string, Task<bool>> chatMediaLoads = [];
    private readonly HashSet<string> chatManualMediaRequests = [];
    private readonly Queue<string> chatManualMediaOrder = [];
    private CancellationTokenSource? chatAutomaticMediaCancellation, chatKlipyCancellation;
    private bool AllowAutomaticChatMedia(Pookie.SoundCloud.ChatMessage message) => preferences.ChatAutoLoad || message.SenderId == me?.Id;
    private CancellationToken ChatAutomaticMediaToken() => (chatAutomaticMediaCancellation ??=
        CancellationTokenSource.CreateLinkedTokenSource(chatAccountLifetime?.Token ?? lifetime.Token)).Token;
    private CancellationToken KlipyReadToken() => (chatKlipyCancellation ??=
        CancellationTokenSource.CreateLinkedTokenSource(chatAccountLifetime?.Token ?? lifetime.Token)).Token;
    private void CancelChatAutomaticMedia()
    {
        chatAutomaticMediaCancellation?.Cancel(); chatAutomaticMediaCancellation?.Dispose(); chatAutomaticMediaCancellation = null;
        chatMediaAutoRequested.Clear(); chatMediaAutoOrder.Clear();
    }
    private void CancelKlipyReads()
    {
        chatKlipyCancellation?.Cancel(); chatKlipyCancellation?.Dispose(); chatKlipyCancellation = null;
    }
    private static string ChatMediaCacheId(Pookie.SoundCloud.ChatMessage message, long peer) => message.Id.StartsWith("local:", StringComparison.Ordinal) && ChatMediaReference.Parse(message.Body) == null
        ? $"{message.SenderId}:{peer}:{message.Id}" : $"{message.SenderId}:{peer}:{message.Body}";
    private ChatMediaPackage? CachedChatMedia(Pookie.SoundCloud.ChatMessage message, long? peer = null)
    {
        var key = ChatMediaCacheId(message, peer ?? chatRecipient?.Id ?? 0);
        if (!chatMediaCache.TryGetValue(key, out var package)) return null;
        chatMediaOrder.Remove(key); chatMediaOrder.AddLast(key); return package;
    }
    private ChatMediaSummary? ChatMediaSummaryFor(Pookie.SoundCloud.ChatMessage message, long peer) =>
        chatMediaSummaries.GetValueOrDefault(ChatMediaCacheId(message, peer));

    private void QueueChatMediaPreview(Pookie.SoundCloud.ChatMessage message, long peer)
    {
        if (disposed || !workspace.IsVisible || page.Value != Page.Chats || ChatMediaReference.Parse(message.Body) == null) return;
        var visible=chatRecipient?.Id==peer && ChatRows.Any(r=>r.Bound&&r.Message?.Id==message.Id&&r.Root.Bounds.Bottom>chatViewport.Bounds.Y&&r.Root.Bounds.Y<chatViewport.Bounds.Bottom);
        var inboxVisible=((FrameworkElement)chatColumns.Children[0]).IsVisible && chatInboxBindings.Any(p=>p.Value.Recipient.Id==peer&&p.Value.LastMessage?.Id==message.Id&&p.Key.Bounds.Bottom>chatColumns.Bounds.Y&&p.Key.Bounds.Y<chatColumns.Bounds.Bottom);
        if ((!visible&&!inboxVisible) || !visible && ChatMediaSummaryFor(message, peer)?.Photos != null) return;
        if (!AllowAutomaticChatMedia(message) || page.Value != Page.Chats || HasDecodedChatMedia(message, peer) || ChatMediaReference.Parse(message.Body) == null || me == null ||
            !chatMediaAutoRequested.Add(ChatMediaCacheId(message, peer))) return;
        chatMediaAutoOrder.Enqueue(ChatMediaCacheId(message, peer));
        while (chatMediaAutoOrder.Count > 256) chatMediaAutoRequested.Remove(chatMediaAutoOrder.Dequeue());
        Run(async () =>
        {
            var account = me?.Id; var generation = chatMediaCacheGeneration;
            var key = ChatMediaCacheId(message, peer); var token = ChatAutomaticMediaToken();
            try
            {
                if (ChatMediaSummaryFor(message, peer)?.Photos == null && account is { } id && ChatMediaReference.Parse(message.Body) is { } reference)
                {
                    ChatMediaPreview? preview = null;
                    try
                    {
                        await chatMediaPreviewGate.WaitAsync(token);
                        try { preview = await chatMedia.DownloadPreviewAsync(reference, message.SenderId, message.SenderId == id ? peer : id, token); }
                        finally { chatMediaPreviewGate.Release(); }
                        if (preview != null) await ApplyChatMediaPreviewAsync(preview, message, peer, id, generation, token);
                    }
                    finally
                    {
                        System.Security.Cryptography.CryptographicOperations.ZeroMemory(reference.Key);
                        if (preview != null) foreach (var image in preview.Images) if (image != null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(image.Pixels);
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception error) when (error is OperationCanceledException or HttpRequestException or IOException or System.Security.Cryptography.CryptographicException or InvalidOperationException)
            { /* A missing/legacy preview must not prevent opening the original. */ }
            if (disposed || token.IsCancellationRequested || me?.Id != account || generation != chatMediaCacheGeneration) return;
            var stillVisible = page.Value == Page.Chats && chatRecipient?.Id == peer && ChatRows.Any(row => row.Bound && row.Message?.Id == message.Id && row.Root.Bounds.Bottom > chatViewport.Bounds.Y && row.Root.Bounds.Y < chatViewport.Bounds.Bottom);
            // Inbox rows only need metadata. Originals use their own two-slot
            // background queue for messages visible in the open conversation.
            if (stillVisible && AllowAutomaticChatMedia(message) && !await EnsureChatMediaAsync(message, peer, automatic: true)) return;
            chatMediaAutoRequested.Remove(key);
        });
    }
    private async Task ApplyChatMediaPreviewAsync(ChatMediaPreview early, Pookie.SoundCloud.ChatMessage message, long peer, long account, long cacheGeneration, CancellationToken token)
    {
        if (CachedChatMedia(message, peer) != null) return;
        var cacheId = ChatMediaCacheId(message, peer);
        var photos = await Task.Run(() => early.Images.Select(image =>
        {
            if (image == null) return null;
            var source = ImageSource.FromBgraPixels(image.ThumbWidth, image.ThumbHeight, image.Pixels.AsSpan());
            return new ChatMediaPhoto(new(image.Width, image.Height), source, ArtworkBackdrop.Create(source, 1) ?? source);
        }).ToArray(), token);
        if (disposed || token.IsCancellationRequested || me?.Id != account || cacheGeneration != chatMediaCacheGeneration || CachedChatMedia(message, peer) != null) return;
        var first = photos.FirstOrDefault(p => p != null);
        var description = new ChatMediaPackage(early.SenderId, early.RecipientId, early.Caption,
            early.Files.Select(f => new ChatAttachment(f.Name, f.Type, [], f.AsFile, f.Video, f.Voice)).ToArray(), early.GifUrl);
        AddChatMediaSummary(cacheId, new(ChatPresentation.MediaLabel(description), first?.Source, first?.Size, early.Caption, photos, early.Files,early.Reply));
        foreach (var row in ChatRows.Where(r => r.Bound && r.Message != null && ChatMediaCacheId(r.Message, chatRecipient?.Id ?? 0) == cacheId).ToArray())
        { row.FollowMediaResize = ChatIsAtBottom(); CaptureChatPanelAnchor(); row.Content.AnimateMediaChange(); StopChatAnimations(row.Attachments); row.Attachments.Clear(); BindChatMediaPreview(row);row.RefreshExtensions(); }
        foreach (var binding in chatInboxBindings) RefreshChatInboxPreview(binding.Key, binding.Value);
        if (chatHistory is { } history) await history.SaveMediaMetadataAsync(peer, message.Id, early.Files, early.Caption, token);
    }

    private async Task<bool> EnsureChatMediaAsync(Pookie.SoundCloud.ChatMessage message, long peer, bool automatic = false)
    {
        var key = ChatMediaCacheId(message, peer);
        if (automatic && !AllowAutomaticChatMedia(message)) return false;
        if (!automatic && chatManualMediaRequests.Add(key))
        {
            chatManualMediaOrder.Enqueue(key);
            while (chatManualMediaOrder.Count > 256) chatManualMediaRequests.Remove(chatManualMediaOrder.Dequeue());
        }
        if (CachedChatMedia(message, peer) != null) return true;
        if (chatMediaLoads.TryGetValue(key, out var running))
        {
            var completed = await running;
            if (completed || automatic) return completed;
            if (chatMediaLoads.GetValueOrDefault(key) == running) chatMediaLoads.Remove(key);
        }
        var task = FetchChatMediaAsync(message, peer, automatic);
        chatMediaLoads[key] = task;
        try { return await task; }
        finally { if (chatMediaLoads.GetValueOrDefault(key) == task) chatMediaLoads.Remove(key); }
    }
    private async Task<bool> FetchChatMediaAsync(Pookie.SoundCloud.ChatMessage message, long peer, bool automatic)
    {
        if (me == null || ChatMediaReference.Parse(message.Body) is not { } reference) return false;
        var account = me.Id;
        using var read=CancellationTokenSource.CreateLinkedTokenSource(automatic?ChatAutomaticMediaToken():ChatReadToken(),chatAccountLifetime?.Token??lifetime.Token);
        var token=read.Token;
        var cacheId = ChatMediaCacheId(message, peer); var cacheGeneration = chatMediaCacheGeneration;
        ChatMediaPackage? downloaded = null; var cached = false; var entered = false;
        try
        {
            await chatMediaGate.WaitAsync(token);
            entered = true;
            ChatMediaPackage package;
            package = await chatMedia.DownloadAsync(reference, message.SenderId, message.SenderId == account ? peer : account, token,
                early => ChatMediaSummaryFor(message, peer)?.Photos != null ? Task.CompletedTask :
                    ApplyChatMediaPreviewAsync(early, message, peer, account, cacheGeneration, token));
            downloaded = package;
            if (disposed || token.IsCancellationRequested || me?.Id != account || cacheGeneration != chatMediaCacheGeneration) { ClearMediaPackage(package); return false; }
            var summary = await PrepareChatMediaSummaryAsync(package, token);
            // Visible GIF rows load the animation once. Do not block rendering
            // here on another complete download just for a small preview.
            if (disposed || token.IsCancellationRequested || me?.Id != account || cacheGeneration != chatMediaCacheGeneration) return false;
            var key = ChatMediaCacheId(message, peer);
            AddChatMediaSummary(key, summary);
            if(chatHistory is {} history && summary.Files!=null)
            {await history.SaveMediaMetadataAsync(peer,message.Id,summary.Files,summary.Caption??"",token);if(me?.Id!=account||cacheGeneration!=chatMediaCacheGeneration)return false;}
            AddChatMediaCache(key, package);
            cached = true;
            foreach (var row in ChatRows.Where(r => r.Bound && r.Message != null && ChatMediaCacheId(r.Message, chatRecipient?.Id ?? 0) == key).ToArray()) RenderChatMedia(row, package);
            foreach (var binding in chatInboxBindings) RefreshChatInboxPreview(binding.Key, binding.Value);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch
        {
            if (disposed || token.IsCancellationRequested || me?.Id != account || cacheGeneration != chatMediaCacheGeneration) return false;
            foreach (var row in ChatRows.Where(r => r.Bound && r.Message != null && ChatMediaCacheId(r.Message, chatRecipient?.Id ?? 0) == ChatMediaCacheId(message, peer)))
            {
                RenderChatMediaRetry(row);
                row.MediaLoading = false; row.RefreshDelivery();
                VisualTree.Visit(row.Attachments, child => { if (child is ChatPhotoFrame frame) frame.Stop(); });
                row.Root.InvalidateMeasure();
            }
            return false;
        }
        finally
        {
            if (!cached && downloaded != null) ClearMediaPackage(downloaded);
            if (entered) chatMediaGate.Release();
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(reference.Key);
        }
    }
    private static async Task<ChatMediaSummary> PrepareChatMediaSummaryAsync(ChatMediaPackage package, CancellationToken token)
    {
        var videoPosters = new Dictionary<int, ImageSource>();
        for (var index = 0; index < package.Attachments.Length; index++)
        {
            var attachment = package.Attachments[index];
            if (!attachment.AsFile && attachment.MediaType.StartsWith("video/", StringComparison.Ordinal))
            {
                var slot = index;
                var info = await ChatVideoProbe.ReadAsync(attachment.Data, token, source => videoPosters[slot] = source);
                package.Attachments[index] = attachment with { Video = info ?? attachment.Video };
            }
        }
        return await Task.Run(() =>
    {
        var photos = package.Attachments.Select((attachment, index) =>
        {
            if (!attachment.AsFile && attachment.Video is { Valid: true } video)
            {
                var poster = videoPosters.GetValueOrDefault(index) ?? ImageSource.FromBgraPixels(video.ThumbWidth, video.ThumbHeight, video.Pixels);
                return new ChatMediaPhoto(new(video.Width, video.Height), poster, ArtworkBackdrop.Create(poster, 1) ?? poster);
            }
            if (attachment.AsFile || !attachment.MediaType.StartsWith("image/", StringComparison.Ordinal) || ChatImagePreview.ReadSize(attachment.Data) is not { } size ||
                PrepareChatImage(attachment.Data, 72, 72) is not { } source) return null;
            return new ChatMediaPhoto(size, source, ArtworkBackdrop.Create(source, 1) ?? source);
        }).ToArray();
        var first = photos.FirstOrDefault(photo => photo != null);
        return new ChatMediaSummary(ChatPresentation.MediaLabel(package), first?.Source, first?.Size, package.Caption, photos,
            package.Attachments.Select(a => new MediaFile(a.Name, a.MediaType, a.Data.Length, a.AsFile, a.Video, a.Voice)).ToArray(),package.Reply);
    }, token);
    }

    private bool HasDecodedChatMedia(Pookie.SoundCloud.ChatMessage message, long peer)
    {
        var summary = ChatMediaSummaryFor(message, peer);
        if (summary?.Files is { Length: > 0 } files && files.All(f => !f.AsFile && f.Video is { Valid: true })) return true;
        return summary?.Photos is { Length: > 0 } photos && photos.All(p => p != null) &&
            Enumerable.Range(0, photos.Length).All(index => ChatDecoded(ChatMediaCacheId(message, peer), index) != null);
    }

    private void AddChatMediaSummary(string key, ChatMediaSummary summary)
    {
        if (!chatMediaSummaries.ContainsKey(key)) chatMediaSummaryOrder.Enqueue(key);
        chatMediaSummaries[key] = summary;
        RefreshChatLibraryPreviews(key);
        if (chatReply != null) RefreshChatReply();
        foreach (var row in ChatRows.Where(row => row.Bound)) row.RefreshQuote();
        while (chatMediaSummaryOrder.Count > 64) chatMediaSummaries.Remove(chatMediaSummaryOrder.Dequeue());
    }
    private async Task OpenChatMediaAsync(ChatBubbleRow row)
    {
        if (row.Message is not { } message || chatRecipient == null) return;
        row.Open.IsEnabled = false;
        if (await EnsureChatMediaAsync(message, chatRecipient.Id) && row.Message?.Id == message.Id && CachedChatMedia(message) is { } package)
            RenderChatMedia(row, package);
        if (row.Message?.Id == message.Id) row.Open.IsEnabled = true;
    }
    private void RenderChatMediaRetry(ChatBubbleRow row)
    {
        if (row.Message is not { } message) return;
        var files = ChatMediaSummaryFor(message, chatRecipient?.Id ?? 0)?.Files;
        row.FollowMediaResize = ChatIsAtBottom(); CaptureChatPanelAnchor(); row.Content.AnimateMediaChange();
        StopChatAnimations(row.Attachments); row.Attachments.Clear(); row.Attachments.IsVisible = true;
        row.ResetMediaLayout(); row.Open.IsVisible = false; row.MediaResolved = false;
        var descriptions = files is { Length: > 0 } ? files : [new MediaFile(UiText.Get("chats.attachment.label"), "application/octet-stream", 0)];
        foreach (var file in descriptions)
            row.Attachments.Add(new ChatFileCard(file.Name, UiText.Get("chats.media.downloadRetry"), message.SenderId == me?.Id, false,
                () => { if (row.Message?.Id == message.Id) Run(() => OpenChatMediaAsync(row)); }));
        InvalidateChatMediaLayout(row); chatMessagesView.InvalidateMeasure();
    }
    private void RenderChatMediaAction(ChatBubbleRow row, string prompt)
    {
        if (row.Message is not { } message) return;
        StopChatAnimations(row.Attachments); row.Attachments.Clear(); row.Attachments.IsVisible = true;
        row.ResetMediaLayout(); row.MediaKey = ChatMediaCacheId(message, chatRecipient?.Id ?? 0);
        row.MediaResolved = false; row.MediaLoading = false; row.Open.IsVisible = false;
        row.Body.Text = ChatMediaSummaryFor(message, chatRecipient?.Id ?? 0)?.Caption ?? "";
        row.Body.IsVisible = row.Body.Text.Length > 0;
        row.Attachments.Add(new ChatFileCard(UiText.Get("chats.attachment.label"), prompt, message.SenderId == me?.Id, false,
            () => { if (row.Message?.Id == message.Id) Run(() => OpenChatMediaAsync(row)); }));
        row.RefreshDelivery(); row.Root.InvalidateMeasure();
    }
    private void BindChatMediaPreview(ChatBubbleRow row)
    {
        if (row.Message is not { } message) return;
        if (CachedChatMedia(message) is { } package) { RenderChatMedia(row, package); return; }
        var local = ChatOutgoing(message);
        if (local == null && !AllowAutomaticChatMedia(message) && !chatManualMediaRequests.Contains(ChatMediaCacheId(message, chatRecipient?.Id ?? 0)))
        {
            RenderChatMediaAction(row, UiText.Get("chats.media.downloadManually"));
            return;
        }
        var summary = ChatMediaSummaryFor(message, chatRecipient?.Id ?? 0);
        row.MediaKey = ChatMediaCacheId(message, chatRecipient?.Id ?? 0); row.MediaResolved = false;
        row.Attachments.IsVisible = true;
        var size = summary?.ImageSize ?? local?.ImageSize ?? new Size(240, 180);
        var source = summary?.Thumbnail ?? local?.Thumbnail;
        row.MediaLoading = summary == null && source == null;
        var allPhotos = summary?.Photos is { Length: > 0 } photos && photos.All(p => p != null);
        var descriptions = summary?.Files ?? (local?.Files.Any(path => local.Documents.Contains(path) || ChatMediaType(path).StartsWith("video/", StringComparison.Ordinal)) == true
            ? local.Files.Select(path => new MediaFile(Path.GetFileName(path), ChatMediaType(path), 0, local.Documents.Contains(path))).ToArray() : null);
        if (descriptions is { Length: > 0 } files)
        {
            for (var index = 0; index < files.Length; index++)
            {
                var file = files[index];
                if(file.Voice is {} voice)row.Attachments.Add(CreateChatVoiceCard(message.Id,index,voice));
                else if (!file.AsFile && file.Type.StartsWith("video/", StringComparison.Ordinal))
                {
                    row.Attachments.Add(CreateChatVideoFrame(row, file.Video, file.Length, index));
                }
                else if (!file.AsFile && summary?.Photos is { } imagePreviews && index < imagePreviews.Length && imagePreviews[index] is { } photo)
                {
                    var photoFrame = CreateChatPhoto(photo.Size);
                    if (!allPhotos) photoFrame.Width = ChatImagePreview.Fit(photo.Size).Width;
                    if (ChatDecoded(row.MediaKey!, index) is { } decoded) photoFrame.ShowImmediate(decoded.Source, decoded.Backdrop);
                    else photoFrame.ShowPreview(photo.Blurred, ArtworkBackdrop.Create(photo.Source, .6));
                    row.Attachments.Add(photoFrame);
                    if (local == null) BindChatPhotoInteraction(row, photoFrame, index);
                }
                else
                {
                    var slot = index;
                    var pendingFile = new ChatFileCard(file.Voice!=null?UiText.Get("chats.voice.label"):file.Name, summary == null && local != null ? UiText.Get("common.preparing") : FormatChatFileSize(file.Length), message.SenderId == me?.Id,
                        !file.AsFile && file.Type.StartsWith("video/", StringComparison.Ordinal), () => Run(() => ActivateChatAttachmentAsync(message.Id, slot)));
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
        if (local == null && chatRecipient != null) QueueChatMediaPreview(message, chatRecipient.Id);
    }

    private ChatVideoFrame CreateChatVideoFrame(ChatBubbleRow row, ChatVideoInfo? info, int bytes, int index)
    {
        var message = row.Message!; var peer = chatRecipient?.Id; var generation = row.MediaGeneration;
        var frame = new ChatVideoFrame(info, bytes,
            () => !disposed && Window.IsActive && page.Value == Page.Chats && !chatVideoOpen.Value && row.Bound && row.MediaGeneration == generation &&
                chatRecipient?.Id == peer && ((FrameworkElement)chatColumns.Children[1]).IsVisible &&
                row.Bubble.Bounds.Bottom > chatViewport.Bounds.Y && row.Bubble.Bounds.Y < chatViewport.Bounds.Bottom,
            () => row.Message is { } current ? CachedChatMedia(current)?.Attachments.ElementAtOrDefault(index)?.Data : null,
            () => { if (row.Message is { } current) Run(() => ActivateChatAttachmentAsync(current.Id, index)); },
            () => !chatClosing && preferences.ChatAutoPlayVideo, TrackChatCleanup);
        if (ChatMediaSummaryFor(message, peer ?? 0)?.Photos?.ElementAtOrDefault(index) is { } photo)
            frame.ShowPoster(photo.Source, photo.Blurred);
        return frame;
    }
    private ChatPhotoFrame CreateChatPhoto(Size size) => new(size,
        () => !disposed && Window.IsActive && page.Value == Page.Chats);

    private void BindChatPhotoInteraction(ChatBubbleRow row, ChatPhotoFrame frame, int index)
    {
        var id = row.Message!.Id; var peer = chatRecipient?.Id; var generation = row.MediaGeneration;
        frame.Focusable = true; frame.Cursor = CursorType.Hand;
        void Open()
        {
            if (row.Bound && row.Message?.Id == id && row.MediaGeneration == generation && chatRecipient?.Id == peer)
                Run(() => ActivateChatAttachmentAsync(id, index));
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

    private void RenderChatMedia(ChatBubbleRow row, ChatMediaPackage package)
    {
        row.RefreshExtensions();
        var mediaKey = ChatMediaCacheId(row.Message!, chatRecipient?.Id ?? 0);
        if (row.MediaKey == mediaKey && row.MediaResolved) { row.RefreshDelivery(); return; }
        if (preferences.KlipyEnabled && package.Attachments.Length == 0 && package.GifUrl != null &&
            !AllowAutomaticChatMedia(row.Message!) && !chatManualMediaRequests.Contains(mediaKey) && ChatDecoded(mediaKey, 0) == null)
        { RenderChatMediaAction(row, UiText.Get("chats.media.downloadManually")); return; }
        var follow = ChatIsAtBottom();
        row.FollowMediaResize = follow; if (row.MediaKey != null) { CaptureChatPanelAnchor(); row.Content.AnimateMediaChange(); }
        row.MediaKey = mediaKey; row.MediaResolved = true; ++row.MediaGeneration;
        row.Load?.Cancel(); row.Load?.Dispose(); row.Load = null;
        StopChatAnimations(row.Attachments); row.Attachments.Clear(); row.Attachments.IsVisible = true;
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
        else if (package.Attachments.Length == 0 && package.GifUrl != null) row.SetPhotoLayout(ChatMediaSummaryFor(row.Message!, chatRecipient?.Id ?? 0)?.ImageSize ?? new Size(260, 190));
        for (var index = 0; index < package.Attachments.Length; index++)
        {
            var attachment = package.Attachments[index];
            var slot = index;
            var body = new StackPanel().Vertical().Spacing(8);
            ChatFileCard FileCard() => new(attachment.Voice!=null?UiText.Get("chats.voice.label"):attachment.Name, attachment.Voice is {} voice?UiText.Format("chats.voice.preview", (int)voice.Duration/60, (int)voice.Duration%60):FormatChatFileSize(attachment.Data.Length), row.Message!.SenderId == me?.Id,
                !attachment.AsFile && attachment.MediaType.StartsWith("video/", StringComparison.Ordinal), () => Run(() => ActivateChatAttachmentAsync(messageId, slot)));
            if(attachment.Voice is {} voice)body.Add(CreateChatVoiceCard(messageId,index,voice));
            else if (!attachment.AsFile && attachment.MediaType.StartsWith("video/", StringComparison.Ordinal))
                body.Add(CreateChatVideoFrame(row, attachment.Video, attachment.Data.Length, index));
            else if (!attachment.AsFile && attachment.MediaType.StartsWith("image/", StringComparison.Ordinal) && ChatImagePreview.ReadSize(attachment.Data) is { } original)
            {
                var frame = CreateChatPhoto(original);
                if (ChatMediaSummaryFor(row.Message!, chatRecipient?.Id ?? 0)?.Photos is { } previews && index < previews.Length && previews[index] is { } earlyPhoto)
                    frame.ShowPreview(earlyPhoto.Blurred, ArtworkBackdrop.Create(earlyPhoto.Source, .6));
                else if (index == 0 && ChatMediaSummaryFor(row.Message!, chatRecipient?.Id ?? 0)?.Thumbnail is ImageSource thumbnail)
                    frame.ShowPreview(ArtworkBackdrop.Create(thumbnail, 1) ?? thumbnail, ArtworkBackdrop.Create(thumbnail, .6));
                if (!allPhotos) frame.Width = ChatImagePreview.Fit(original).Width;
                body.Add(frame);
                BindChatPhotoInteraction(row, frame, index);
                LoadChatImage(row, frame, attachment.Data, index, attachment.MediaType == "image/gif", () =>
                {
                    row.FollowMediaResize = ChatIsAtBottom(); CaptureChatPanelAnchor(); row.Content.AnimateMediaChange();
                    frame.Stop(); body.Clear(); body.Add(FileCard()); row.ResetMediaLayout(); row.Root.InvalidateMeasure();
                });
            }
            else body.Add(FileCard());
            row.Attachments.Add(body);
        }
        if (package.GifUrl is { } gif)
        {
            var summary = ChatMediaSummaryFor(row.Message!, chatRecipient?.Id ?? 0);
            var frame = CreateChatPhoto(summary?.ImageSize ?? new(260, 190));
            if (summary?.Thumbnail is ImageSource thumbnail) frame.ShowPreview(ArtworkBackdrop.Create(thumbnail, 1) ?? thumbnail, ArtworkBackdrop.Create(thumbnail, .6));
            if (!preferences.KlipyEnabled)
                row.Attachments.Add(new ChatFileCard("GIF · KLIPY", UiText.Get("chats.gifs.disabled"), row.Message!.SenderId == me?.Id, false,
                    () => chatThreadStatus.Value = UiText.Get("chats.gifs.enableProvider")));
            else
            {
                row.Attachments.Add(frame);
                LoadKlipyImage(row, frame, gif);
            }
        }
        // Metadata and the decoded package may arrive within the same binding
        // pass. Keep the final replacement in the coalesced layout request too.
        InvalidateChatMediaLayout(row); chatMessagesView.InvalidateMeasure();
        if (follow) RequestChatBottom();
    }

    private async void LoadChatImage(ChatBubbleRow row, ChatPhotoFrame frame, byte[] bytes, int index, bool animated, Action unavailable)
    {
        var message = row.Message; var revision = chatRevision; var generation = row.MediaGeneration;
        row.Load ??= CancellationTokenSource.CreateLinkedTokenSource(ChatReadToken());
        var token = row.Load.Token;
        var image = frame.Picture;
        var mediaKey = ChatMediaCacheId(message!, chatRecipient?.Id ?? 0);
        if (ChatDecoded(mediaKey, index) is { } cached)
        {
            frame.ShowImmediate(cached.Source, cached.Backdrop);
            row.MediaLoading = false; row.RefreshDelivery();
            if (animated) StartChatAnimation(image, bytes);
            return;
        }
        var encoded = bytes.ToArray();
        try
        {
            await chatMediaGate.WaitAsync(token);
            ImageSource? source; ImageSource? backdrop;
            try
            {
                (source, backdrop) = await Task.Run(() =>
                {
                    var decoded = PrepareChatImage(encoded);
                    return (decoded, decoded == null ? null : ArtworkBackdrop.Create(decoded, .6));
                }, token);
            }
            finally { chatMediaGate.Release(); }
            if (!disposed && !token.IsCancellationRequested && row.MediaGeneration == generation && chatRevision == revision && row.Attachments.IsAncestorOf(image))
            {
                if (source != null)
                {
                    CacheChatDecoded(row.MediaKey ?? mediaKey, index, new(source, backdrop));
                    frame.Show(source, backdrop);
                    row.MediaLoading = false; row.RefreshDelivery();
                    var follow = ChatIsAtBottom();
                    row.Root.InvalidateMeasure(); chatMessagesView.InvalidateMeasure();
                    if (follow) RequestChatBottom();
                }
                else unavailable();
                if (animated && source != null) StartChatAnimation(image, encoded);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!disposed && !token.IsCancellationRequested && row.MediaGeneration == generation && chatRevision == revision && row.Attachments.IsAncestorOf(image)) unavailable();
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(encoded); }
    }
    private async void LoadKlipyImage(ChatBubbleRow row, ChatPhotoFrame frame, string url)
    {
        if (!preferences.KlipyEnabled || row.Message == null) return;
        var message = row.Message; var revision = chatRevision; var generation = row.MediaGeneration;
        row.Load ??= CancellationTokenSource.CreateLinkedTokenSource(ChatReadToken());
        using var gifRead = CancellationTokenSource.CreateLinkedTokenSource(row.Load.Token, KlipyReadToken());
        var token = gifRead.Token;
        var mediaKey = row.MediaKey ?? ChatMediaCacheId(message!, chatRecipient?.Id ?? 0);
        if (ChatDecoded(mediaKey, 0) is { } cached)
        {
            frame.IntrinsicSize = cached.Gif == null ? new(cached.Source.PixelWidth, cached.Source.PixelHeight) : ChatImagePreview.ReadSize(cached.Gif) ?? frame.IntrinsicSize;
            if (row.Content.PhotoMode) row.SetPhotoLayout(frame.IntrinsicSize);
            frame.ShowImmediate(cached.Source, cached.Backdrop);
            if (cached.Gif != null) StartChatAnimation(frame.Picture, cached.Gif);
            return;
        }
        try
        {
            var peer = chatRecipient?.Id ?? 0;
            var target = message.SenderId == chatAccountId ? peer : chatAccountId;
            var reference = ChatMediaReference.Parse(message.Body);
            var loader = GifMedia;
            var bytes = reference == null ? await klipy.DownloadAsync(url, token) :
                await loader.GetAsync(reference, url, message.SenderId, target, KlipyReadToken(), token);
            var (source, backdrop, size, thumbnail) = await Task.Run(() =>
            {
                var decoded = PrepareChatImage(bytes);
                return (decoded, decoded == null ? null : ArtworkBackdrop.Create(decoded, .6), ChatImagePreview.ReadSize(bytes), PrepareChatImage(bytes, 72, 72));
            }, token);
            if (!disposed && !token.IsCancellationRequested && row.MediaGeneration == generation && chatRevision == revision && row.Attachments.IsAncestorOf(frame))
            {
                if (source == null) throw new InvalidDataException("GIF could not be decoded.");
                row.FollowMediaResize = chatScrollBottom || chatWasAtBottom || ChatIsAtBottom();
                CaptureChatPanelAnchor(); row.Content.AnimateMediaChange();
                frame.IntrinsicSize = size ?? new(source.PixelWidth, source.PixelHeight);
                if (row.Content.PhotoMode) row.SetPhotoLayout(frame.IntrinsicSize);
                CacheChatDecoded(row.MediaKey ?? mediaKey, 0, new(source, backdrop, ChatGifAnimation.CanAnimate(bytes) ? bytes.ToArray() : null));
                var key = row.MediaKey ?? mediaKey;
                if (chatMediaSummaries.TryGetValue(key, out var summary)) AddChatMediaSummary(key, summary with { Thumbnail = thumbnail, ImageSize = frame.IntrinsicSize });
                frame.Show(source, backdrop); StartChatAnimation(frame.Picture, bytes);
                row.Root.InvalidateMeasure(); chatMessagesView.InvalidateMeasure();
                if (row.FollowMediaResize) RequestChatBottom();
                if (reference == null && ChatMediaReference.Parse(row.Message!.Body) is { } confirmed)
                    await loader.StoreAsync(confirmed, url, message.SenderId, target, bytes, token);
            }
        }
        catch (OperationCanceledException) { }
        catch
        {
            if (!disposed && row.MediaGeneration == generation && row.Attachments.IsAncestorOf(frame))
            { frame.Stop(); RenderChatMediaRetry(row); }
        }
    }
    private static ImageSource? PrepareChatImage(byte[] bytes, int maxWidth = 520, int maxHeight = 380) =>
        ChatImagePreview.Decode(bytes, maxWidth, maxHeight);
    private async Task SaveChatAttachmentAsync(string messageId, int index)
    {
        var message = chatMessageItems.FirstOrDefault(m => m.Id == messageId)?.Message;
        var peer = chatRecipient?.Id;
        if (message != null && peer != null && CachedChatMedia(message) == null)
        {
            await EnsureChatMediaAsync(message, peer.Value);
            if (chatRecipient?.Id != peer || !chatMessageItems.Any(m => m.Id == messageId)) return;
        }
        if (message == null || CachedChatMedia(message) is not { } package || index < 0 || index >= package.Attachments.Length)
        { chatThreadStatus.Value = UiText.Get("media.save.reopen"); return; }
        var attachment = package.Attachments[index]; var revision = chatRevision;
        var destination = await FileDialog.SaveFileAsync(new SaveFileDialogOptions { Owner = Window, Title = UiText.Get("chats.attachment.save"), FileName = attachment.Name }, lifetime.Token);
        if (destination == null || disposed || revision != chatRevision || CachedChatMedia(message) != package) return;
        await File.WriteAllBytesAsync(destination, attachment.Data, lifetime.Token);
        
    }
    private void AddChatMediaCache(string id, ChatMediaPackage package)
    {
        var size = package.Attachments.Sum(a => (long)a.Data.Length);
        chatMediaOrder.Remove(id);
        if (chatMediaCache.Remove(id, out var replaced))
        { chatMediaBytes -= replaced.Attachments.Sum(a => (long)a.Data.Length); if (!ReferenceEquals(replaced, package)) ClearMediaPackage(replaced); }
        while (chatMediaOrder.Count > 0 && (chatMediaCache.Count >= 16 || chatMediaBytes + size > ChatMediaCrypto.MaxPayloadBytes))
        {
            var oldest = chatMediaOrder.First!.Value; chatMediaOrder.RemoveFirst();
            if (!chatMediaCache.Remove(oldest, out var removed)) continue;
            chatMediaBytes -= removed.Attachments.Sum(a => (long)a.Data.Length);
            ClearMediaPackage(removed);
        }
        chatMediaCache[id] = package; chatMediaOrder.AddLast(id); chatMediaBytes += size;
    }
    private void ClearChatMediaCache(bool clearSummaries = false)
    {
        ++chatMediaCacheGeneration;
        foreach (var row in ChatRows) row.Clear();
        foreach (var package in chatMediaCache.Values) ClearMediaPackage(package);
        chatMediaCache.Clear(); chatMediaOrder.Clear(); chatMediaBytes = 0; chatMediaLoads.Clear(); chatMediaAutoRequested.Clear(); chatMediaAutoOrder.Clear(); chatManualMediaRequests.Clear(); chatManualMediaOrder.Clear();
        if (clearSummaries) { chatMediaSummaries.Clear(); chatMediaSummaryOrder.Clear(); }
    }
    private static void ClearMediaPackage(ChatMediaPackage package)
    { foreach (var attachment in package.Attachments) System.Security.Cryptography.CryptographicOperations.ZeroMemory(attachment.Data); }
    private static string FormatChatFileSize(long size) => size >= 1024 * 1024 ? UiText.Format("units.megabytes", size / (1024d * 1024)): size >= 1024 ? UiText.Format("units.kilobytes", size / 1024d): UiText.Format("units.bytes", size);
    private void StartChatAnimation(Image image, byte[] bytes)
    {
        if (!preferences.ChatAnimateGifs || !ChatGifAnimation.CanAnimate(bytes)) return;
        if (chatAnimations.Remove(image, out var old)) old.Dispose();
        while (chatAnimations.Count >= 6) { var first = chatAnimations.First(); first.Value.Dispose(); chatAnimations.Remove(first.Key); }
        chatAnimations[image] = new(image, bytes, () =>
        {
            if (!preferences.ChatAnimateGifs || disposed || !Window.IsActive || page.Value != Page.Chats || !image.IsVisible || image.ActualHeight <= 0) return false;
            var picker = chatGifsOpen.Value && chatGifResults.IsAncestorOf(image);
            if (!picker && !((FrameworkElement)chatColumns.Children[1]).IsVisible) return false;
            var viewport = picker ? chatGifScroll : chatMessagesView.FindVisualChild<ScrollViewer>() as ScrollViewer;
            return viewport == null || image.Bounds.Bottom > viewport.Bounds.Y && image.Bounds.Y < viewport.Bounds.Bottom;
        });
    }
    private void StopChatAnimations(FrameworkElement element)
    {
        VisualTree.Visit(element, child =>
        {
            if (child is ChatMediaSkeleton skeleton) skeleton.SetActive(false);
            if (child is ChatPhotoFrame frame) frame.Stop();
            if (child is ChatVideoFrame video) video.Stop();
            if (child is ChatMusicLoading loading) loading.Stop();
            if (child is Grid grid && chatMusicViews.TryGetValue(grid, out var music))
            { music.Row.Reset(); music.Item = null; chatMusicViews.Remove(grid); }
            if (child is Grid compactGrid && chatCompactMusicViews.TryGetValue(compactGrid, out var compact))
            { BindCompactTrackRow(compact.Row, null); compactTrackRows.Remove(compact.Row); chatCompactMusicViews.Remove(compactGrid); }
            if (child is Image image)
            { StopCardArtwork(image); if (chatAnimations.Remove(image, out var animation)) animation.Dispose(); image.Source = null; }
        });
    }
}
