using Pookie.Localization;
using System.Runtime.CompilerServices;
using Aprillz.MewUI.Controls;
using Pookie.App.Playback;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    // Sidebar tiles are rebuilt independently of virtualized library cards.
    // Weak references let both share playback state without retaining removed tiles.
    private readonly ConditionalWeakTable<Button, CollectionCardView> collectionPlaybackViews = new();
    private long collectionPlaybackRequest;

    private CollectionCardView CollectionCard(Button root) =>
        collectionPlaybackViews.TryGetValue(root, out var card) ? card : throw new InvalidOperationException("Collection card is not registered.");

    private void RefreshCollectionCardsPlayback()
    {
        foreach (var (_, card) in collectionPlaybackViews) RefreshCollectionCardPlayback(card);
    }

    private void RefreshCollectionCardPlayback(CollectionCardView card, bool animate = true)
    {
        var selected = card.Item is { } item && (item.Playlist != null
            ? current != null && playbackQueue.Context?.Key == item.Key
            : item.Track != null && item.Track.Id == current?.Id);
        card.Playback.SetPlaying(selected, isPlaying.Value, animate);
    }

    private async Task EnqueueLibraryCollectionAsync(LibraryItem item)
    {
        if (!CanUseWorkspace || api.Session is not { } session) return;
        var sourceVersion = playbackQueue.SourceVersion;
        var detail = libraryState.Details.GetValueOrDefault(item.Key) ?? await api.GetCollectionDetailAsync(item, lifetime.Token);
        if (disposed || api.Session != session || playbackQueue.SourceVersion != sourceVersion) return;
        libraryState.Details[item.Key] = detail;
        var page = detail.Tracks;
        var tracks = new List<SoundCloudTrack>(page.Tracks);
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        while (page.NextHref is { } cursor)
        {
            if (!cursors.Add(cursor)) throw new SoundCloudException(UiText.Get("collection.tracks.loadFailed"));
            page = await api.GetNextPageAsync(cursor, lifetime.Token);
            if (disposed || api.Session != session || playbackQueue.SourceVersion != sourceVersion) return;
            tracks.AddRange(page.Tracks);
        }
        EnqueueCollectionTracks(tracks);
    }

    private void EnqueueCollectionTracks(IEnumerable<SoundCloudTrack> tracks)
    {
        var added = false;
        foreach (var track in tracks) { playbackQueue.Enqueue(track, false); added = true; }
        if (added) RefreshQueue();
        status.Value = added ? UiText.Get("queue.status.tracksAdded") : UiText.Get("collection.tracks.empty");
    }

    private async Task PlayLibraryCollectionAsync(LibraryItem item)
    {
        if (!CanUseWorkspace || item.Playlist == null) return;
        var request = ++collectionPlaybackRequest;
        if (playbackQueue.Context?.Key == item.Key && current != null) { await ToggleAsync(); return; }
        var session = api.Session; var sourceVersion = playbackQueue.SourceVersion; var generation = playGeneration;
        var detail = libraryState.Details.GetValueOrDefault(item.Key) ?? await api.GetCollectionDetailAsync(item, lifetime.Token);
        if (disposed || request != collectionPlaybackRequest || api.Session != session ||
            sourceVersion != playbackQueue.SourceVersion || generation != playGeneration) return;
        libraryState.Details[item.Key] = detail;
        var tracks = detail.Tracks.Tracks;
        if (tracks.Length == 0) { status.Value = UiText.Get("playlist.tracks.empty"); return; }
        StartQueueContext(CollectionPlaybackContext(detail), tracks, tracks[0], 0);
        await PlayAsync(tracks[0], queueAdvance: true);
    }

    private static PlaybackContext CollectionPlaybackContext(CollectionDetail detail) => new(detail.Item.Key, detail.Item.Title,
        detail.Item.IsAlbum ? UiText.Get("queue.source.album") : UiText.Get("queue.source.playlist"), detail.Tracks.NextHref,
        Kind: detail.Item.IsAlbum ? PlaybackContextKind.Album : PlaybackContextKind.Playlist,
        ResourceUrn: PlaybackHistoryContextUrn(detail.Item));
}
