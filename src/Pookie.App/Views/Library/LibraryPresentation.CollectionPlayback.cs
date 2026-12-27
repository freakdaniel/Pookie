using System.Runtime.CompilerServices;
using Aprillz.MewUI.Controls;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class LibraryPresentation
{
    // Sidebar tiles are rebuilt independently of virtualized library cards.
    // Weak references let both share playback state without retaining removed tiles.
    internal readonly ConditionalWeakTable<Button, CollectionCardView> CollectionPlaybackViews = new();

    internal long CollectionPlaybackRequest { get; private set; }

    internal CollectionCardView CollectionCard(Button root) =>
        CollectionPlaybackViews.TryGetValue(root, out var card) ? card : throw new InvalidOperationException("Collection card is not registered.");

    internal void RefreshCollectionCardsPlayback()
    {
        foreach (var (_, card) in CollectionPlaybackViews) RefreshCollectionCardPlayback(card);
    }

    internal void RefreshCollectionCardPlayback(CollectionCardView card, bool animate = true)
    {
        var selected = card.Item is { } item && (item.Playlist != null
            ? Ui.PlaybackState.CurrentTrack != null && Ui.Queue.State.Context?.Key == item.Key
            : item.Track != null && item.Track.Id == Ui.PlaybackState.CurrentTrack?.Id);
        card.Playback.PlaybackButton!.IsEnabled = card.Item?.Track is not { } track || Ui.Queue.State.CanPlay(track);
        card.Playback.SetPlaying(selected, Ui.PlaybackState.IsPlaying.Value, animate);
    }

    internal async Task EnqueueLibraryCollectionAsync(LibraryItem item)
    {
        if (!Ui.Identity.CanUseWorkspace || Ui.Runtime.Api.Session is not { } session) return;
        var sourceVersion = Ui.Queue.State.SourceVersion;
        var detail = Ui.LibraryView.State.Details.GetValueOrDefault(item.Key) ?? await Ui.Runtime.Api.GetCollectionDetailAsync(item, Ui.Runtime.Lifetime.Token);
        if (Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session || Ui.Queue.State.SourceVersion != sourceVersion) return;
        Ui.LibraryView.State.Details[item.Key] = detail;
        var page = detail.Tracks;
        var tracks = new List<SoundCloudTrack>(page.Tracks);
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        while (page.NextHref is { } cursor)
        {
            if (!cursors.Add(cursor)) throw new SoundCloudException(UiText.Get("collection.tracks.loadFailed"));
            page = await Ui.Runtime.Api.GetNextPageAsync(cursor, Ui.Runtime.Lifetime.Token);
            if (Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session || Ui.Queue.State.SourceVersion != sourceVersion) return;
            tracks.AddRange(page.Tracks);
        }
        EnqueueCollectionTracks(tracks);
    }

    internal void EnqueueCollectionTracks(IEnumerable<SoundCloudTrack> tracks)
    {
        var added = false;
        var restricted = false;
        foreach (var track in tracks)
        {
            if (!Ui.Queue.State.CanPlay(track)) { restricted = true; continue; }
            Ui.Queue.State.Enqueue(track, false); added = true;
        }
        if (added) Ui.Queue.RefreshQueue();
        Ui.Navigation.Status.Value = added ? UiText.Get("queue.status.tracksAdded") :
            restricted ? UiText.Get("audio.stream.goPlusRequired") : UiText.Get("collection.tracks.empty");
    }

    internal async Task PlayLibraryCollectionAsync(LibraryItem item)
    {
        if (!Ui.Identity.CanUseWorkspace || item.Playlist == null) return;
        var request = BeginCollectionPlayback();
        if (Ui.Queue.State.Context?.Key == item.Key && Ui.PlaybackState.CurrentTrack != null) { await Ui.ToggleAsync(); return; }
        var session = Ui.Runtime.Api.Session; var sourceVersion = Ui.Queue.State.SourceVersion; var generation = Ui.PlaybackState.PlayGeneration;
        var detail = Ui.LibraryView.State.Details.GetValueOrDefault(item.Key) ?? await Ui.Runtime.Api.GetCollectionDetailAsync(item, Ui.Runtime.Lifetime.Token);
        if (Ui.Runtime.IsDisposed || request != CollectionPlaybackRequest || Ui.Runtime.Api.Session != session ||
            sourceVersion != Ui.Queue.State.SourceVersion || generation != Ui.PlaybackState.PlayGeneration) return;
        Ui.LibraryView.State.Details[item.Key] = detail;
        var tracks = detail.Tracks.Tracks;
        if (tracks.Length == 0) { Ui.Navigation.Status.Value = UiText.Get("playlist.tracks.empty"); return; }
        var index = Array.FindIndex(tracks, Ui.Queue.State.CanPlay);
        if (index < 0) { Ui.Navigation.Status.Value = UiText.Get("audio.stream.goPlusRequired"); return; }
        Ui.Queue.StartQueueContext(PlaybackContexts.FromCollection(detail), tracks, tracks[index], index);
        await Ui.PlayAsync(tracks[index]);
    }

    internal long BeginCollectionPlayback() => ++CollectionPlaybackRequest;
}
