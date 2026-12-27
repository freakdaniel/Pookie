using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pookie.Lyrics;

/// <summary>Availability and synchronization state of the current lyrics</summary>
public enum LyricsStatus
{
    /// <summary>A lookup is in progress</summary>
    Loading,
    /// <summary>Timestamped lines are available</summary>
    Synced,
    /// <summary>Only untimed lyrics are available</summary>
    Plain,
    /// <summary>The provider marks the track as instrumental</summary>
    Instrumental,
    /// <summary>No compatible lyrics were found</summary>
    NotFound,
    /// <summary>The provider could not complete the lookup</summary>
    Unavailable
}
/// <summary>A line positioned on the recording timeline</summary>
/// <param name="Start">Line start in seconds</param>
/// <param name="Text">Text displayed for this line</param>
public sealed record LyricsLine(double Start, string Text);
/// <summary>Parsed lyrics with optional synchronized lines</summary>
/// <param name="Source">Name of the lyrics provider</param>
/// <param name="ProviderId">Recording identifier at the provider, if known</param>
/// <param name="Title">Display title</param>
/// <param name="Artist">Artist credit</param>
/// <param name="PlainText">Untimed text used when synchronization is unavailable</param>
/// <param name="Lines">Lines ordered by playback offset</param>
/// <param name="Instrumental">Whether the recording is marked instrumental</param>
public sealed record LyricsDocument(string Source, long? ProviderId, string Title, string Artist,
    string PlainText, LyricsLine[] Lines, bool Instrumental = false)
{
    /// <summary>Distinguishes instrumental, synchronized and plain documents</summary>
    public LyricsStatus Status => Instrumental ? LyricsStatus.Instrumental : Lines.Length > 0 ? LyricsStatus.Synced : LyricsStatus.Plain;
    internal LyricsDocument ScaleTiming(double factor) =>
        this with { Lines = Lines.Select(line => line with { Start = line.Start * factor }).ToArray() };

    /// <summary>Finds the last line whose start time has passed after applying the display delay</summary>
    /// <param name="position">Playback position in seconds</param>
    /// <param name="delayMs">Positive values delay display by this many milliseconds</param>
    /// <returns>Zero-based line index, or -1 before the first timestamp</returns>
    public int ActiveLine(double position, int delayMs = 0)
    {
        var target = position - delayMs / 1000d;
        var low = 0; var high = Lines.Length - 1; var found = -1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            if (Lines[middle].Start <= target) { found = middle; low = middle + 1; }
            else high = middle - 1;
        }
        return found;
    }
}
/// <summary>Resolution outcome and the selected lyrics, when available</summary>
/// <param name="Status">Resolution outcome</param>
/// <param name="Document">Selected document, if resolution succeeded</param>
public sealed record LyricsResult(LyricsStatus Status, LyricsDocument? Document = null);
/// <summary>Provider metadata and lyrics awaiting a recording match</summary>
public sealed record LyricsCandidate
{
    /// <summary>Recording identifier assigned by the lyrics provider</summary>
    public long Id { get; init; }
    /// <summary>Track title as indexed by the provider</summary>
    public string TrackName { get; init; } = "";
    /// <summary>Artist credit used for matching</summary>
    public string ArtistName { get; init; } = "";
    /// <summary>Optional album credit for disambiguation</summary>
    public string? AlbumName { get; init; }
    /// <summary>Recording length in seconds, or zero when unknown</summary>
    [JsonConverter(typeof(LrclibDurationConverter))]
    public double Duration { get; init; }
    /// <summary>Indicates an instrumental recording with no sung text</summary>
    public bool Instrumental { get; init; }
    /// <summary>Untimed lyrics when supplied</summary>
    public string? PlainLyrics { get; init; }
    /// <summary>Timestamped LRC text when supplied</summary>
    public string? SyncedLyrics { get; init; }
    /// <summary>Parses the candidate's timed and plain lyrics, retaining provider attribution</summary>
    /// <returns>Displayable lyrics from this provider record</returns>
    public LyricsDocument ToDocument() => LrcParser.Parse(SyncedLyrics, PlainLyrics, LrclibClient.Name, Id, TrackName, ArtistName, Instrumental);
}

// LRCLIB can explicitly return null. Treat it like an omitted duration,
// which the matcher already recognizes as unknown.
internal sealed class LrclibDurationConverter : JsonConverter<double>
{
    /// <inheritdoc/>
    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Null ? 0 : reader.GetDouble();

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value);
}

/// <summary>Recording metadata used for matching and cache validation</summary>
/// <param name="TrackId">Identifier of the associated track</param>
/// <param name="Title">Display title</param>
/// <param name="Artist">Artist credit</param>
/// <param name="Duration">Recording length in seconds</param>
/// <param name="Album">Optional album credit</param>
/// <param name="TimingAvailable">Whether the recording has reliable timing information</param>
public sealed record LyricsIdentity(long TrackId, string Title, string Artist, double Duration,
    string? Album = null, bool TimingAvailable = true)
{
    /// <summary>Optional recording identifier for disambiguating provider results</summary>
    public string? Isrc { get; init; }
    /// <summary>Versioned cache fingerprint of the searchable metadata and timing availability</summary>
    public string Fingerprint => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        FormattableString.Invariant($"v7-speed-effects\n{Title}\n{Artist}\n{Duration:R}\n{Album}\n{TimingAvailable}"))));
    /// <summary>Builds distinct search variants, preferring an artist and title split when available</summary>
    /// <param name="stripParentheses">Whether to omit parenthetical title details</param>
    /// <returns>Candidate lookup keys in search order</returns>
    public LyricsQuery[] Queries(bool stripParentheses = false)
    {
        var clean = LyricsMatcher.SearchTitle(Title);
        if (stripParentheses) clean = LyricsMatcher.WithoutParentheses(clean);
        var queries = new List<LyricsQuery> { new(clean, Artist, Album, Duration) };
        if (LyricsMatcher.SplitArtistTitle(clean) is { } separator)
            queries.Insert(0, new(separator.Title, separator.Artist, Album, Duration));
        return queries.Distinct().ToArray();
    }
}
/// <summary>One provider lookup variant of a recording</summary>
/// <param name="Title">Display title</param>
/// <param name="Artist">Artist credit</param>
/// <param name="Album">Optional album credit</param>
/// <param name="Duration">Recording length in seconds</param>
public sealed record LyricsQuery(string Title, string Artist, string? Album, double Duration);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LyricsCandidate))]
[JsonSerializable(typeof(LyricsCandidate[]))]
[JsonSerializable(typeof(LyricsCacheRecord))]
internal partial class LyricsJson : JsonSerializerContext;

internal sealed record LyricsCacheRecord(string Fingerprint, DateTimeOffset At, LyricsResult Result,
    bool Complete = true, int SelectionVersion = 0, string? Isrc = null);
