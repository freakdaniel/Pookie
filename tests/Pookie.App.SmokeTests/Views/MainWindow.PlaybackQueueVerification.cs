using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Playback;
using Pookie.Audio;
using Pookie.Media;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyPlaybackQueueAsync()
    {
        var originalPlayer = _playbackState.AudioPlayer;
        var originalLoader = _queue.QueueLoader;
        _playback.PollTimer.Stop(); _playbackState.AudioPlayer = new QueueVerificationPlayer();
        try
        {
            var data = Enumerable.Range(1, 8).Select(id => new SoundCloudTrack
                { Id = id, Title = "Queue fixture " + id, Duration = 12000, User = new() { Username = "Queue artist" } }).ToArray();
            _queue.Shuffle.Value = false; _queue.State.SetRepeat(RepeatMode.Off); _queue.RefreshRepeatState();
            await VerifyPopupQueueFitAsync(data);
            _queue.StartQueueContext(new("likes", "Понравившиеся треки", "Сейчас играет из подборки"), data, data[0]);
            await _playback.PlayAsync(data[0]);
            var first = _queue.State.Current!;
            var duplicate = _queue.State.Enqueue(data[0], next: true);
            var manual = _queue.State.Enqueue(data[1]); _queue.RefreshQueue(); _queue.QueueOpen.Value = true;
            RouteWaveformPointer(new Point(2, 2));
            await WaitForLikedLayoutAsync(() => _rowState.CompactTrackRows.Count(row => row.EntryId == duplicate.EntryId && _queue.QueueList.IsAncestorOf(row.Root)) == 1 &&
                _rowState.CompactTrackRows.Any(row => row.EntryId == first.EntryId && _queue.QueueList.IsAncestorOf(row.Root) && row.Overlay.Opacity > .999));
            var duplicateRow = _rowState.CompactTrackRows.Single(row => row.EntryId == duplicate.EntryId && _queue.QueueList.IsAncestorOf(row.Root));
            var currentRow = _rowState.CompactTrackRows.Single(row => row.EntryId == first.EntryId && _queue.QueueList.IsAncestorOf(row.Root));
            if (duplicateRow.Root.ContextMenu == null || currentRow.Overlay.Opacity < .99 || duplicateRow.Overlay.Opacity > .01)
                throw new InvalidOperationException("Duplicate queue occurrences shared active state or lacked editing actions.");
            async Task InvokeQueueMenu(CompactTrackRow row, string name)
            {
                var command = row.Root.ContextMenu!.Items.OfType<MenuItem>().Single(item => item.Command!.Id == "pookie.queue." + name).Command!;
                if (!await Window.CommandRouter.ExecuteAsync(command, CommandTarget.From(row.Root), row.Root, _runtime.Lifetime.Token))
                    throw new InvalidOperationException("Queue menu command did not resolve against its track row: " + name);
            }
            await InvokeQueueMenu(duplicateRow, "down");
            if (_queue.State.Snapshot.ManualUpcoming[1].EntryId != duplicate.EntryId)
                throw new InvalidOperationException("Move-down menu did not reorder the selected occurrence.");
            await WaitForLoginFrameAsync();
            duplicateRow = _rowState.CompactTrackRows.Single(row => row.EntryId == duplicate.EntryId && _queue.QueueList.IsAncestorOf(row.Root));
            await InvokeQueueMenu(duplicateRow, "up");
            if (_queue.State.Snapshot.ManualUpcoming[0].EntryId != duplicate.EntryId)
                throw new InvalidOperationException("Move-up menu did not restore the selected occurrence.");
            var shown = _playerControls.Expanded.Queue.Data.Where(block => block.Kind == QueueBlockKind.Track).Select(block => block.EntryId).ToArray();
            var expected = new[] { first.EntryId }.Concat(_queue.State.Snapshot.Upcoming.Select(entry => entry.EntryId)).Cast<long?>().ToArray();
            if (!shown.SequenceEqual(expected)) throw new InvalidOperationException("Queue view and actual next order differ.");
            await _playback.HandleMediaCommandAsync(new(MediaAction.Next));
            if (_queue.State.Current?.EntryId != duplicate.EntryId || _playbackState.CurrentTrack?.Id != duplicate.Track.Id)
                throw new InvalidOperationException("System Next skipped a manually added duplicate.");
            _rowState.Menu.ChangeManualQueue(() => _queue.State.RemoveManual(manual.EntryId));
            _playerControls.Timeline.Updating = true; _playerControls.Progress.Value = 4; _playerControls.Timeline.Updating = false;
            await _queue.SkipAsync(-1);
            await WaitForLikedLayoutAsync(() => !_playback.Seeking);
            if (_queue.State.Current.EntryId != duplicate.EntryId || ((QueueVerificationPlayer)_playbackState.AudioPlayer).Seeks != 1)
                throw new InvalidOperationException("Previous after three seconds changed the queue instead of restarting the track.");
            _playerControls.Timeline.Updating = true; _playerControls.Progress.Value = 0; _playerControls.Timeline.Updating = false;
            await _playback.HandleMediaCommandAsync(new(MediaAction.Previous));
            if (_queue.State.Current?.EntryId != first.EntryId) throw new InvalidOperationException("Previous lost actual history.");
            await _playback.HandleMediaCommandAsync(new(MediaAction.Next));
            manual = _queue.State.Enqueue(data[1]); _queue.RefreshQueue();
            await _playback.HandleMediaCommandAsync(new(MediaAction.Next));
            if (_queue.State.Current?.EntryId != manual.EntryId) throw new InvalidOperationException("Forward history consumed or duplicated a manual entry.");

            _queue.Shuffle.Value = true;
            var order = _queue.State.Snapshot.Upcoming.Select(entry => entry.EntryId).ToArray();
            _queue.RefreshQueue();
            if (!_playerControls.Expanded.Queue.Upcoming.Select(track => track.Id).SequenceEqual(_queue.State.Snapshot.Upcoming.Select(entry => entry.Track.Id)))
                throw new InvalidOperationException("Fullscreen queue ignored Shuffle order.");
            await _playback.HandleMediaCommandAsync(new(MediaAction.Next));
            if (_queue.State.Current?.EntryId != order[0]) throw new InvalidOperationException("Shuffle displayed a different next entry from system playback.");
            var sourceVersion = _queue.State.SourceVersion;
            await _navigation.PageCoordinator.OpenAsync(Page.Feed);
            if (sourceVersion != _queue.State.SourceVersion) throw new InvalidOperationException("Page navigation replaced the playback source.");

            // An explicit single-track source stops at its end; natural Repeat Track and
            // manual Next have separate behavior, both using the same model.
            _queue.StartQueueContext(new("track:" + data[0].Id, data[0].Title, "Сейчас играет отдельный трек"), [data[0]], data[0]);
            await _playback.PlayAsync(data[0]);
            if (_queue.State.Snapshot.Source.Count != 1 || _queue.State.Snapshot.CanNext)
                throw new InvalidOperationException("Explicit single-track playback included unrelated loaded results.");
            await _queue.SkipAsync(1, naturalEnd: true);
            if (_playbackState.IsPlaying.Value || _playbackState.AudioReady || _queue.State.Preparation != PlaybackPreparation.Stopped)
                throw new InvalidOperationException("Source wrapped instead of stopping with Repeat off.");
            _queue.CycleRepeat(); _queue.CycleRepeat(); await _playback.ToggleAsync();
            var repeated = _queue.State.Current.EntryId;
            _queue.EnqueueTrack(data[1], true);
            await _queue.SkipAsync(1, naturalEnd: true);
            if (_queue.State.Current.EntryId != repeated) throw new InvalidOperationException("Repeat Track consumed upcoming entries.");
            await _queue.SkipAsync(1);
            if (_playbackState.CurrentTrack?.Id != data[1].Id) throw new InvalidOperationException("Manual Next could not escape Repeat Track.");

            _queue.Shuffle.Value = false; _queue.State.SetRepeat(RepeatMode.Off);
            _navigation.CurrentPage.Value = Page.LibraryCollection;
            _libraryView.State.Collection = new(new[] { data[0], data[1], data[0] }.Select(LibraryItem.FromTrack).ToArray(), null);
            await _library.OpenLibraryItemAsync(_libraryView.State.Collection.Items[2], 2);
            if (_queue.State.Current?.SourceIndex != 2 || _queue.State.Snapshot.ContextUpcoming.Count != 0)
                throw new InvalidOperationException("Selecting a duplicate in a playlist started its first occurrence.");

            var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var loaded = new TaskCompletionSource<TrackPage>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var fixtureLoader = new PlaybackQueueLoader(_queue.State, (_, _, _) => { requested.TrySetResult(); return loaded.Task; }, () => _queue.RefreshQueue(), _runtime.Lifetime.Token);
            _queue.QueueLoader = fixtureLoader;
            _queue.Shuffle.Value = false; _queue.State.SetRepeat(RepeatMode.Off);
            _queue.StartQueueContext(new("paged", "Плейлист", "Сейчас играет из плейлиста", "page2"), [data[0]], data[0]);
            await _playback.PlayAsync(data[0]); await requested.Task;
            var delayedNext = _queue.SkipAsync(1);
            await _playback.PlayAsync(data[0]);
            await _navigation.PageCoordinator.OpenAsync(Page.Home);
            loaded.SetResult(new([data[1]], null));
            await fixtureLoader.EnsureAheadAsync();
            await delayedNext;
            if (_playbackState.CurrentTrack?.Id != data[0].Id) throw new InvalidOperationException("A delayed Next replaced a newer track selection.");
            await _queue.SkipAsync(1);
            if (_playbackState.CurrentTrack?.Id != data[1].Id || _queue.State.Context?.Title != "Плейлист")
                throw new InvalidOperationException("Pagination followed the visible page rather than the playback context.");
            Console.WriteLine("UI_PLAYBACK_QUEUE_OK: duplicate occurrence state and editing menus, manual priority, three-second Previous, actual back/forward history, stable Shuffle, displayed/system next parity, explicit single-track playback, repeat modes, finite end and source pagination across navigation");
        }
        finally { _playbackState.AudioPlayer = originalPlayer; _queue.QueueLoader = originalLoader; }
    }

    private async Task VerifyPopupQueueFitAsync(SoundCloudTrack[] data)
    {
        _playerControls.PlayerVisible.Value=true;
        _queue.StartQueueContext(new("track:fixture","Для тебя","Отдельный трек"),[data[0]],data[0]);
        _queue.State.AppendRecommendations(_queue.State.SourceVersion,data.Skip(1).Take(3));
        _queue.RefreshQueue();_queue.QueueOpen.Value=true;
        await WaitForLikedLayoutAsync(()=>_queue.QueueList.FindVisualChild<ScrollViewer>() is ScrollViewer { ViewportHeight:>200 } &&
            _queue.PopupQueueBlocks.Count(pair=>pair.Value!=null)==6 && !_queue.QueueList.IsMeasureDirty && !_queue.QueueList.IsArrangeDirty);
        var viewer=(ScrollViewer)_queue.QueueList.FindVisualChild<ScrollViewer>()!;
        await WaitForLoginFrameAsync();await WaitForLoginFrameAsync();
        if(SmoothScroll.Maximum(viewer)>1/Window.DpiScale)
            throw new InvalidOperationException($"Four-track queue has a phantom scroll extent: max={SmoothScroll.Maximum(viewer)}, viewport={viewer.ViewportHeight}.");
        var retained=_queue.PopupQueueData.Select(block=>block.Key).ToArray();
        var rows=_queue.PopupQueueBlocks.Where(pair=>pair.Value!=null).ToDictionary(pair=>pair.Value!.Key,pair=>pair.Key);
        for(var mode=0;mode<3;mode++)
        {
            _queue.CycleRepeat();await WaitForLoginFrameAsync();
            if(!retained.SequenceEqual(_queue.PopupQueueData.Select(block=>block.Key)) ||
                _queue.PopupQueueBlocks.Any(pair=>pair.Value!=null && rows[pair.Value.Key]!=pair.Key))
                throw new InvalidOperationException("Repeat removed or recreated visible queue rows.");
        }
        var large=Enumerable.Range(1,40).Select(i=>data[i%data.Length] with {Id=1000+i}).ToArray();
        _queue.StartQueueContext(new("large-fixture","Большая очередь","Плейлист"),large,large[0]);
        await WaitForLikedLayoutAsync(()=>SmoothScroll.Maximum(viewer)>200);
        ScrollBar? bar=null;
        ((IVisualTreeHost)viewer).VisitChildren(element=>
        { if(element is ScrollBar {Orientation:Orientation.Vertical} vertical)bar=vertical;return true; });
        var card=(Border)_queue.QueueList.Parent!.Parent!;
        if(bar is not {IsVisible:true} || Math.Abs(bar.Bounds.Right-card.Bounds.Right)>1/Window.DpiScale)
            throw new InvalidOperationException("Popup queue scrollbar is not flush with its surface edge.");
        viewer.SetScrollOffsets(0,120);await WaitForLoginFrameAsync();
        if(viewer.VerticalOffset<100)throw new InvalidOperationException("A genuinely overflowing queue cannot scroll.");
        _queue.QueueOpen.Value=false;
        Console.WriteLine("POPUP_QUEUE_FIT_OK: four tracks fit without overflow, repeat retains rows, long queue scrolls with its bar at the surface edge");
    }

    private sealed class QueueVerificationPlayer : IAudioPlayer
    {
        public int Seeks { get; private set; }
        public Task PlayAsync(AudioSource source, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public AudioState Poll() => new(0, 12, true, false, false);
        public Task SeekAsync(double seconds, CancellationToken cancellationToken = default) { Seeks++; return Task.CompletedTask; }
        public void Pause(bool pause) { }
        public void Volume(double volume) { }
        public void Stop() { }
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
