using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Playback;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyFilteredQueueUiAsync()
    {
        var previousPlayer = _playbackState.AudioPlayer; var previousLoader = _queue.QueueLoader;
        _playback.PollTimer.Stop(); _playbackState.AudioPlayer = new QueueVerificationPlayer();
        try
        {
            await _account.ShowWorkspaceAsync();
            Window.WindowSize = WindowSize.Resizable(1160, 1000, minWidth: 1000, minHeight: 680);
            SoundCloudTrack Track(long id, string title, string author) => new()
            { Id = id, Title = title, Duration = 12000, User = new() { Id = 7, Username = author } };
            var data = new[] { Track(1, "Другой трек", "Другой артист"), Track(2, "Первая", "T-Fest"),
                Track(3, "Ещё один", "Другой артист"), Track(4, "Вторая T-Fest", "Исполнитель"), Track(5, "Третья", "T-Fest") };
            _queue.Shuffle.Value = false; _queue.State.SetRepeat(RepeatMode.Off); _queue.State.SetAutoContinue(false);
            foreach (var mode in Enum.GetValues<TrackViewMode>())
            {
                _playbackState.CurrentTrack = null; _likes.LikedFilter.Text = ""; await WaitForLikedLayoutAsync(() => !_likes.LikedFilterDebounce.Pending);
                _libraryView.State.Likes = new(data, null); _likes.ShowLibraryTracks();
                _libraryView.State.LikesMode.Value = mode; _likes.LikedFilter.Text = " t-fEST "; await WaitForLikedLayoutAsync(() => !_likes.LikedFilterDebounce.Pending);
                await ClickFilteredTrackAsync(mode, collection: false, 4);
                await WaitForLikedLayoutAsync(() => _playbackState.CurrentTrack?.Id == 4 && _playbackState.AudioReady);
                AssertSource([2, 4, 5], 3);
                await _queue.SkipAsync(1);
                if (_playbackState.CurrentTrack?.Id != 5) throw new InvalidOperationException("Library Next left the filtered results.");
                await _queue.SkipAsync(-1);
                if (_playbackState.CurrentTrack?.Id != 4) throw new InvalidOperationException("Library Previous lost the filtered history.");
                var version = _queue.State.SourceVersion;
                _likes.LikedFilter.Text = ""; await WaitForLikedLayoutAsync(() => !_likes.LikedFilterDebounce.Pending);
                if (version != _queue.State.SourceVersion) throw new InvalidOperationException("Editing the filter replaced a playing queue.");
                AssertSource([2, 4, 5], 3);
                await ClickFilteredTrackAsync(mode, collection: false, 4);
                await WaitForLikedLayoutAsync(() => !_playbackState.IsPlaying.Value);
                if (version != _queue.State.SourceVersion) throw new InvalidOperationException("Pausing the active recording after a filter edit replaced its queue.");
                AssertSource([2, 4, 5], 3);
                await ClickFilteredTrackAsync(mode, collection: false, 5);
                await WaitForLikedLayoutAsync(() => _playbackState.CurrentTrack?.Id == 5 && _playbackState.AudioReady);
                AssertSource([1, 2, 3, 4, 5], 4);
                if (_queue.State.Context?.Filter != null) throw new InvalidOperationException("A different track kept the previous filter.");
                if (mode == TrackViewMode.Waveform)
                {
                    _likes.LikedFilter.Text = "T-Fest"; await WaitForLikedLayoutAsync(() => !_likes.LikedFilterDebounce.Pending);
                    await _rows.SeekLikedTrackAsync(data[3], .25);
                    AssertSource([2, 4, 5], 3);
                }
            }

            var playlist = new SoundCloudPlaylist { Id = 11, Title = "Filtered playlist", TrackCount = 5, Tracks = data,
                User = new() { Id = 7, Username = "Fixture" } };
            var item = LibraryData.FromPlaylist(playlist);
            var restricted = Track(6, "Last Christmas", "Wham!") with { MonetizationModel = "SUB_HIGH_TIER", Policy = "SNIP" };
            var duplicates = new[] { restricted, data[1], data[2], data[3], data[1] };
            _navigation.PageCoordinator.Begin(new(Page.LibraryCollection, Item: item));
            _libraryView.State.Details[item.Key] = new(item, new(duplicates, null));
            _libraryView.State.Collection = new(duplicates.Select(LibraryItem.FromTrack).ToArray(), null);
            _libraryView.State.Title.Value = item.Title; _library.RenderLibrarySection();
            foreach (var mode in Enum.GetValues<TrackViewMode>())
            {
                _playbackState.CurrentTrack = null; _libraryView.State.CollectionMode.Value = mode; _collection.CollectionFilter.Text = "T-Fest"; await WaitForLikedLayoutAsync(() => !_collection.CollectionFilterDebounce.Pending);
                _collection.RefreshCollectionTracks();
                await ClickFilteredTrackAsync(mode, collection: true, 2, position: 4);
                await WaitForLikedLayoutAsync(() => _playbackState.CurrentTrack?.Id == 2 && _playbackState.AudioReady);
                AssertSource([2, 4, 2], 4);
                _queue.State.SetRepeat(RepeatMode.Context);
                await _queue.SkipAsync(1);
                AssertSource([2, 4, 2], 1);
                if (mode == TrackViewMode.Waveform)
                {
                    await _collection.SeekCollectionTrackAsync(data[1], 4, .25);
                    AssertSource([2, 4, 2], 1);
                }
                _queue.State.SetRepeat(RepeatMode.Off);
                var version = _queue.State.SourceVersion;
                _collection.CollectionFilter.Text = ""; await WaitForLikedLayoutAsync(() => !_collection.CollectionFilterDebounce.Pending);
                if (version != _queue.State.SourceVersion) throw new InvalidOperationException("Collection filter changed an existing queue.");
                await _collection.PlayDisplayedCollectionAsync();
                AssertSource([2, 3, 4, 2], 1);
                await WaitForLikedLayoutAsync(() => mode switch
                {
                    TrackViewMode.Cards => _collection.CollectionTrackTiles.Values.Any(e => e.Tile.Track == restricted &&
                        e.Tile.GoPlusBadge.ActualWidth > 0 && !e.Tile.PlaybackButton.IsEnabled),
                    TrackViewMode.Waveform => _collection.CollectionWaveRows.Values.Any(e => e.Row.Track == restricted &&
                        e.Row.GoPlusBadge.ActualWidth > 0 && !e.Row.PlayButton.IsEnabled),
                    _ => _rowState.CompactTrackRows.Any(r => r.Track == restricted && _collection.CollectionTrackList.IsAncestorOf(r.Root) &&
                        r.GoPlusBadge.ActualWidth > 0 && !r.PlaybackButton.IsEnabled)
                });
                CaptureUiPreview("go-plus-" + mode);
                version = _queue.State.SourceVersion;
                await _collection.PlayCollectionTrackAsync(restricted, 0);
                _queue.EnqueueTrack(restricted, next: true);
                if (version != _queue.State.SourceVersion || _playbackState.CurrentTrack?.Id != 2 || _playbackState.Loading.Value ||
                    _queue.State.Snapshot.Upcoming.Any(entry => entry.Track.IsGoPlus))
                    throw new InvalidOperationException("Go+ selection changed playback without a subscription.");
                _collection.CollectionFilter.Text = "ничего не найдено"; await WaitForLikedLayoutAsync(() => !_collection.CollectionFilterDebounce.Pending);
                await WaitForLoginFrameAsync();
                version = _queue.State.SourceVersion;
                await _collection.PlayDisplayedCollectionAsync();
                if (_collection.CollectionPlay.IsEnabled || version != _queue.State.SourceVersion)
                    throw new InvalidOperationException("Empty collection results started unrelated tracks.");
            }

            // More than four unmatching pages must not end a filtered queue.
            var calls = 0;
            using var loader = new PlaybackQueueLoader(_queue.State, (context, cursor, token) =>
            {
                if (context.Filter != "T-Fest") throw new InvalidOperationException("Pagination lost its captured filter.");
                ++calls;
                return Task.FromResult(new TrackPage(calls < 7 ? [data[0]] : [data[3]], calls < 7 ? "page" + calls : null));
            }, _queue.RefreshQueue, _runtime.Lifetime.Token);
            _queue.QueueLoader = loader;
            _queue.StartQueueContext(new("filtered-pages", "T-Fest", "Фильтр", "page0", Filter: "T-Fest"), [data[1]], data[1]);
            await _playback.PlayAsync(data[1]);
            _navigation.PageCoordinator.Begin(new(Page.Home));
            _libraryView.State.LikesFilter = "Другой"; _libraryView.State.CollectionFilter = "Другой";
            await _queue.SkipAsync(1);
            if (calls != 7 || _playbackState.CurrentTrack?.Id != 4 || _queue.State.Current?.SourceIndex != 7 || _queue.State.Context?.Filter != "T-Fest")
                throw new InvalidOperationException("Filtered pagination stopped early or followed the newly visible page/filter.");
            Console.WriteLine("FILTERED_QUEUE_UI_OK: all three views, filtered source for a different recording, global pause/seek without source changes, original duplicate positions, next/previous, changed/empty filters, repeat and seven-page continuation after navigation");
        }
        finally { _playbackState.AudioPlayer = previousPlayer; _queue.QueueLoader = previousLoader; }

        void AssertSource(long[] expected, int selected)
        {
            if (!_queue.State.Snapshot.Source.Select(e => e.Track.Id).SequenceEqual(expected) || _queue.State.Current?.SourceIndex != selected)
                throw new InvalidOperationException($"Filtered source mismatch: ids={string.Join(',', _queue.State.Snapshot.Source.Select(e => e.Track.Id))}, position={_queue.State.Current?.SourceIndex}, expected={string.Join(',', expected)}/{selected}.");
        }
    }

    private async Task ClickFilteredTrackAsync(TrackViewMode mode, bool collection, long id, int? position = null)
    {
        await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady);
        _shellControls.ShellScroll.SetScrollOffsets(0, SmoothScroll.Maximum(_shellControls.ShellScroll));
        await WaitForLoginFrameAsync();
        Button? button = null; Image? cover = null;
        await WaitForLikedLayoutAsync(() =>
        {
            button = null; cover = null;
            if (collection)
            {
                if (mode == TrackViewMode.Cards && _collection.CollectionTrackTiles.Values.FirstOrDefault(e => e.Tile.Track?.Id == id && e.Position == position) is { Tile: { } tile })
                { button = tile.PlaybackButton; cover = tile.Cover; }
                if (mode == TrackViewMode.Waveform && _collection.CollectionWaveRows.Values.FirstOrDefault(e => e.Row.Track?.Id == id && e.Position == position) is { Row: { } row }) button = row.PlayButton;
                if (mode == TrackViewMode.List && _rowState.CompactTrackRows.FirstOrDefault(r => _collection.CollectionTrackList.IsAncestorOf(r.Root) && r.Track?.Id == id && r.SourceIndex == position) is { } compact)
                { button = compact.PlaybackButton; cover = compact.Cover; }
            }
            else
            {
                if (mode == TrackViewMode.Cards && _likes.LikedTiles.Values.FirstOrDefault(t => t.Track?.Id == id) is { } tile)
                { button = tile.PlaybackButton; cover = tile.Cover; }
                if (mode == TrackViewMode.Waveform && _rowState.LikedRows.Values.FirstOrDefault(r => _likes.LikedList.IsAncestorOf(r.Root) && r.Track?.Id == id) is { } row) button = row.PlayButton;
                if (mode == TrackViewMode.List && _rowState.CompactTrackRows.FirstOrDefault(r => _likes.LikedCompactList.IsAncestorOf(r.Root) && r.Track?.Id == id) is { } compact)
                { button = compact.PlaybackButton; cover = compact.Cover; }
            }
            return button is { ActualWidth: > 0, ActualHeight: > 0 } && button.Bounds.IntersectsWith(_shellControls.ShellScroll.Bounds);
        });
        await WaitForLikedLayoutAsync(() =>
        {
            RouteWaveformPointer(cover?.Bounds.Center ?? button!.Bounds.Center);
            var hit = Window.HitTest(button!.Bounds.Center);
            return hit == button || hit != null && button.IsAncestorOf(hit);
        });
        RouteWaveformClick(button!.Bounds.Center);
    }
}
