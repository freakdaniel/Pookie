using Pookie.SoundCloud;

namespace Pookie.App.Playback;

internal enum RepeatMode
{
    /// <summary>Stop after the last item</summary>
    Off,
    /// <summary>Loop the playback context</summary>
    Context,
    /// <summary>Loop the current recording</summary>
    Track
}
internal enum PlaybackContextKind
{
    /// <summary>Individual recording</summary>
    Track,
    /// <summary>Liked tracks</summary>
    Likes,
    /// <summary>Playlist order</summary>
    Playlist,
    /// <summary>Album order</summary>
    Album,
    /// <summary>Artist catalog</summary>
    Artist,
    /// <summary>Activity stream</summary>
    Feed,
    /// <summary>Suggested tracks</summary>
    Recommendations,
    /// <summary>Listening history</summary>
    History,
    /// <summary>Recently accessed items</summary>
    Recent,
    /// <summary>Track station</summary>
    Radio,
    /// <summary>Search results</summary>
    Search
}
internal enum PlaybackEntryOrigin
{
    /// <summary>Part of the original selection</summary>
    Context,
    /// <summary>Queued explicitly by the listener</summary>
    Manual,
    /// <summary>Suggested after the selection</summary>
    Recommendation
}
internal enum PlaybackPreparation
{
    /// <summary>Resolving the playback source</summary>
    Preparing,
    /// <summary>Source ready for playback</summary>
    Ready,
    /// <summary>Source preparation failed</summary>
    Failed,
    /// <summary>Playback stopped</summary>
    Stopped
}
internal sealed record PlaybackContext(string Key, string Title, string Subtitle, string? NextHref = null, bool LibraryCursor = false, PlaybackContextKind Kind = PlaybackContextKind.Track, string? ResourceUrn = null, string? Filter = null);
internal sealed record PlaybackEntry(long EntryId, SoundCloudTrack Track, PlaybackEntryOrigin Origin, int SourceIndex = -1);
internal sealed record PlaybackQueueSnapshot(long SourceVersion, PlaybackContext? Context, PlaybackEntry? Current,
    IReadOnlyList<PlaybackEntry> Source, IReadOnlyList<PlaybackEntry> ManualUpcoming,
    IReadOnlyList<PlaybackEntry> ContextUpcoming, IReadOnlyList<PlaybackEntry> History,
    IReadOnlyList<PlaybackEntry> Forward, RepeatMode Repeat, bool Shuffle, PlaybackPreparation Preparation,
    IReadOnlyList<PlaybackEntry> Recommendations, bool RecommendationsExhausted, bool AutoContinue = true)
{
    internal IEnumerable<PlaybackEntry> Upcoming => ManualUpcoming.Concat(Forward).Concat(ContextUpcoming).Concat(Recommendations);
    internal bool CanLoadRecommendations => (AutoContinue || Context?.Kind == PlaybackContextKind.Radio) && Context is { NextHref: null } &&
        TrackFilter.Normalize(Context.Filter) == null &&
        Repeat == RepeatMode.Off && !RecommendationsExhausted && ContextUpcoming.Count <= 5 && Recommendations.Count < PlaybackQueue.RecommendationLimit;
    internal bool CanNext => ManualUpcoming.Count + Forward.Count + ContextUpcoming.Count > 0 ||
        (AutoContinue || Context?.Kind == PlaybackContextKind.Radio) && Repeat == RepeatMode.Off && Recommendations.Count > 0 ||
        Context?.NextHref != null || Repeat == RepeatMode.Context && Source.Count > 0;
    internal bool CanPrevious => Current != null;
}

// Only this model decides the next entry. Pages and audio preparation consume its
// snapshot; a track ID is metadata, never the identity of a queue position.
internal sealed class PlaybackQueue
{
    internal const int RecommendationLimit = 3;
    private readonly Random random;
    private readonly List<PlaybackEntry> source = [], upcoming = [], manual = [], history = [], forward = [], recommendations = [];
    private readonly HashSet<string> loadedSourceCursors = [];
    private int nextSourceIndex;
    private bool recommendationsExhausted;
    private long entrySequence;
    private PlaybackQueueSnapshot? snapshot;
    internal long SourceVersion { get; private set; }
    internal PlaybackContext? Context { get; private set; }
    internal PlaybackEntry? Current { get; private set; }
    internal RepeatMode Repeat { get; private set; }
    internal bool Shuffle { get; private set; }
    internal bool AutoContinue { get; private set; } = true;
    internal PlaybackPreparation Preparation { get; private set; } = PlaybackPreparation.Stopped;

    private readonly Func<bool>? hasGoPlus;

    internal PlaybackQueue(Random? random = null, Func<bool>? hasGoPlus = null)
    {
        this.random = random ?? Random.Shared;
        this.hasGoPlus = hasGoPlus;
    }

    internal bool CanPlay(SoundCloudTrack track) => !track.IsGoPlus || hasGoPlus?.Invoke() == true;

    internal PlaybackQueueSnapshot Snapshot => snapshot ??= new(SourceVersion, Context, Current,
        Copy(source), Copy(manual), Copy(upcoming), Copy(history), Copy(forward), Repeat, Shuffle, Preparation,
        Copy(recommendations), recommendationsExhausted, AutoContinue);

    internal PlaybackEntry StartContext(PlaybackContext context, IEnumerable<SoundCloudTrack> tracks, int selectedIndex, bool preserveManual = false)
    {
        var data = tracks as SoundCloudTrack[] ?? tracks.ToArray();
        if (selectedIndex < 0 || selectedIndex >= data.Length) throw new ArgumentOutOfRangeException(nameof(selectedIndex));
        var retainedManual = preserveManual ? manual.ToArray() : [];
        Clear(); Context = context with { Filter = TrackFilter.Normalize(context.Filter) }; manual.AddRange(retainedManual);
        // SourceIndex remains the occurrence's position in the original list,
        // including gaps excluded by the filter and duplicate track IDs.
        var matches = TrackFilter.CreateMatcher(Context.Filter);
        for (var index = 0; index < data.Length; index++)
        {
            if (index != selectedIndex && (!CanPlay(data[index]) || !matches(data[index]))) continue;
            var entry = NewEntry(data[index], PlaybackEntryOrigin.Context, index);
            source.Add(entry);
            if (index == selectedIndex) Current = entry;
            else if (Shuffle || index > selectedIndex) upcoming.Add(entry);
        }
        nextSourceIndex = data.Length;
        if (Shuffle) Mix(upcoming);
        Preparation = PlaybackPreparation.Preparing; Changed();
        return Current!;
    }

    internal void Clear()
    {
        ++SourceVersion; Context = null; Current = null;
        source.Clear(); upcoming.Clear(); manual.Clear(); history.Clear(); forward.Clear(); recommendations.Clear(); recommendationsExhausted = false;
        loadedSourceCursors.Clear(); nextSourceIndex = 0;
        Preparation = PlaybackPreparation.Stopped; Changed();
    }

    internal void SetShuffle(bool enabled)
    {
        if (Shuffle == enabled) return;
        Shuffle = enabled;
        if (enabled) Mix(upcoming);
        else upcoming.Sort((a, b) => a.SourceIndex.CompareTo(b.SourceIndex));
        Changed();
    }
    internal void SetRepeat(RepeatMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        if (Repeat == mode) return;
        // Repeat changes advancement policy, not the retained visible queue.
        Repeat = mode; Changed();
    }
    internal PlaybackEntry Enqueue(SoundCloudTrack track, bool next = false)
    {
        recommendations.RemoveAll(entry => TrackIdentity.Matches(entry.Track, track));
        var entry = NewEntry(track, PlaybackEntryOrigin.Manual);
        if (next) manual.Insert(0, entry); else manual.Add(entry);
        Changed(); return entry;
    }
    internal bool RemoveManual(long entryId)
    {
        var removed = manual.RemoveAll(entry => entry.EntryId == entryId) > 0;
        if (removed) Changed(); return removed;
    }
    internal bool MoveManual(long entryId, int destination)
    {
        var index = manual.FindIndex(entry => entry.EntryId == entryId);
        if (index < 0 || destination < 0 || destination >= manual.Count) return false;
        var entry = manual[index]; manual.RemoveAt(index); manual.Insert(destination, entry);
        Changed(); return true;
    }
    internal void ClearManual() { manual.Clear(); Changed(); }
    internal void SetAutoContinue(bool enabled)
    {
        if (AutoContinue == enabled) return;
        AutoContinue = enabled;
        if (Context?.Kind != PlaybackContextKind.Radio) recommendations.Clear();
        recommendationsExhausted = false; Changed();
    }
    internal void RemoveUnavailableRecommendation(long trackId)
    {
        if (recommendations.RemoveAll(entry => entry.Track.Id == trackId) > 0) Changed();
    }

    internal PlaybackEntry? Next(bool naturalEnd = false)
    {
        if (naturalEnd && Preparation != PlaybackPreparation.Failed && Repeat == RepeatMode.Track && Current != null)
        { Preparation = PlaybackPreparation.Preparing; Changed(); return Current; }
        PlaybackEntry? next = TakeFirst(manual) ?? TakeFirst(forward) ?? TakeFirst(upcoming);
        var repeatsFailure = Preparation == PlaybackPreparation.Failed && source.Count == 1 && source[0].Track.Id == Current?.Track.Id;
        if (next == null && Context?.NextHref == null && Repeat == RepeatMode.Context && source.Count > 0 && !repeatsFailure)
        {
            // A new cycle creates fresh occurrences so played rows and repeated
            // tracks never share a retained key in the UI.
            var cycle = source.Select(entry => NewEntry(entry.Track, PlaybackEntryOrigin.Context, entry.SourceIndex)).ToList();
            if (Shuffle) Mix(cycle);
            upcoming.AddRange(cycle); next = TakeFirst(upcoming);
        }
        if (next == null && (AutoContinue || Context?.Kind == PlaybackContextKind.Radio) && Context?.NextHref == null && Repeat == RepeatMode.Off) next = TakeFirst(recommendations);
        if (next == null) { Preparation = PlaybackPreparation.Stopped; Changed(); return null; }
        if (Current != null && Preparation != PlaybackPreparation.Failed) history.Add(Current);
        Current = next; recommendationsExhausted = false; Preparation = PlaybackPreparation.Preparing; Changed(); return next;
    }

    internal PlaybackEntry? Previous()
    {
        if (history.Count == 0) return Current;
        if (Current != null && Preparation != PlaybackPreparation.Failed) forward.Insert(0, Current);
        Current = history[^1]; history.RemoveAt(history.Count - 1);
        Preparation = PlaybackPreparation.Preparing; Changed(); return Current;
    }

    internal PlaybackEntry? Select(long entryId)
    {
        if (Current?.EntryId == entryId) return Current;
        var past = history.FindIndex(entry => entry.EntryId == entryId);
        if (past >= 0)
        {
            while (history.Count > past) Previous();
            return Current;
        }
        var ahead = forward.FindIndex(entry => entry.EntryId == entryId);
        if (ahead >= 0)
        {
            if (Current != null && Preparation != PlaybackPreparation.Failed) history.Add(Current);
            history.AddRange(forward.Take(ahead));
            Current = forward[ahead]; forward.RemoveRange(0, ahead + 1);
            Preparation = PlaybackPreparation.Preparing; Changed(); return Current;
        }
        var index = manual.FindIndex(entry => entry.EntryId == entryId);
        PlaybackEntry? selected;
        if (index >= 0) { selected = manual[index]; manual.RemoveAt(index); }
        else
        {
            index = upcoming.FindIndex(entry => entry.EntryId == entryId);
            if (index >= 0)
            {
                selected = upcoming[index];
                if (Shuffle) upcoming.RemoveAt(index); else upcoming.RemoveRange(0, index + 1);
            }
            else
            {
                index = recommendations.FindIndex(entry => entry.EntryId == entryId);
                if (index < 0) return null;
                selected = recommendations[index]; recommendations.RemoveRange(0, index + 1); upcoming.Clear();
            }
        }
        if (Current != null && Preparation != PlaybackPreparation.Failed) history.Add(Current);
        Current = selected; forward.Clear(); recommendationsExhausted = false; Preparation = PlaybackPreparation.Preparing; Changed(); return selected;
    }

    internal bool AppendRecommendations(long version, IEnumerable<SoundCloudTrack> tracks, bool? exhausted = null)
    {
        if (version != SourceVersion || !Snapshot.CanLoadRecommendations) return false;
        var data = tracks.ToArray();
        var reserved = new TrackIdentity(source.Concat(manual).Concat(history).Concat(forward).Concat(recommendations)
            .Append(Current).OfType<PlaybackEntry>().Select(entry => entry.Track));
        foreach (var track in data)
        {
            if (recommendations.Count >= RecommendationLimit) break;
            if (track.Id > 0 && CanPlay(track) && reserved.Add(track)) recommendations.Add(NewEntry(track, PlaybackEntryOrigin.Recommendation));
        }
        recommendationsExhausted = exhausted ?? data.Length == 0;
        Changed(); return true;
    }

    internal bool Append(long version, string cursor, TrackPage page)
    {
        if (version != SourceVersion || Context?.NextHref != cursor) return false;
        var matches = TrackFilter.CreateMatcher(Context.Filter);
        var added = page.Tracks.Select((track, index) => (track, index))
            .Where(item => CanPlay(item.track) && matches(item.track))
            .Select(item => NewEntry(item.track, PlaybackEntryOrigin.Context, nextSourceIndex + item.index)).ToList();
        nextSourceIndex += page.Tracks.Length;
        source.AddRange(added);
        if (Shuffle) Mix(added);
        upcoming.AddRange(added);
        loadedSourceCursors.Add(cursor);
        Context = Context with { NextHref = page.NextHref is { } next && !loadedSourceCursors.Contains(next) ? next : null };
        Changed(); return true;
    }
    internal void SetPreparation(long entryId, PlaybackPreparation state, SoundCloudTrack? resolved = null)
    {
        if (Current?.EntryId != entryId) return;
        if (resolved != null) Current = Current with { Track = resolved };
        Preparation = state; Changed();
    }
    private PlaybackEntry NewEntry(SoundCloudTrack track, PlaybackEntryOrigin origin, int index = -1) => new(++entrySequence, track, origin, index);
    private static System.Collections.ObjectModel.ReadOnlyCollection<PlaybackEntry> Copy(List<PlaybackEntry> entries) => Array.AsReadOnly(entries.ToArray());
    private void Changed() => snapshot = null;
    private void Mix(List<PlaybackEntry> entries) => random.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(entries));
    private static PlaybackEntry? TakeFirst(List<PlaybackEntry> entries)
    {
        if (entries.Count == 0) return null;
        var entry = entries[0]; entries.RemoveAt(0); return entry;
    }
}
