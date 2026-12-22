using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Playback;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyGlobalPlaybackUiAsync()
    {
        var savedPlayer = _playbackState.AudioPlayer;
        _playback.PollTimer.Stop(); _playbackState.AudioPlayer = new QueueVerificationPlayer();
        try
        {
            await _account.ShowWorkspaceAsync();
            Window.WindowSize = WindowSize.Resizable(1160, 1000, minWidth: 1000, minHeight: 680);
            var data = Enumerable.Range(1, 3).Select(id => new SoundCloudTrack
            { Id = id, Title = "Recording " + id, Duration = 12000, User = new() { Id = 77, Username = "Artist" } }).ToArray();
            var cover = ImageSource.FromBytes(ArtworkFixtureBitmap(184));
            foreach (var track in data) _artwork.Loader.LibraryCoverCache[track.Id] = cover;
            _runtime.Api.Session = new("fixture", "fixture-token", "Test");
            _runtime.Api.BrowserTransport = new GlobalPlaybackTransport();
            _identity.User = new() { Id = 42, Username = "Fixture" };
            _queue.Shuffle.Value = false; _queue.State.SetAutoContinue(false); _queue.State.SetRepeat(RepeatMode.Off);
            _queue.StartQueueContext(new("original-source", "Original source", "Fixture"), data, data[0]);
            await _playback.PlayAsync(data[0]);
            var version = _queue.State.SourceVersion;
            var occurrence = _queue.State.Current!.EntryId;

            foreach (var mode in Enum.GetValues<TrackViewMode>())
            {
                _libraryView.State.Likes = new(data, null); _likes.ShowLibraryTracks(); _libraryView.State.LikesMode.Value = mode;
                _likes.LikedFilter.Text = "Artist"; _likes.RefreshLikedPlayback();
                await WaitForLikedLayoutAsync(() => ActiveLibraryButton(mode) is { ActualWidth: > 0 });
                if (mode == TrackViewMode.Cards && !_likes.LikedTiles.Values.Any(tile => tile.Track?.Id == 1 && tile.ShowsPause) ||
                    mode == TrackViewMode.Waveform && !_rowState.LikedRows.Values.Any(row => row.Track?.Id == 1 && row.ShowsPause) ||
                    mode == TrackViewMode.List && !_rowState.CompactTrackRows.Any(row => row.Track?.Id == 1 && row.Overlay.ShowsPause))
                    throw new InvalidOperationException("A content view hid the globally active recording behind its local filter.");
                var button = ActiveLibraryButton(mode)!;
                var art = mode == TrackViewMode.Cards ? _likes.LikedTiles.Values.First(tile => tile.Track?.Id == 1).Cover :
                    mode == TrackViewMode.List ? _rowState.CompactTrackRows.First(row => row.Track?.Id == 1 && _likes.LikedCompactList.IsAncestorOf(row.Root)).Cover : null;
                RouteWaveformPointer(art?.Bounds.Center ?? button.Bounds.Center);
                await WaitForLikedLayoutAsync(() => button.IsHitTestVisible);
                RouteWaveformClick(button.Bounds.Center);
                await WaitForLikedLayoutAsync(() => !_playbackState.IsPlaying.Value);
                AssertOrigin();
                RouteWaveformClick(button.Bounds.Center);
                await WaitForLikedLayoutAsync(() => _playbackState.IsPlaying.Value);
                if (mode == TrackViewMode.Waveform) await _rows.SeekLikedTrackAsync(data[0], .25);
                AssertOrigin();
            }

            await _navigation.PageCoordinator.LoadAsync(new(Page.Search, Search: "another query", Section: SearchSection.Tracks), _ =>
            {
                _searchState.Section.Value = SearchSection.Tracks; _search.SetSearchResults(new(data.Select(LibraryItem.FromTrack).ToArray(), null));
                return Task.CompletedTask;
            });
            await WaitForLikedLayoutAsync(() => _search.SearchViews.Values.Any(v => v.LibraryTrack?.Track?.Id == 1 && v.LibraryTrack.ShowsPause));
            await _rows.SeekLikedTrackAsync(data[0], .5); AssertOrigin();

            await _navigation.PageCoordinator.LoadAsync(new(Page.Feed), _ =>
            {
                _feed.State = new(data.Select(track => new FeedEntry("global-" + track.Id, LibraryItem.FromTrack(track), track.User, "track", null)).ToArray(), null, _runtime.Api.Session, true);
                _feed.RenderFeed(); return Task.CompletedTask;
            });
            await WaitForLikedLayoutAsync(() => _feed.FeedViews.Values.Any(v => v.Track?.Track?.Id == 1 && v.Track.ShowsPause));
            await _feed.SeekFeedTrackAsync(data[0], .3); AssertOrigin();
            await _feed.PlayFeedTrackAsync(data[0]); AssertOrigin();
            if (_playbackState.IsPlaying.Value) throw new InvalidOperationException("Feed play button restarted the active recording instead of pausing.");
            await _feed.PlayFeedTrackAsync(data[0]);

            var user = data[0].User!;
            await _navigation.PageCoordinator.LoadAsync(new(Page.UserProfile, Item: LibraryItemRules.ForUser(user)), _ =>
            {
                _profiles.SelectedSection.Value = UserSection.Overview;
                _profiles.ProfileState = new(user, new() { [UserSection.Overview] = new(data.Select(LibraryItem.FromTrack).ToArray(), null) }, [], [], [], false, LinksLoaded: true);
                _profiles.RenderUserProfile(); return Task.CompletedTask;
            });
            await _profiles.SeekUserTrackAsync(data[0], .4); AssertOrigin();
            await _profiles.PlayUserTrackAsync(data[0]); AssertOrigin();
            if (_playbackState.IsPlaying.Value) throw new InvalidOperationException("Profile play button changed the source instead of pausing.");
            await _profiles.PlayUserTrackAsync(data[0]);

            var playlist = new SoundCloudPlaylist { Id = 91, Title = "Album", IsAlbum = true, User = user, Tracks = data, TrackCount = data.Length };
            var item = LibraryData.FromPlaylist(playlist);
            _libraryView.State.Details[item.Key] = new(item, new(data, null));
            await _profiles.PlayUserPlaylistTrackAsync(item, data[0]); AssertOrigin();
            await _profiles.PlayUserPlaylistTrackAsync(item, data[0]); AssertOrigin();
            await _profiles.PlayUserPlaylistTrackAsync(item, data[1]);
            if (_queue.State.Context is not { Kind: PlaybackContextKind.Album, ResourceUrn: "soundcloud:playlists:91" } ||
                _queue.State.Current?.Track.Id != 2 || !_queue.State.Snapshot.Source.Select(e => e.Track.Id).SequenceEqual([1L, 2L, 3L]))
                throw new InvalidOperationException("Selecting another preview recording lost its full collection/history context.");
            await VerifyCollectionEnqueueAsync(data, item);
            Console.WriteLine("GLOBAL_PLAYBACK_UI_OK: all library views and cross-page search/feed/profile controls, global active recording, pause/resume/seek retain source and occurrence, different-track collection selection and atomic paginated enqueue");

            Button? ActiveLibraryButton(TrackViewMode mode) => mode switch
            {
                TrackViewMode.Cards => _likes.LikedTiles.Values.FirstOrDefault(tile => tile.Track?.Id == 1)?.PlaybackButton,
                TrackViewMode.Waveform => _rowState.LikedRows.Values.FirstOrDefault(row => row.Track?.Id == 1 && row.Root.FindVisualRoot() == Window)?.PlayButton,
                _ => _rowState.CompactTrackRows.FirstOrDefault(row => row.Track?.Id == 1 && _likes.LikedCompactList.IsAncestorOf(row.Root))?.PlaybackButton
            };
            void AssertOrigin()
            {
                if (_queue.State.SourceVersion != version || _queue.State.Current?.EntryId != occurrence || _queue.State.Context?.Key != "original-source" ||
                    !_queue.State.Snapshot.Source.Select(e => e.Track.Id).SequenceEqual([1L, 2L, 3L]))
                    throw new InvalidOperationException("A control for the globally active recording replaced the original queue.");
            }
        }
        finally { _playbackState.AudioPlayer = savedPlayer; }
    }

    private async Task VerifyCollectionEnqueueAsync(SoundCloudTrack[] data, LibraryItem item)
    {
        var transport = new GlobalPlaybackTransport(); _runtime.Api.BrowserTransport = transport;
        _queue.State.ClearManual();
        _libraryView.State.Details[item.Key] = new(item, new([data[0], data[0]], GlobalPlaybackTransport.Page));
        await _profiles.EnqueueUserPlaylistAsync(item);
        if (!_queue.State.Snapshot.ManualUpcoming.Select(e => e.Track.Id).SequenceEqual([1L, 1L, 2L, 3L]))
            throw new InvalidOperationException("Shared collection enqueue lost pages, order or intentional duplicate occurrences.");
        _queue.State.ClearManual();
        _libraryView.State.Details[item.Key] = new(item, new([], null));
        await _profiles.EnqueueUserPlaylistAsync(item);
        if (_queue.State.Snapshot.ManualUpcoming.Count != 0 || _navigation.Status.Value != "В подборке пока нет треков.")
            throw new InvalidOperationException("Empty collection enqueue misreported success.");
        transport.Cycle = true; _libraryView.State.Details[item.Key] = new(item, new([data[0]], GlobalPlaybackTransport.Page));
        try { await _profiles.EnqueueUserPlaylistAsync(item); throw new InvalidOperationException("Cursor cycle was not rejected."); }
        catch (SoundCloudException) { }
        if (_queue.State.Snapshot.ManualUpcoming.Count != 0) throw new InvalidOperationException("Failed pagination left a partial manual queue.");
        transport.Cycle = false; transport.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var enqueue = _profiles.EnqueueUserPlaylistAsync(item);
        _queue.StartQueueContext(new("new-source", "New source", "Fixture"), data, data[0]);
        transport.Hold.SetResult(); await enqueue;
        if (_queue.State.Snapshot.ManualUpcoming.Count != 0) throw new InvalidOperationException("A stale enqueue resurrected additions in a newer source.");
    }

    private sealed class GlobalPlaybackTransport : ISoundCloudBrowserTransport
    {
        internal const string Page = "https://api-v2.soundcloud.com/tracks?cursor=enqueue";
        internal bool Cycle;
        internal TaskCompletionSource? Hold;
        public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken token = default)
        {
            if (Hold != null) await Hold.Task;
            return JsonDocument.Parse(uri.AbsolutePath == "/tracks" ?
                "{\"collection\":[{\"id\":2,\"title\":\"Second\"},{\"id\":3,\"title\":\"Third\"}],\"next_href\":" + (Cycle ? JsonSerializer.Serialize(Page) : "null") + "}" :
                "{\"collection\":[],\"next_href\":null}");
        }
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken token = default) => Task.CompletedTask;
    }
}
