using System.Globalization;

namespace Pookie.SoundCloud;

/// <summary>Optional changes to playlist metadata. A <see langword="null"/> value preserves the existing field</summary>
/// <param name="Permalink">URL slug. A supplied value must be nonempty</param>
/// <param name="Genre">Genre label. An empty value clears it</param>
/// <param name="TagList">Editable tags. An empty value clears them</param>
/// <param name="ReleaseDate">Calendar date in yyyy-MM-dd format, or an empty value to clear it</param>
/// <param name="PlaylistType">Release category, such as album or playlist. An empty string is invalid</param>
/// <param name="PurchaseUrl">HTTP or HTTPS purchase link, or an empty value to clear it</param>
/// <param name="LabelName">Record label, or an empty value to clear it</param>
/// <param name="License">Supported license identifier. An empty string is invalid</param>
public sealed record PlaylistMetadataUpdate(string? Permalink = null, string? Genre = null, string? TagList = null,
    string? ReleaseDate = null, string? PlaylistType = null, string? PurchaseUrl = null, string? LabelName = null, string? License = null)
{
    /// <summary>True when at least one field was supplied, including explicit clears</summary>
    /// <returns>True if the update contains at least one change</returns>
    public bool HasChanges() => Permalink != null || Genre != null || TagList != null || ReleaseDate != null ||
        PlaylistType != null || PurchaseUrl != null || LabelName != null || License != null;
    /// <summary>Checks field lengths, date format, allowed values and purchase link</summary>
    /// <returns>True if all required fields meet the protocol constraints</returns>
    public bool IsValid() =>
        (Permalink == null || Permalink.Length is > 0 and <= 255 && Permalink.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) &&
        Text(Genre, 255) && Text(TagList, 4000) && Text(LabelName, 255) &&
        (ReleaseDate == null || ReleaseDate == "" || DateOnly.TryParseExact(ReleaseDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) &&
        (PlaylistType == null || PlaylistType is "playlist" or "album" or "ep" or "single" or "compilation") &&
        (PurchaseUrl == null || PurchaseUrl == "" || PurchaseUrl.Length <= 2000 && Uri.TryCreate(PurchaseUrl, UriKind.Absolute, out var url) &&
            url.Scheme is "http" or "https" && url.UserInfo.Length == 0) &&
        (License == null || License is "all-rights-reserved" or "no-rights-reserved" or "cc-by" or "cc-by-sa" or "cc-by-nd" or "cc-by-nc" or "cc-by-nc-sa" or "cc-by-nc-nd" or "cc0");
    private static bool Text(string? value, int max) => value == null || value.Length <= max && !value.Any(char.IsControl);
}
