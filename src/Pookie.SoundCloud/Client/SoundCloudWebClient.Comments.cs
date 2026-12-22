using Pookie.Localization;
using System.Text.Json;

namespace Pookie.SoundCloud;

public sealed partial class SoundCloudWebClient
{
    /// <summary>Posts a comment, optionally anchored at a track offset in milliseconds.</summary>
    public async Task<SoundCloudComment> CreateTrackCommentAsync(long trackId, string body, double? timestamp = null, CancellationToken token = default)
    {
        var request = new CommentWriteRequest("create", trackId, body.Trim(), timestamp);
        using var document = await WriteCommentDocumentAsync(request, token);
        var result = GraphObject(GraphData(document), "createTrackComment");
        if (!result.TryGetProperty("comment", out var row) || row.ValueKind != JsonValueKind.Object)
            throw new SoundCloudException(UiText.Get("soundcloud.comment.postUnconfirmed"));
        var comment = ParseGraphComment(row);
        if (comment.Id <= 0 || string.IsNullOrWhiteSpace(comment.Body))
            throw new SoundCloudException(UiText.Get("soundcloud.comment.postUnconfirmed"));
        return comment;
    }

    /// <summary>Deletes a comment after checking the viewer's identity.</summary>
    public async Task DeleteTrackCommentAsync(long trackId, SoundCloudComment comment, long viewerId, CancellationToken token = default)
    {
        if (viewerId <= 0 || comment.User?.Id != viewerId)
            throw new SoundCloudException(UiText.Get("comments.delete.ownOnly"));
        using var document = await WriteCommentDocumentAsync(new("delete", trackId, CommentId: comment.Id), token);
        if (!GraphData(document).TryGetProperty("deleteTrackComment", out var deleted) || deleted.ValueKind != JsonValueKind.True)
            throw new SoundCloudException(UiText.Get("soundcloud.comment.deleteUnconfirmed"));
    }

    private async Task<JsonDocument> WriteCommentDocumentAsync(CommentWriteRequest request, CancellationToken token)
    {
        if (!request.IsValid()) throw new ArgumentException(UiText.Get("comments.invalid"));
        if (Session?.IsValid() != true) throw new SoundCloudException(UiText.Get("auth.required.postComment"));
        if (BrowserTransport is not { } browser) throw new SoundCloudException(UiText.Get("soundcloud.browser.disconnected"));
        var document = await browser.WriteCommentAsync(request, token);
        if (document.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
        {
            document.Dispose();
            throw new SoundCloudException(UiText.Get("soundcloud.comment.actionRejected"));
        }
        return document;
    }
}
