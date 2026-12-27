using Pookie.App.Playback;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal enum QueueBlockKind
{
    /// <summary>Playable entry</summary>
    Track,
    /// <summary>Playback source heading</summary>
    Source,
    /// <summary>Manually queued items heading</summary>
    Upcoming,
    /// <summary>Context entries heading</summary>
    Context,
    /// <summary>Vertical separation between groups</summary>
    Spacer
}
internal sealed record QueueBlock(string Key, QueueBlockKind Kind, SoundCloudTrack? Track = null, string Title = "", string Subtitle = "", long? EntryId = null);

/// <summary>Maps a queue snapshot to headings and rows without losing repeated track occurrences</summary>
internal readonly record struct ExpandedQueueItems(QueueBlock[] Blocks, string? CurrentKey, SoundCloudTrack[] Upcoming)
{
    internal static ExpandedQueueItems From(PlaybackQueueSnapshot state, string queueOriginTitle, string queueOriginKind)
    {
        var upcoming = state.Upcoming.Select(entry => entry.Track).ToArray();
        static QueueBlock TrackBlock(PlaybackEntry entry) => new($"entry:{entry.EntryId}", QueueBlockKind.Track, entry.Track, EntryId: entry.EntryId);
        var next = new List<QueueBlock> { new("start-space", QueueBlockKind.Spacer) };
        next.AddRange(state.History.Select(TrackBlock));
        var manualCurrent = state.Current?.Origin == PlaybackEntryOrigin.Manual;
        var recommendedCurrent = state.Current?.Origin == PlaybackEntryOrigin.Recommendation;
        next.Add(new("source", QueueBlockKind.Source,
            Title: manualCurrent ? UiText.Get("player.nowPlaying") : UiText.Refresh(state.Context?.Title ?? queueOriginTitle),
            Subtitle: manualCurrent ? "" : recommendedCurrent ? UiText.Get("queue.source.related") : UiText.Refresh(state.Context?.Subtitle ?? queueOriginKind)));
        var currentBlock = state.Current is { } playing ? TrackBlock(playing) : null;
        if (currentBlock != null) next.Add(currentBlock);
        if (state.Recommendations.Count == 0 || state.ManualUpcoming.Count + state.Forward.Count + state.ContextUpcoming.Count > 0)
            next.Add(new("upcoming", QueueBlockKind.Upcoming,
                Title: state.ManualUpcoming.Count > 0 ? UiText.Get("queue.addedByYou") :
                    upcoming.Length > 0 ? UiText.Get("common.next") : UiText.Get("queue.empty.next")));
        next.AddRange(state.ManualUpcoming.Select(TrackBlock));
        if (state.ManualUpcoming.Count > 0 && state.ContextUpcoming.Count + state.Forward.Count > 0)
            next.Add(new("context", QueueBlockKind.Context, Title: UiText.Get("queue.heading")));
        next.AddRange(state.Forward.Select(TrackBlock));
        next.AddRange(state.ContextUpcoming.Select(TrackBlock));
        if (state.Recommendations.Count > 0)
        {
            next.Add(new("recommendations", QueueBlockKind.Context, Title: state.Context?.Kind == PlaybackContextKind.Radio ? UiText.Get("radio.upNext") : UiText.Get("queue.related.upNext")));
            next.AddRange(state.Recommendations.Select(TrackBlock));
        }
        next.Add(new("end-space", QueueBlockKind.Spacer));
        return new(next.ToArray(), currentBlock?.Key, upcoming);
    }
}
