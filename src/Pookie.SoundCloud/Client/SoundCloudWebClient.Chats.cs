using Pookie.Localization;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Pookie.SoundCloud;

public sealed partial class SoundCloudWebClient
{
    /// <summary>Resolves a shared music link to a library item for conversation playback</summary>
    /// <param name="url">Address of the resource to load</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Track or playlist suitable for a chat attachment</returns>
    /// <exception cref="SoundCloudException">The link does not identify a track or playlist</exception>
    public async Task<LibraryItem> ResolveChatMusicAsync(string url, CancellationToken token = default)
    {
        var item = await ResolveLinkAsync(url, token);
        return item is { Track: not null } or { Playlist: not null } ? item : throw new SoundCloudException(UiText.Get("share.link.trackOrPlaylistRequired"));
    }

    /// <summary>Tests whether the link is a recognized SoundCloud address</summary>
    /// <param name="url">Address of the resource to load</param>
    /// <returns>True if the link targets a supported SoundCloud host</returns>
    public static bool IsSoundCloudUrl(string url) => url.Length <= 4096 &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && IsSoundCloudLink(uri);

    /// <summary>Resolves a supported SoundCloud link, including mobile share links</summary>
    /// <param name="url">Address of the resource to load</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Library entry corresponding to the shared link</returns>
    /// <exception cref="SoundCloudException">The link points to an unsupported resource</exception>
    public async Task<LibraryItem> ResolveLinkAsync(string url, CancellationToken token = default)
    {
        var uri = await ExpandSoundCloudUrlAsync(url, token);
        using var document = await GetJsonAsync(Api("resolve?url=" + Uri.EscapeDataString(uri.AbsoluteUri)), token);
        var item = LibraryData.ParseItem(document.RootElement)
            ?? throw new SoundCloudException(UiText.Get("links.soundcloud.unsupportedResource"));
        if (item.Track is { } track)
            return item with { Track = await WithTierAsync(track, token).ConfigureAwait(false) };
        if (item.Playlist is { } collection)
            await goPlus.ApplyAsync(GoPlusCacheDirectory, collection.Tracks, token).ConfigureAwait(false);
        if (item.Playlist is { IsPrivate: true } playlist && PlaylistSharing.Token(playlist) == null &&
            PlaylistSharing.TokenFromUri(uri) is { } secret)
            item = item with { Playlist = playlist with { SecretToken = secret } };
        return item;
    }

    private static bool IsSoundCloudLink(Uri uri) => uri.Scheme == "https" && uri.UserInfo.Length == 0 && uri.IsDefaultPort &&
        uri.Host is "soundcloud.com" or "www.soundcloud.com" or "on.soundcloud.com";

    private async Task<Uri> ExpandSoundCloudUrlAsync(string url, CancellationToken token)
    {
        if (url.Length > 4096 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsSoundCloudLink(uri))
            throw new SoundCloudException(UiText.Get("links.soundcloud.required"));
        var visited = new HashSet<string>(StringComparer.Ordinal);
        // The API does not expand mobile share links. Read only their redirect
        // headers, without sending the account's API credentials or loading a page.
        while (uri.Host == "on.soundcloud.com")
        {
            if (visited.Count >= 5 || !visited.Add(uri.AbsoluteUri)) throw new SoundCloudException(UiText.Get("links.short.expandFailed"));
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd(DefaultUserAgent);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            var location = response.Headers.Location;
            if (response.StatusCode is not (System.Net.HttpStatusCode.MovedPermanently or System.Net.HttpStatusCode.Found or
                System.Net.HttpStatusCode.SeeOther or System.Net.HttpStatusCode.TemporaryRedirect or System.Net.HttpStatusCode.PermanentRedirect) || location == null)
                throw new SoundCloudException(UiText.Get("links.short.expandFailed"), (int)response.StatusCode);
            uri = new Uri(uri, location);
            if (uri.AbsoluteUri.Length > 4096 || !IsSoundCloudLink(uri)) throw new SoundCloudException(UiText.Get("links.short.externalDestination"));
        }
        return new UriBuilder(uri) { Fragment = "" }.Uri;
    }
    /// <summary>Reads a page of conversations for the specified account</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="cursor">Continuation cursor, or null for the first page</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Conversations and the next page cursor</returns>
    public async Task<ChatConversationPage> GetConversationsAsync(long userId, string? cursor = null, CancellationToken token = default)
    {
        using var json = await RequestChatAsync(new("list", userId, Cursor: cursor), token);
        return ParseConversations(json.RootElement, userId);
    }

    /// <summary>Reads a message page for the specified account and recipient</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="recipientId">Identifier of the other participant</param>
    /// <param name="cursor">Continuation cursor, or null for the first page</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Messages and the next page cursor</returns>
    public async Task<ChatMessagePage> GetMessagesAsync(long userId, long recipientId, string? cursor = null, CancellationToken token = default)
    {
        using var json = await RequestChatAsync(new("thread", userId, recipientId, Cursor: cursor), token);
        return ParseMessages(json.RootElement, userId, recipientId);
    }

    /// <summary>Sends the message body to the recipient and returns the resulting conversation</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="recipientId">Identifier of the other participant</param>
    /// <param name="body">Message text to send</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Conversation updated after delivery</returns>
    /// <exception cref="SoundCloudException">Delivery could not be confirmed</exception>
    public async Task<ChatConversation> SendMessageAsync(long userId, long recipientId, string body, CancellationToken token = default)
    {
        using var json = await RequestChatAsync(new("send", userId, recipientId, body), token);
        return ParseConversation(json.RootElement, userId) ?? throw new SoundCloudException(UiText.Get("chats.send.refreshBeforeRetry"));
    }

    /// <summary>Marks the conversation with the recipient as read</summary>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="recipientId">Identifier of the other participant</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>A task representing the read receipt update</returns>
    public async Task MarkConversationReadAsync(long userId, long recipientId, CancellationToken token = default)
    { using var json = await RequestChatAsync(new("read", userId, recipientId), token); }

    private Task<JsonDocument> RequestChatAsync(ChatRequest request, CancellationToken token)
    {
        if (!request.IsValid()) throw new ArgumentException(UiText.Get("chats.request.invalid"));
        if (Session?.IsValid() != true) throw new SoundCloudException(UiText.Get("auth.required.chats"));
        return (BrowserTransport ?? throw new SoundCloudException(UiText.Get("soundcloud.connection.notReady"))).RequestChatAsync(request, token);
    }

    /// <summary>Parses conversation summaries for the requested account</summary>
    /// <param name="root">Root JSON element of the response</param>
    /// <param name="userId">Account identifier for the request</param>
    /// <returns>Parsed conversation page and continuation cursor</returns>
    public static ChatConversationPage ParseConversations(JsonElement root, long userId)
    {
        var rows = ChatRows(root)?.Select(row => ParseConversation(row, userId)).OfType<ChatConversation>()
            .DistinctBy(c => c.Id).OrderByDescending(c => c.LastMessage?.SentAt).ToArray() ?? [];
        var next = ChatText(root, "next_href");
        return new(rows, next != null && ChatRequest.IsCursor(next, userId, 0) ? next : null);
    }

    /// <summary>Parses messages scoped to the requested account and recipient</summary>
    /// <param name="root">Root JSON element of the response</param>
    /// <param name="userId">Account identifier for the request</param>
    /// <param name="recipientId">Identifier of the other participant</param>
    /// <returns>Parsed messages and continuation cursor</returns>
    public static ChatMessagePage ParseMessages(JsonElement root, long userId, long recipientId)
    {
        var messages = ChatRows(root)?.Select(ParseChatMessage).OfType<ChatMessage>()
            .Where(m => m.SenderId == userId || m.SenderId == recipientId).DistinctBy(m => m.Id)
            .OrderBy(m => m.SentAt).ThenBy(m => m.Id, StringComparer.Ordinal).ToArray() ?? [];
        var next = ChatText(root, "next_href");
        return new(messages, next != null && ChatRequest.IsCursor(next, userId, recipientId) ? next : null);
    }

    private static ChatConversation? ParseConversation(JsonElement root, long userId)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("users", out var users) || users.ValueKind != JsonValueKind.Array) return null;
        var parsed = users.EnumerateArray().Select(row =>
        {
            try { return row.Deserialize(SoundCloudJson.Default.SoundCloudUser); }
            catch (JsonException) { return null; }
        }).OfType<SoundCloudUser>().ToArray();
        // Never accept another account's conversation, even from a stale browser response.
        if (!parsed.Any(u => u.Id == userId)) return null;
        var recipient = parsed.FirstOrDefault(u => u.Id > 0 && u.Id != userId);
        if (recipient == null) return null;
        var last = root.TryGetProperty("last_message", out var message) ? ParseChatMessage(message) : null;
        if (last != null && last.SenderId != userId && last.SenderId != recipient.Id) last = null;
        return new(ChatText(root, "id") ?? $"{Math.Min(userId, recipient.Id)}:{Math.Max(userId, recipient.Id)}", recipient, last,
            root.TryGetProperty("read", out var read) && read.ValueKind == JsonValueKind.True);
    }

    private static ChatMessage? ParseChatMessage(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object || ChatText(row, "content") is not { } body || body.Length > ChatRequest.MaxBodyLength) return null;
        var urn = ChatText(row, "sender_urn") ?? "";
        var sender = long.TryParse(urn.AsSpan(urn.LastIndexOf(':') + 1), out var id) ? id : 0;
        if (sender <= 0 && row.TryGetProperty("sender", out var user) && user.ValueKind == JsonValueKind.Object &&
            user.TryGetProperty("id", out var senderId) && senderId.ValueKind == JsonValueKind.Number && senderId.TryGetInt64(out id)) sender = id;
        var sent = ChatText(row, "sent_at");
        if (sender <= 0 || !DateTimeOffset.TryParse(sent, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)) return null;
        var key = ChatText(row, "id") ?? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"{sender}\n{date.UtcTicks}\n{body}"))));
        return new(key, sender, body, date);
    }

    private static JsonElement.ArrayEnumerator? ChatRows(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array) return root.EnumerateArray();
        return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("collection", out var rows) && rows.ValueKind == JsonValueKind.Array
            ? rows.EnumerateArray() : null;
    }

    private static string? ChatText(JsonElement root, string key) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var value)
        ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.ValueKind == JsonValueKind.Number ? value.GetRawText() : null : null;
}
