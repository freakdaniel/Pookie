using Pookie.Localization;
using Aprillz.MewUI;
using Pookie.SoundCloud;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed record ChatMediaPhoto(Size Size, ImageSource Source, ImageSource Blurred);
internal sealed record ChatMediaSummary(string Label, IImageSource? Thumbnail, Size? ImageSize, string Caption, ChatMediaPhoto?[]? Photos = null, MediaFile[]? Files = null, ChatReplyReference? Reply = null)
{
    /// <summary>Display label refreshed for the current interface language.</summary>
    public string Label { get => UiText.Refresh(field); init; } = Label;
}
internal sealed record ChatDecodedPhoto(ImageSource Source, ImageSource? Backdrop, byte[]? Gif = null)
{ internal long Bytes => (Gif?.Length ?? 0) + ((long)Source.PixelWidth * Source.PixelHeight + (long)(Backdrop?.PixelWidth ?? 0) * (Backdrop?.PixelHeight ?? 0)) * 4; }

/// <summary>Bounds originals, decoded images and previews separately for one chat account.</summary>
internal sealed class ChatMediaCache(Func<long?> currentPeer)
{
    private readonly Dictionary<string, ChatMediaPackage> chatMediaCache = [];
    private readonly LinkedList<string> chatMediaOrder = [];
    internal long PackageBytes { get; private set; }
    internal long Generation { get; private set; }
    internal event Action<string>? SummaryChanged;
    internal int Count => chatMediaCache.Count;

    internal readonly Dictionary<string, ChatMediaSummary> Summaries = [];
    private readonly Queue<string> chatMediaSummaryOrder = [];
    private readonly Dictionary<string, ChatDecodedPhoto> chatDecodedPhotos = [];
    private readonly LinkedList<string> chatDecodedRecency = [];
    internal long DecodedBytes { get; private set; }
    private static string ChatPhotoKey(string mediaKey, int index) => $"{mediaKey}:{index}";
    internal ChatDecodedPhoto? Photo(string mediaKey, int index)
    {
        var key = ChatPhotoKey(mediaKey, index);
        if (!chatDecodedPhotos.TryGetValue(key, out var photo)) return null;
        chatDecodedRecency.Remove(key); chatDecodedRecency.AddLast(key); return photo;
    }

    internal void StorePhoto(string mediaKey, int index, ChatDecodedPhoto photo)
    {
        var key = ChatPhotoKey(mediaKey, index);
        if (chatDecodedPhotos.Remove(key, out var old)) DecodedBytes -= old.Bytes;
        chatDecodedRecency.Remove(key);
        chatDecodedPhotos[key] = photo; DecodedBytes += photo.Bytes; chatDecodedRecency.AddLast(key);
        while (chatDecodedRecency.Count > 64 || DecodedBytes > 24 * 1024 * 1024)
        {
            var oldest = chatDecodedRecency.First!.Value; chatDecodedRecency.RemoveFirst();
            if (chatDecodedPhotos.Remove(oldest, out var removed)) DecodedBytes -= removed.Bytes;
        }
    }

    internal static string Key(ChatMessage message, long peer) => message.Id.StartsWith("local:", StringComparison.Ordinal) && ChatMediaReference.Parse(message.Body) == null
        ? $"{message.SenderId}:{peer}:{message.Id}" : $"{message.SenderId}:{peer}:{message.Body}";
    internal ChatMediaPackage? Find(ChatMessage message, long? peer = null)
    {
        var key = Key(message, peer ?? currentPeer() ?? 0);
        if (!chatMediaCache.TryGetValue(key, out var package)) return null;
        chatMediaOrder.Remove(key); chatMediaOrder.AddLast(key); return package;
    }

    internal ChatMediaSummary? SummaryFor(ChatMessage message, long peer) =>
        Summaries.GetValueOrDefault(Key(message, peer));

    internal bool HasDecoded(ChatMessage message, long peer)
    {
        var summary = SummaryFor(message, peer);
        if (summary?.Files is { Length: > 0 } files && files.All(f => !f.AsFile && f.Video is { Valid: true })) return true;
        return summary?.Photos is { Length: > 0 } photos && photos.All(p => p != null) &&
            Enumerable.Range(0, photos.Length).All(index => Photo(Key(message, peer), index) != null);
    }

    internal void SetSummary(string key, ChatMediaSummary summary)
    {
        if (!Summaries.ContainsKey(key)) chatMediaSummaryOrder.Enqueue(key);
        Summaries[key] = summary;
        SummaryChanged?.Invoke(key);
        while (chatMediaSummaryOrder.Count > 64) Summaries.Remove(chatMediaSummaryOrder.Dequeue());
    }

    internal void Store(string id, ChatMediaPackage package)
    {
        var size = package.Attachments.Sum(a => (long)a.Data.Length);
        chatMediaOrder.Remove(id);
        if (chatMediaCache.Remove(id, out var replaced))
        { PackageBytes -= replaced.Attachments.Sum(a => (long)a.Data.Length); if (!ReferenceEquals(replaced, package)) Erase(replaced); }
        while (chatMediaOrder.Count > 0 && (chatMediaCache.Count >= 16 || PackageBytes + size > ChatMediaCrypto.MaxPayloadBytes))
        {
            var oldest = chatMediaOrder.First!.Value; chatMediaOrder.RemoveFirst();
            if (!chatMediaCache.Remove(oldest, out var removed)) continue;
            PackageBytes -= removed.Attachments.Sum(a => (long)a.Data.Length);
            Erase(removed);
        }
        chatMediaCache[id] = package; chatMediaOrder.AddLast(id); PackageBytes += size;
    }

    internal void Clear(Action clearing, bool clearSummaries)
    {
        ++Generation;
        clearing();
        foreach (var package in chatMediaCache.Values) Erase(package);
        chatMediaCache.Clear(); chatMediaOrder.Clear(); PackageBytes = 0;
        if (clearSummaries) { Summaries.Clear(); chatMediaSummaryOrder.Clear(); }
    }

    internal static void Erase(ChatMediaPackage package)
    { foreach (var attachment in package.Attachments) System.Security.Cryptography.CryptographicOperations.ZeroMemory(attachment.Data); }

    internal void ClearDecoded()
    {
        chatDecodedPhotos.Clear();
        chatDecodedRecency.Clear();
        DecodedBytes = 0;
    }

    internal ChatDecodedPhoto? MovePhoto(string oldKey, string newKey, int index)
    {
        var old = ChatPhotoKey(oldKey, index);
        if (!chatDecodedPhotos.Remove(old, out var photo)) return null;
        chatDecodedRecency.Remove(old);
        DecodedBytes -= photo.Bytes;
        StorePhoto(newKey, index, photo);
        return photo;
    }
}
