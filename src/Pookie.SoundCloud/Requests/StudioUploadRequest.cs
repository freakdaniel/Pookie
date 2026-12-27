namespace Pookie.SoundCloud;

/// <summary>One step of an upload. Audio bytes and filesystem paths never enter the page</summary>
/// <param name="Kind">Stage of the upload protocol</param>
/// <param name="Name">Client-provided file name</param>
/// <param name="Bytes">Upload size in bytes</param>
/// <param name="Mime">Media type of the payload</param>
/// <param name="Artwork">Base64-encoded PNG cover image</param>
/// <param name="Uid">Upload identifier assigned by the service</param>
/// <param name="Metadata">Fields to apply to the release</param>
/// <param name="Urns">Resource identifiers associated with the upload</param>
public sealed record StudioUploadRequest(string Kind, string? Name = null, long Bytes = 0, string? Mime = null,
    string? Artwork = null, string? Uid = null, StudioMetadata? Metadata = null, string[]? Urns = null)
{
    /// <summary>Checks the payload before sending it to the upload form</summary>
    /// <returns>True if all required fields meet the protocol constraints</returns>
    public bool IsValid()
    {
        if (Kind is not ("policy" or "track") && Name != null || Kind != "policy" && (Bytes != 0 || Mime != null) ||
            Kind != "artwork" && Artwork != null || Kind != "track" && Uid != null ||
            Kind is not ("track" or "album" or "ep") && Metadata != null ||
            Kind is not ("album" or "ep") && Urns != null) return false;
        if (Kind is "policy" or "track" && (Name is not { Length: > 0 and <= 255 } || Name.Any(c => c is '/' or '\\' || char.IsControl(c)))) return false;
        return Kind switch
        {
            "policy" => Bytes is > 0 and < 4294967296 && Mime is "audio/mpeg" or "audio/mp4" or "audio/wav" or "audio/aac" or
                    "audio/ogg" or "audio/flac" or "audio/aiff",
            "artwork" => Artwork is { Length: > 0 and < 1050000 } && Artwork.StartsWith("iVBORw0KGgo", StringComparison.Ordinal)
                && Artwork.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '='),
            "track" => Uid is { Length: > 0 and <= 1024 } && !Uid.Any(char.IsControl) && Metadata?.IsValid() == true,
            "album" or "ep" => Metadata?.IsValid() == true && Urns is { Length: > 1 and <= 500 } &&
                Urns.All(IsTrackUrn) && Urns.Distinct().Count() == Urns.Length,
            _ => false
        };
    }

    /// <summary>Only confirmed track URNs can be added to a release</summary>
    /// <param name="urn">SoundCloud resource URN</param>
    /// <returns>True for a correctly formed track identifier</returns>
    public static bool IsTrackUrn(string? urn) => urn is { Length: > 18 and <= 37 } &&
        urn.StartsWith("soundcloud:tracks:", StringComparison.Ordinal) &&
        long.TryParse(urn.AsSpan(18), System.Globalization.NumberStyles.None, null, out var id) && id > 0;

    /// <inheritdoc/>
    public override string ToString() => $"Studio upload ({Kind})";
}

/// <summary>Resolved metadata of one track or release in the active user's draft</summary>
/// <param name="Title">Display title of the release</param>
/// <param name="Private">Whether to restrict access to the release</param>
/// <param name="Artist">Credited performer</param>
/// <param name="Genre">Primary musical genre</param>
/// <param name="Tags">Discovery tags</param>
/// <param name="Description">Public release description</param>
/// <param name="License">Rights and reuse designation</param>
/// <param name="Label">Record label</param>
/// <param name="PurchaseUrl">Link to purchase the recording</param>
/// <param name="ArtworkUrl">Address of the cover image</param>
/// <param name="Composer">Composition credit</param>
/// <param name="Publisher">Publishing credit</param>
/// <param name="Isrc">International Standard Recording Code</param>
/// <param name="Explicit">Whether the content is marked explicit</param>
/// <param name="PreviewSeconds">Preview setting in seconds, from 0 to 20</param>
public sealed record StudioMetadata(string Title, bool Private, string Artist, string Genre, string Tags,
    string Description, string License, string Label, string PurchaseUrl, string? ArtworkUrl = null,
    string Composer = "", string Publisher = "", string Isrc = "", bool Explicit = false, int PreviewSeconds = 20)
{
    /// <summary>Checks the payload before sending it to the upload form</summary>
    /// <returns>True if all required fields meet the protocol constraints</returns>
    public bool IsValid() => !string.IsNullOrWhiteSpace(Title) && Title.Length <= 255 &&
        Artist is { Length: <= 255 } && Genre is { Length: <= 255 } && Tags is { Length: <= 4000 } &&
        Description is { Length: <= 4000 } && Label is { Length: <= 255 } &&
        Composer is { Length: <= 255 } && Publisher is { Length: <= 255 } && Isrc is { Length: <= 12 } &&
        PreviewSeconds is >= 0 and <= 20 &&
        License is "all-rights-reserved" or "cc-by" or "cc-by-sa" or "cc-by-nd" or "cc-by-nc" or "cc-by-nc-sa" or "cc-by-nc-nd" &&
        (PurchaseUrl == "" || PurchaseUrl is { Length: <= 2000 } && Uri.TryCreate(PurchaseUrl, UriKind.Absolute, out var url)
            && url.Scheme is "https" or "http") &&
        (ArtworkUrl == null || ArtworkUrl.Length <= 4096 && Uri.TryCreate(ArtworkUrl, UriKind.Absolute, out var cover) && cover.Scheme == "https");

    /// <inheritdoc/>
    public override string ToString() => "Studio metadata";
}
