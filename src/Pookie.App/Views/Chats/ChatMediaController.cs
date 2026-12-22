using Pookie.App.Storage;
using Pookie.Localization;
using Aprillz.MewUI;
using Pookie.SoundCloud;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed record ChatMediaSession(Func<long?> Account, Func<long?> Peer, Func<long> Revision,
    Func<bool> Disposed, Func<AppConfiguration> Settings, Func<CancellationToken> AccountToken,
    Func<CancellationToken> ReadToken, Func<ChatMediaHosting> Hosting, Func<KlipyClient> Klipy,
    Func<ChatHistoryStore?> History, Action<Func<Task>> Run);

/// <summary>Coalesces attachment requests, scopes reads to the active account and commits outgoing previews.</summary>
internal sealed class ChatMediaController(ChatMediaSession session, Func<ChatMessage, long, bool> visible,
    Func<ChatMessage, long, bool> visibleInThread, Func<long, CancellationToken, bool> writeCurrent) : IDisposable
{
    internal ChatMediaCache Cache { get; } = new(session.Peer);
    internal event Action? Clearing;
    internal event Action<string>? PreviewAvailable;
    internal event Action<string, ChatMediaPackage>? PackageAvailable;
    internal event Action<string>? DownloadFailed;
    internal event Action<long, string, ChatMediaPackage>? OutgoingReady;
    internal event Action<long, string, string>? OutgoingCommitted;

    private readonly SemaphoreSlim gate = new(2, 2);
    private readonly SemaphoreSlim chatMediaPreviewGate = new(4, 4);
    private ChatGifMediaCache? gifCache;
    internal void ResetGifCache() => gifCache = null;
    internal ChatGifMediaCache GifMedia => gifCache ??= new(session.Hosting().DiskCache, (url, token) => session.Klipy().DownloadAsync(url, token), session.AccountToken());
    private readonly HashSet<string> requested = [];
    internal bool IsRequested(string key) => requested.Contains(key);
    private readonly Queue<string> chatMediaAutoOrder = [];
    private readonly Dictionary<string, Task<bool>> loads = [];
    internal int ActiveLoads => loads.Count;
    private readonly HashSet<string> manual = [];
    internal bool IsManual(string key) => manual.Contains(key);
    private readonly Queue<string> chatManualMediaOrder = [];
    private CancellationTokenSource? chatAutomaticMediaCancellation, chatKlipyCancellation;
    internal bool AllowsAutomatic(ChatMessage message) => session.Settings().ChatAutoLoad || message.SenderId == session.Account();
    private CancellationToken ChatAutomaticMediaToken() => (chatAutomaticMediaCancellation ??=
        CancellationTokenSource.CreateLinkedTokenSource(session.AccountToken())).Token;
    internal CancellationToken KlipyToken() => (chatKlipyCancellation ??=
        CancellationTokenSource.CreateLinkedTokenSource(session.AccountToken())).Token;
    internal void CancelAutomatic()
    {
        using var previous = chatAutomaticMediaCancellation;
        chatAutomaticMediaCancellation = null;
        previous?.Cancel();
        requested.Clear(); chatMediaAutoOrder.Clear();
    }

    internal void CancelKlipy()
    {
        using var previous = chatKlipyCancellation;
        chatKlipyCancellation = null;
        previous?.Cancel();
    }

    internal async Task<(ImageSource? Source, byte[] Bytes)> GifPreviewAsync(string url, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            var bytes = await session.Klipy().DownloadAsync(url, token);
            return (await Task.Run(() => ChatImagePreview.Decode(bytes), token), bytes);
        }
        finally { gate.Release(); }
    }

    internal async Task<(ImageSource? Source, ImageSource? Backdrop)> DecodePhotoAsync(byte[] encoded, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            return await Task.Run(() =>
            {
                var decoded = ChatImagePreview.Decode(encoded);
                return (decoded, decoded == null ? null : ArtworkBackdrop.Create(decoded, .6));
            }, token);
        }
        finally { gate.Release(); }
    }

    internal void QueuePreview(ChatMessage message, long peer)
    {
        if (ChatMediaReference.Parse(message.Body) == null || !visible(message, peer)) return;
        if (!AllowsAutomatic(message) || Cache.HasDecoded(message, peer) || session.Account() == null) return;
        var key = ChatMediaCache.Key(message, peer);
        if (!requested.Add(key)) return;
        chatMediaAutoOrder.Enqueue(key);
        while (chatMediaAutoOrder.Count > 256) requested.Remove(chatMediaAutoOrder.Dequeue());
        session.Run(async () =>
        {
            var account = session.Account(); var generation = Cache.Generation;
            var token = ChatAutomaticMediaToken();
            try
            {
                if (Cache.SummaryFor(message, peer)?.Photos == null && account is { } id && ChatMediaReference.Parse(message.Body) is { } reference)
                {
                    ChatMediaPreview? preview = null;
                    try
                    {
                        await chatMediaPreviewGate.WaitAsync(token);
                        try { preview = await session.Hosting().DownloadPreviewAsync(reference, message.SenderId, message.SenderId == id ? peer : id, token); }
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
            if (session.Disposed() || token.IsCancellationRequested || session.Account() != account || generation != Cache.Generation) return;
            var stillVisible = visibleInThread(message, peer);
            // Inbox rows only need metadata. Originals use their own two-slot
            // background queue for messages visible in the open conversation.
            if (stillVisible && AllowsAutomatic(message) && !await EnsureAsync(message, peer, automatic: true)) return;
            requested.Remove(key);
        });
    }

    private async Task ApplyChatMediaPreviewAsync(ChatMediaPreview early, ChatMessage message, long peer, long account, long cacheGeneration, CancellationToken token)
    {
        if (Cache.Find(message, peer) != null) return;
        var cacheId = ChatMediaCache.Key(message, peer);
        var photos = await Task.Run(() => early.Images.Select(image =>
        {
            if (image == null) return null;
            var source = ImageSource.FromBgraPixels(image.ThumbWidth, image.ThumbHeight, image.Pixels.AsSpan());
            return new ChatMediaPhoto(new(image.Width, image.Height), source, ArtworkBackdrop.Create(source, 1) ?? source);
        }).ToArray(), token);
        if (session.Disposed() || token.IsCancellationRequested || session.Account() != account || cacheGeneration != Cache.Generation || Cache.Find(message, peer) != null) return;
        var first = photos.FirstOrDefault(p => p != null);
        var description = new ChatMediaPackage(early.SenderId, early.RecipientId, early.Caption,
            early.Files.Select(f => new ChatAttachment(f.Name, f.Type, [], f.AsFile, f.Video, f.Voice)).ToArray(), early.GifUrl);
        Cache.SetSummary(cacheId, new(ChatPresentation.MediaLabel(description), first?.Source, first?.Size, early.Caption, photos, early.Files, early.Reply));
        PreviewAvailable?.Invoke(cacheId);
        if (session.History() is { } history) await history.SaveMediaMetadataAsync(peer, message.Id, early.Files, early.Caption, token);
    }

    internal async Task<bool> EnsureAsync(ChatMessage message, long peer, bool automatic = false)
    {
        var key = ChatMediaCache.Key(message, peer);
        if (automatic && !AllowsAutomatic(message)) return false;
        if (!automatic && manual.Add(key))
        {
            chatManualMediaOrder.Enqueue(key);
            while (chatManualMediaOrder.Count > 256) manual.Remove(chatManualMediaOrder.Dequeue());
        }
        if (Cache.Find(message, peer) != null) return true;
        if (loads.TryGetValue(key, out var running))
        {
            var completed = await running;
            if (completed || automatic) return completed;
            if (loads.GetValueOrDefault(key) == running) loads.Remove(key);
        }
        var task = FetchChatMediaAsync(message, peer, automatic);
        loads[key] = task;
        try { return await task; }
        finally { if (loads.GetValueOrDefault(key) == task) loads.Remove(key); }
    }

    private async Task<bool> FetchChatMediaAsync(ChatMessage message, long peer, bool automatic)
    {
        if (session.Account() is not { } account || ChatMediaReference.Parse(message.Body) is not { } reference) return false;
        using var read = CancellationTokenSource.CreateLinkedTokenSource(
            automatic ? ChatAutomaticMediaToken() : session.ReadToken(), session.AccountToken());
        var token = read.Token;
        var cacheId = ChatMediaCache.Key(message, peer); var cacheGeneration = Cache.Generation;
        ChatMediaPackage? downloaded = null; var cached = false; var entered = false;
        try
        {
            await gate.WaitAsync(token);
            entered = true;
            var package = await session.Hosting().DownloadAsync(reference, message.SenderId, message.SenderId == account ? peer : account, token,
                early => Cache.SummaryFor(message, peer)?.Photos != null ? Task.CompletedTask :
                    ApplyChatMediaPreviewAsync(early, message, peer, account, cacheGeneration, token));
            downloaded = package;
            if (session.Disposed() || token.IsCancellationRequested || session.Account() != account || cacheGeneration != Cache.Generation) return false;
            var summary = await PrepareChatMediaSummaryAsync(package, token);
            // Visible GIF rows load the animation once. Do not block rendering
            // here on another complete download just for a small preview.
            if (session.Disposed() || token.IsCancellationRequested || session.Account() != account || cacheGeneration != Cache.Generation) return false;
            Cache.SetSummary(cacheId, summary);
            if (session.History() is { } history && summary.Files != null)
            {
                await history.SaveMediaMetadataAsync(peer, message.Id, summary.Files, summary.Caption ?? "", token);
                if (session.Disposed() || token.IsCancellationRequested || session.Account() != account || cacheGeneration != Cache.Generation) return false;
            }
            Cache.Store(cacheId, package);
            cached = true;
            PackageAvailable?.Invoke(cacheId, package);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch
        {
            if (session.Disposed() || token.IsCancellationRequested || session.Account() != account || cacheGeneration != Cache.Generation) return false;
            DownloadFailed?.Invoke(cacheId);
            return false;
        }
        finally
        {
            if (!cached && downloaded != null) ChatMediaCache.Erase(downloaded);
            if (entered) gate.Release();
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
                    ChatImagePreview.Decode(attachment.Data, 72, 72) is not { } source) return null;
                return new ChatMediaPhoto(size, source, ArtworkBackdrop.Create(source, 1) ?? source);
            }).ToArray();
            var first = photos.FirstOrDefault(photo => photo != null);
            return new ChatMediaSummary(ChatPresentation.MediaLabel(package), first?.Source, first?.Size, package.Caption, photos,
                package.Attachments.Select(a => new MediaFile(a.Name, a.MediaType, a.Data.Length, a.AsFile, a.Video, a.Voice)).ToArray(), package.Reply);
        }, token);
    }

    internal async Task<string> UploadAsync(ChatOutgoingItem outgoing, long peer, ChatVoiceDraft? voice,
        ChatReplyReference? reply, CancellationToken token)
    {
        var sender = outgoing.Message.SenderId;
        var attachments = new List<ChatAttachment>();
        try
        {
            foreach (var path in outgoing.Files)
            {
                await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 16384, useAsync: true);
                var length = input.Length;
                if (length > ChatMediaCrypto.MaxFileBytes || attachments.Sum(a => a.Data.Length) + length > ChatMediaCrypto.MaxPayloadBytes - 65536)
                    throw new InvalidOperationException(UiText.Get("chats.attachments.tooLarge"));

                var bytes = new byte[(int)length];
                var name = Path.GetFileName(path);
                // Register the buffer before reading so a cancelled or short read also gets erased.
                attachments.Add(new(name, ChatAttachmentDraft.MediaType(name), bytes, outgoing.Documents.Contains(path),
                    Voice: voice?.Path == path ? voice.Metadata : null));
                await input.ReadExactlyAsync(bytes, token);
                if (input.ReadByte() != -1) throw new InvalidOperationException(UiText.Get("files.changedDuringRead"));
            }

            var package = new ChatMediaPackage(sender, peer, outgoing.Draft, attachments.ToArray(), outgoing.Gif?.Url, reply);
            await PrepareOutgoingAsync(outgoing, package, peer, token);
            var reference = await session.Hosting().UploadAsync(package, token);
            var code = reference.Code;
            if (writeCurrent(sender, token)) CommitOutgoing(outgoing, package, peer, code);
            if (code.Length > 36) throw new InvalidOperationException(UiText.Get("chats.attachment.codeTooLong"));
            return code;
        }
        finally
        {
            foreach (var file in attachments) System.Security.Cryptography.CryptographicOperations.ZeroMemory(file.Data);
        }
    }

    private async Task PrepareOutgoingAsync(ChatOutgoingItem outgoing, ChatMediaPackage package, long peer, CancellationToken token)
    {
        var key = ChatMediaCache.Key(outgoing.Message, peer);
        var summary = await PrepareChatMediaSummaryAsync(package, token);
        var decoded = await Task.Run(() => package.Attachments.Select(attachment =>
        {
            if (attachment.AsFile || !attachment.MediaType.StartsWith("image/", StringComparison.Ordinal) || ChatImagePreview.Decode(attachment.Data) is not { } source) return null;
            return new ChatDecodedPhoto(source, ArtworkBackdrop.Create(source, .6));
        }).ToArray(), token);
        if (!writeCurrent(package.SenderId, token)) return;
        Cache.SetSummary(key, summary);
        for (var index = 0; index < decoded.Length; index++) if (decoded[index] is { } photo) Cache.StorePhoto(key, index, photo);
        OutgoingReady?.Invoke(peer, outgoing.Message.Id, package);
    }

    private void CommitOutgoing(ChatOutgoingItem outgoing, ChatMediaPackage package, long peer, string code)
    {
        var oldKey = ChatMediaCache.Key(outgoing.Message, peer);
        var newKey = ChatMediaCache.Key(outgoing.Message with { Body = code }, peer);
        if (Cache.Summaries.TryGetValue(oldKey, out var summary)) Cache.SetSummary(newKey, summary);
        for (var index = 0; index < Math.Max(package.Attachments.Length, package.GifUrl != null ? 1 : 0); index++)
            if (Cache.MovePhoto(oldKey, newKey, index) is { } photo)
            {
                if (package.GifUrl is { } gif && photo.Gif is { } bytes && ChatMediaReference.Parse(code) is { } reference)
                    session.Run(() => GifMedia.StoreAsync(reference, gif, package.SenderId, package.RecipientId, bytes, session.AccountToken()));
            }
        // The upload's original buffers are zeroed by its caller. Cache independent
        // originals for Save, and retain the already displayed decoded pixels.
        Cache.Store(newKey, package with { Attachments = package.Attachments.Select(a => a with { Data = a.Data.ToArray() }).ToArray() });
        OutgoingCommitted?.Invoke(peer, outgoing.Message.Id, newKey);
    }

    internal void Clear(bool clearSummaries = false)
    {
        Cache.Clear(() => Clearing?.Invoke(), clearSummaries);
        loads.Clear();
        requested.Clear();
        chatMediaAutoOrder.Clear();
        manual.Clear();
        chatManualMediaOrder.Clear();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        CancelAutomatic();
        CancelKlipy();
        Clear(clearSummaries: true);
        ResetGifCache();
    }
}
