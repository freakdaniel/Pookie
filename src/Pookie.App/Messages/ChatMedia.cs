using Pookie.Localization;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pookie.App.Messages;

internal sealed record ChatAttachment(string Name, string MediaType, byte[] Data, bool AsFile = false, ChatVideoInfo? Video = null, ChatVoiceMetadata? Voice = null);
internal sealed record ChatMediaPackage(long SenderId, long RecipientId, string Caption, ChatAttachment[] Attachments, string? GifUrl = null, ChatReplyReference? Reply=null)
{
    /// <summary>Identifies a media package without logging the attachment</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => "Chat media package (content redacted)";
}

// The key travels only in the SoundCloud DM, never in a hosting request.
internal sealed class ChatMediaReference(char provider, string objectId, byte[] key)
{
    /// <summary>Compact identifier for the attachment host</summary>
    public char Provider { get; } = provider;
    /// <summary>Opaque file identifier within the selected host</summary>
    public string ObjectId { get; } = objectId;
    /// <summary>Attachment key carried only in the conversation</summary>
    public byte[] Key { get; } = key;
    /// <summary>Canonical private reference sent to the recipient. Exclude from logs</summary>
    public string Code => $"p1:{Provider}:{ObjectId}:{Convert.ToBase64String(Key).TrimEnd('=').Replace('+', '-').Replace('/', '_')}";
    /// <summary>Download location without the conversation key</summary>
    /// <exception cref="InvalidDataException">The attachment uses an unrecognized host</exception>
    public Uri Uri => new(Provider switch
    {
        'p' => $"https://pomf2.lain.la/f/{ObjectId}.bin",
        'q' => $"https://qu.ax/x/{ObjectId}.zip",
        'c' => $"https://files.catbox.moe/{ObjectId}.bin",
        'n' => $"https://0x0.st/{ObjectId}.bin",
        'z' => $"https://0x0.st/{ObjectId}",
        _ => throw new InvalidDataException(UiText.Get("chats.attachment.unknownHost"))
    });
    /// <summary>Identifies a media reference without disclosing the key</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => "Chat media reference (key redacted)";

    /// <summary>Returns a canonical attachment reference, or null for malformed or unsupported codes</summary>
    /// <param name="code">Encoded chat attachment reference</param>
    /// <returns>Parsed media reference, or null for an unrecognized code</returns>
    public static ChatMediaReference? Parse(string? code)
    {
        if (code is not { Length: <= 36 }) return null;
        var parts = code.Split(':');
        if (parts.Length != 4 || parts[0] != "p1" || parts[1] is not ("p" or "q" or "c" or "n" or "z") ||
            parts[2].Length is < 1 or > 8 || !parts[2].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ||
            parts[3].Length != 22 || !parts[3].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return null;
        try
        {
            var result = new ChatMediaReference(parts[1][0], parts[2], Convert.FromBase64String(parts[3].Replace('-', '+').Replace('_', '/') + "=="));
            return result.Key.Length == 16 && result.Code == code ? result : null;
        }
        catch (FormatException) { return null; }
    }
}

internal static partial class ChatMediaCrypto
{
    internal const int MaxFileBytes = 16 * 1024 * 1024;
    internal const int MaxPayloadBytes = 32 * 1024 * 1024;
    internal const int MaxAttachments = 4;
    private const int HeaderSize = 32; // magic + nonce + full authentication tag

    internal static byte[] EncryptLegacy(ChatMediaPackage package, byte[] key)
    {
        Validate(package);
        var metadata = JsonSerializer.SerializeToUtf8Bytes(new MediaHeader(package.SenderId, package.RecipientId, package.Caption,
            package.Attachments.Select(a => new MediaFile(a.Name, a.MediaType, a.Data.Length, a.AsFile, a.Video, a.Voice)).ToArray(), package.GifUrl,package.Reply), ChatMediaJson.Default.MediaHeader);
        var length = checked(4 + metadata.Length + package.Attachments.Sum(a => a.Data.Length));
        if (metadata.Length > 32768 || length > MaxPayloadBytes) throw new InvalidOperationException(UiText.Get("chats.attachments.messageSizeLimit"));
        var plain = new byte[length];
        try
        {
            BinaryPrimitives.WriteInt32LittleEndian(plain, metadata.Length);
            metadata.CopyTo(plain, 4);
            var offset = 4 + metadata.Length;
            foreach (var attachment in package.Attachments) { attachment.Data.CopyTo(plain, offset); offset += attachment.Data.Length; }
            var encrypted = new byte[HeaderSize + length];
            "PKM1"u8.CopyTo(encrypted);
            RandomNumberGenerator.Fill(encrypted.AsSpan(4, 12));
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(encrypted.AsSpan(4, 12), plain, encrypted.AsSpan(HeaderSize), encrypted.AsSpan(16, 16), Context(package.SenderId, package.RecipientId));
            return encrypted;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static ChatMediaPackage DecryptLegacy(byte[] encrypted, byte[] key, long senderId, long recipientId)
    {
        if (encrypted.Length is < HeaderSize + 4 or > MaxPayloadBytes + HeaderSize || !encrypted.AsSpan(0, 4).SequenceEqual("PKM1"u8))
            throw new InvalidDataException(UiText.Get("chats.attachment.invalidFormat"));
        var plain = new byte[encrypted.Length - HeaderSize];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(encrypted.AsSpan(4, 12), encrypted.AsSpan(HeaderSize), encrypted.AsSpan(16, 16), plain, Context(senderId, recipientId));
            var metadataLength = BinaryPrimitives.ReadInt32LittleEndian(plain);
            if (metadataLength is <= 0 or > 32768 || metadataLength > plain.Length - 4) throw new InvalidDataException(UiText.Get("chats.attachment.corruptData"));
            var metadata = JsonSerializer.Deserialize(plain.AsSpan(4, metadataLength), ChatMediaJson.Default.MediaHeader)
                ?? throw new InvalidDataException(UiText.Get("chats.attachment.descriptionMissing"));
            if (metadata.SenderId != senderId || metadata.RecipientId != recipientId || metadata.Files is not { Length: <= MaxAttachments } ||
                metadata.Files.Any(f => f == null || f.Length is < 0 or > MaxFileBytes) || metadata.Files.Sum(f => (long)f.Length) != plain.Length - 4 - metadataLength)
                throw new InvalidDataException(UiText.Get("chats.attachment.wrongConversation"));
            var offset = 4 + metadataLength;
            var files = metadata.Files.Select(f => { var bytes = plain.AsSpan(offset, f.Length).ToArray(); offset += f.Length; return new ChatAttachment(f.Name, f.Type, bytes, f.AsFile, f.Video, f.Voice); }).ToArray();
            var package = new ChatMediaPackage(senderId, recipientId, metadata.Caption, files, metadata.GifUrl,metadata.Reply);
            Validate(package);
            return package;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    internal static bool IsRasterImage(byte[] bytes) =>
        bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
        bytes.Length >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255 ||
        bytes.Length >= 6 && (bytes.AsSpan(0, 6).SequenceEqual("GIF87a"u8) || bytes.AsSpan(0, 6).SequenceEqual("GIF89a"u8)) ||
        bytes.Length >= 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8);

    private static byte[] Context(long sender, long recipient) => Encoding.UTF8.GetBytes($"pookie.media.v1:{sender}:{recipient}");
    private static void Validate(ChatMediaPackage package)
    {
        if(package.Reply is {} reply && (reply.PeerId!=package.RecipientId || reply.MessageId is not {Length:>0 and <=512} || reply.Preview is not {Length:<=160}))throw new InvalidDataException(UiText.Get("chats.reply.invalid"));
        if (package.SenderId <= 0 || package.RecipientId <= 0 || package.SenderId == package.RecipientId || package.Caption == null ||
            package.Caption.Length > 20000 || package.Attachments is not { Length: <= MaxAttachments } || package.Attachments.Length == 0 && package.GifUrl == null ||
            package.Attachments.Any(a => a == null || string.IsNullOrWhiteSpace(a.Name) || a.Name.Length > 255 || a.Name.Any(char.IsControl) || a.Name.IndexOfAny(['/', '\\']) >= 0 ||
                a.MediaType == null || a.MediaType.Length > 128 || a.Data.Length > MaxFileBytes || a.Video != null && !a.Video.Valid || a.Voice != null && (!a.Voice.Valid || !a.MediaType.StartsWith("audio/",StringComparison.Ordinal))) || package.GifUrl != null && !KlipyClient.IsMediaUrl(package.GifUrl))
            throw new InvalidDataException(UiText.Get("chats.media.invalidMessage"));
    }
}

internal sealed record MediaFile(string Name, string Type, int Length, bool AsFile = false, ChatVideoInfo? Video = null, ChatVoiceMetadata? Voice = null);
internal sealed record ChatVideoInfo(int Width, int Height, long DurationMs, int ThumbWidth, int ThumbHeight, byte[] Pixels)
{
    /// <summary>Checks whether the video metadata fits the supported playback limits</summary>
    [JsonIgnore] public bool Valid => Width is > 0 and <= 8192 && Height is > 0 and <= 8192 &&
        DurationMs is >= 0 and <= 86400000 && ThumbWidth is > 0 and <= 32 && ThumbHeight is > 0 and <= 32 &&
        Pixels != null && Pixels.Length == ThumbWidth * ThumbHeight * 4;
    internal ChatMediaThumbnail Thumbnail() => new(Width, Height, ThumbWidth, ThumbHeight, Pixels.ToArray());
}
internal sealed record MediaHeader(long SenderId, long RecipientId, string Caption, MediaFile[] Files, string? GifUrl, ChatReplyReference? Reply=null);
[JsonSerializable(typeof(MediaHeader))]
internal partial class ChatMediaJson : JsonSerializerContext;
