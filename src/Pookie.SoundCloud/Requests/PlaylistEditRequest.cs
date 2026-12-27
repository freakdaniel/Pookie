namespace Pookie.SoundCloud;

/// <summary>One owner-scoped edit to an existing playlist</summary>
/// <param name="Kind">Operation or event discriminator</param>
/// <param name="UserId">Account acting on the resource</param>
/// <param name="PlaylistId">Numeric identifier of the target playlist</param>
/// <param name="Update">Replacement metadata and optional track order for an update</param>
/// <param name="TrackId">Identifier of the associated track</param>
/// <param name="Artwork">Base64-encoded JPEG for a cover change</param>
public sealed record PlaylistEditRequest(string Kind, long UserId, long PlaylistId, PlaylistUpdateRequest? Update = null,
    long TrackId = 0, string? Artwork = null)
{
    /// <summary>Checks ownership identifiers and the payload specific to this edit kind</summary>
    /// <returns>True if all required fields meet the protocol constraints</returns>
    public bool IsValid() => UserId is > 0 and <= 9007199254740991 && PlaylistId is > 0 and <= 9007199254740991 &&
        (Kind == "update" ? Update?.IsValid() == true && Update.UserId == UserId && Update.PlaylistId == PlaylistId && TrackId == 0 && Artwork == null :
         Update == null && (Kind is "delete" or "reset-secret" ? TrackId == 0 && Artwork == null :
         Kind == "remove" ? TrackId is > 0 and <= 9007199254740991 && Artwork == null :
         Kind == "artwork" && TrackId == 0 && Artwork is { Length: > 0 and <= 1398104 } && ValidJpeg(Artwork)));

    private static bool ValidJpeg(string value)
    {
        var buffer = new byte[value.Length * 3 / 4 + 3];
        return Convert.TryFromBase64String(value, buffer, out var count) && count is >= 4 and <= 1048576 &&
            buffer[0] == 255 && buffer[1] == 216 && buffer[count - 2] == 255 && buffer[count - 1] == 217;
    }
    /// <summary>Reports the edit kind without the submitted playlist data</summary>
    /// <returns>A diagnostic representation suitable for logging</returns>
    public override string ToString() => $"Playlist edit ({Kind}; content redacted)";
}
