using System.Text.RegularExpressions;
using System.Globalization;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Formats playlist details for collections, profile posts and the feed.</summary>
internal static partial class PlaylistMetadata
{
    internal static string MixArtists(SoundCloudPlaylist playlist, SoundCloudTrack[] tracks)
    {
        if (playlist.Description is { Length: > 0 and <= 240 } description && description.Contains(',') && !description.Contains('\n')) return description.Trim();
        if (!string.IsNullOrWhiteSpace(playlist.ShortDescription)) return playlist.ShortDescription.Trim();
        return string.Join(", ", tracks.Select(track => track.User?.Username).Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(5));
    }

    internal static string[] MixTags(SoundCloudPlaylist playlist, SoundCloudTrack[] tracks)
    {
        var tagList = TagPattern().Matches(playlist.TagList ?? "")
            .Select(match => match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value);
        return new[] { playlist.Genre }.Concat(playlist.Tags ?? []).Concat(tagList)
            .Concat(tracks.Select(track => track.Genre).Where(genre => !string.IsNullOrWhiteSpace(genre))
                .GroupBy(genre => genre!.Trim(), StringComparer.OrdinalIgnoreCase).OrderByDescending(group => group.Count()).Select(group => group.Key))
            .Where(tag => !string.IsNullOrWhiteSpace(tag)).Select(tag => tag!.Trim().TrimStart('#'))
            .Where(tag => tag.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
    }

    internal static int TrackCount(SoundCloudPlaylist playlist) => Math.Max(playlist.TrackCount, playlist.Tracks?.Length ?? 0);

    internal static string PublicationDate(string? value)
    {
        if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)) return "";
        var days = Math.Max(0, (DateTimeOffset.UtcNow - date).TotalDays);
        return days < 1 ? UiText.Get("time.today") : days < 30 ? UiText.Format("time.ago.days", (int)days): date.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture);
    }

    [GeneratedRegex("\"([^\"]+)\"|(\\S+)")]
    private static partial Regex TagPattern();
}
