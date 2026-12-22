using Aprillz.MewUI;
using Pookie.App.Messages;
using Pookie.Localization;
using Pookie.Logging;
using Serilog.Events;

namespace Pookie.App;

/// <summary>Validates staged composer files and owns the cancellable preview of the current selection.</summary>
internal sealed class ChatAttachmentDraft : IDisposable
{
    internal readonly ChatAttachmentStaging Staging = new();
    internal readonly HashSet<string> Documents = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    internal int Generation { get; private set; }
    internal Size? ImageSize { get; private set; }
    private CancellationTokenSource? previewLoad;
    internal string[] Files = [];
    internal KlipyGif? Gif;

    internal async Task<string[]> ValidateAsync(string[] files)
    {
        var combined = Files.Concat(files).Distinct(Documents.Comparer).ToArray();
        await Task.Run(() =>
        {
            if (combined.Length > ChatMediaCrypto.MaxAttachments) throw new InvalidOperationException(UiText.Get("chats.attachments.countLimit"));
            long total = 0;
            foreach (var path in combined)
            {
                if (!Path.IsPathFullyQualified(path) || !File.Exists(path)) throw new InvalidOperationException(UiText.Get("chats.attachments.missingFile"));
                var length = new FileInfo(path).Length;
                if (length > ChatMediaCrypto.MaxFileBytes || (total += length) > ChatMediaCrypto.MaxPayloadBytes - 65536)
                    throw new InvalidOperationException(UiText.Get("chats.attachments.sizeLimits"));
            }
        });
        return combined;
    }

    internal void Select(string[] combined, string[] added, bool asDocuments)
    {
        Files = combined;
        Gif = null;
        if (asDocuments) Documents.UnionWith(added);
    }

    internal void Clear()
    {
        Files = [];
        Gif = null;
        Documents.Clear();
    }

    internal void CancelPreview()
    {
        previewLoad?.Cancel();
        previewLoad?.Dispose();
        previewLoad = null;
    }

    internal async Task PreviewAsync(KlipyClient klipy, Action<ImageSource?> show, CancellationToken lifetime)
    {
        ImageSize = null;
        CancelPreview();
        previewLoad = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        var token = previewLoad.Token;
        var generation = ++Generation;
        var path = Files.FirstOrDefault();
        var gif = Gif;
        byte[]? bytes = null;
        try
        {
            var video = path != null && MediaType(path).StartsWith("video/", StringComparison.Ordinal);
            if (path != null && (video || MediaType(path).StartsWith("image/", StringComparison.Ordinal)))
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 16384, true);
                if (stream.Length > ChatMediaCrypto.MaxFileBytes) return;
                bytes = new byte[(int)stream.Length]; await stream.ReadExactlyAsync(bytes, token);
            }
            else if (gif != null) bytes = await klipy.DownloadAsync(gif.PreviewUrl, token);
            if (bytes == null) return;
            ImageSource? source; Size? size;
            if (video)
            {
                ImageSource? poster = null;
                var info = await ChatVideoProbe.ReadAsync(bytes, token, image => poster = image);
                source = poster; size = info == null ? null : new Size(info.Width, info.Height);
            }
            else (source, size) = await Task.Run(() => (ChatImagePreview.Decode(bytes, 72, 72), ChatImagePreview.ReadSize(bytes)), token);
            if (!token.IsCancellationRequested && generation == Generation)
            { show(source); ImageSize = size; }
        }
        catch (Exception error) when (error is not OperationCanceledException || !token.IsCancellationRequested)
        { AppLog.Failure("Pookie.Chats", "Не удалось подготовить предпросмотр вложения", error, LogEventLevel.Debug); }
        finally { if (bytes != null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }

    internal static string MediaType(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg", ".png" => "image/png", ".webp" => "image/webp", ".gif" => "image/gif",
        ".mp4" => "video/mp4", ".webm" => "video/webm", ".mov" => "video/quicktime", ".mkv" => "video/x-matroska", ".avi" => "video/x-msvideo",
        ".mp3" => "audio/mpeg", ".ogg" => "audio/ogg", ".wav"=>"audio/wav", _ => "application/octet-stream"
    };

    /// <inheritdoc/>
    public void Dispose()
    {
        CancelPreview();
        Staging.Dispose();
    }
}
