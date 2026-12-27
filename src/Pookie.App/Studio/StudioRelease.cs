using Pookie.SoundCloud;

namespace Pookie.App;

internal enum StudioReleaseType
{
    /// <summary>Full-length release</summary>
    Album,
    /// <summary>Extended play release</summary>
    Ep,
    /// <summary>Independent track uploads</summary>
    Separate
}
internal enum StudioField
{
    /// <summary>Artist credit</summary>
    Artist,
    /// <summary>Musical genre</summary>
    Genre,
    /// <summary>Discovery tags</summary>
    Tags,
    /// <summary>Public description</summary>
    Description,
    /// <summary>Record label</summary>
    Label,
    /// <summary>External purchase link</summary>
    PurchaseUrl
}

internal sealed class StudioTrack(StudioAudioFile file)
{
    internal StudioAudioFile File { get; set; } = file;
    internal string Title { get; set; } = file.Title;
    internal string Isrc { get; set; } = "";
    internal string Composer { get; set; } = "";
    internal string Publisher { get; set; } = "";
    internal bool Explicit { get; set; }
    internal Dictionary<StudioField, string> Overrides { get; } = [];
}

// A track owns its edits, even after reordering or replacing its audio. An explicit
// empty override is different from inheriting the release's value.
internal sealed class StudioRelease
{
    private readonly List<StudioTrack> tracks = [];
    private readonly Dictionary<StudioField, string> shared = [];
    internal IReadOnlyList<StudioTrack> Tracks => tracks;
    internal bool Multiple => tracks.Count > 1;
    internal StudioReleaseType Type { get; set; }
    internal bool HasRelease => Multiple && Type != StudioReleaseType.Separate;
    internal bool IsPrivate { get; set; } = true;
    internal string Title { get; set; } = "";

    internal StudioRelease(IReadOnlyList<StudioAudioFile> files, string artist)
    {
        if (files.Count == 0) throw new ArgumentException("Expected at least one audio file.", nameof(files));
        shared[StudioField.Artist] = files[0].Artist ?? artist;
        shared[StudioField.Genre] = files[0].Genre ?? "";
        if (files[0].Album is { } album && files.All(f => f.Album == album)) Title = album;
        Add(files);
    }

    internal string Get(StudioField field, StudioTrack? track = null) =>
        track != null && track.Overrides.TryGetValue(field, out var value) ? value : shared.GetValueOrDefault(field, "");

    internal void Set(StudioField field, string value, StudioTrack? track = null)
    {
        if (track == null) shared[field] = value;
        else track.Overrides[field] = value;
    }

    internal void Add(IEnumerable<StudioAudioFile> files)
    {
        foreach (var file in files)
        {
            var track = new StudioTrack(file);
            if (file.Artist is { } artist && artist != Get(StudioField.Artist)) Set(StudioField.Artist, artist, track);
            if (file.Genre is { } genre && genre != Get(StudioField.Genre)) Set(StudioField.Genre, genre, track);
            tracks.Add(track);
        }
    }

    internal void Move(StudioTrack track, int delta)
    {
        var index = tracks.IndexOf(track);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= tracks.Count) return;
        tracks.RemoveAt(index);
        tracks.Insert(target, track);
    }

    internal void Remove(StudioTrack track)
    {
        if (!Multiple || !tracks.Remove(track)) return;
        if (tracks.Count != 1) return;
        // The last track becomes the main editor. Preserve its resolved metadata.
        foreach (var (key, value) in tracks[0].Overrides) shared[key] = value;
        tracks[0].Overrides.Clear();
    }

    internal long Bytes => tracks.Sum(t => t.File.Bytes);
    private TimeSpan KnownDuration => TimeSpan.FromTicks(tracks.Sum(t => t.File.Duration?.Ticks ?? 0));
    internal TimeSpan? Duration => tracks.Any(t => t.File.Duration == null) ? null : KnownDuration;

    internal string? Warning(UploadQuota? quota)
    {
        if (!Multiple) return tracks[0].File.Warning(quota);
        if (tracks.Any(t => t.File.Duration?.TotalHours > 24)) return "studio.tooLong";
        if (quota is { UnlimitedDuration: false, UploadSecondsLeft: int left } &&
            (left <= 0 || KnownDuration > TimeSpan.FromSeconds(left))) return "studio.batchQuota";
        if (Duration == null) return "studio.unknownDuration";
        return quota is { UnlimitedDuration: true } or { UploadSecondsLeft: not null } ? null : "studio.unknownQuota";
    }
}
