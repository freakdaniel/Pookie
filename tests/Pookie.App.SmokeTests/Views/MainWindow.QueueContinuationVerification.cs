using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Playback;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyQueueContinuationAsync()
    {
        static void VerifyPlayCount(CompactTrackRow row)
        {
            if (row.PlayCountLine.Children[0] is not Image icon || Math.Abs(icon.Opacity - row.Plays.Foreground.A / 255d) > .001)
                throw new InvalidOperationException("Queue play count icon opacity differs from the count.");
        }

        var originalPlayer = _playbackState.AudioPlayer;
        try
        {
            _playback.PollTimer.Stop(); _playbackState.AudioPlayer = new QueueVerificationPlayer();
            _runtime.Api.Session = new("continuationfixture", "fixture-token", "Test");
            var transport = new ContinuationFixtureTransport(); _runtime.Api.BrowserTransport = transport;
            _identity.User = new() { Id = 42, Username = "Continuation fixture" }; _identity.SignedIn.Value = true; _social.LikedIdsReady = true;
            await _account.ShowWorkspaceAsync();
            static SoundCloudTrack Track(long id) => new() { Id = id, Title = "Fixture " + id, Duration = 12000, User = new() { Id = id, Username = "Artist " + id } };
            var source = new[] { Track(101), Track(102) };
            _queue.StartQueueContext(new("fixture:playlist", "Исходный плейлист", "Сейчас играет из плейлиста", Kind: PlaybackContextKind.Playlist), source, source[0]);
            var version = _queue.State.SourceVersion;
            await _playback.PlayAsync(source[0]); await _queue.QueueLoader.EnsureAheadAsync();
            if (AssertRecommendations()[0].Track.Id != 201 || !_queue.State.Snapshot.Source.Select(entry => entry.Track.Id).SequenceEqual(new long[] { 101, 102 }))
                throw new InvalidOperationException("Default continuation replaced the original source or was not prefetched.");
            var manual = _queue.State.Enqueue(Track(800)); _queue.RefreshQueue();
            await _queue.SkipAsync(1, naturalEnd: true);
            if (_queue.State.Current?.EntryId != manual.EntryId) throw new InvalidOperationException("Continuation jumped ahead of a manual addition.");
            await _queue.SkipAsync(1, naturalEnd: true);
            if (_playbackState.CurrentTrack?.Id != 102) throw new InvalidOperationException("Continuation jumped ahead of the source tail.");
            await _queue.SkipAsync(1, naturalEnd: true); await _queue.QueueLoader.EnsureAheadAsync();
            if (_queue.State.Current?.Origin != PlaybackEntryOrigin.Recommendation || _playbackState.CurrentTrack?.Id is 101 or 102 or 201 or 800 ||
                !_playbackState.AudioReady || !_playbackState.IsPlaying.Value || _playback.AllowsRecommendation(Track(201)) || _queue.State.SourceVersion != version ||
                _queue.State.Context?.Title != "Исходный плейлист" || _playback.PlaybackHistory.Context != null)
                throw new InvalidOperationException("Source completion or missing recommendation did not continue with independent playback/history identity.");
            AssertRecommendations();
            _queue.QueueOpen.Value = true;
            await WaitForLikedLayoutAsync(() => _queue.PopupQueueData.Any(block => block.Key == "recommendations" && block.Title == "Похожие дальше") &&
                _shellControls.Menus.Entries.Single(menu => ReferenceEquals(menu.State, _queue.QueueOpen)).Layer.Reveal > .999);
            VerifyPlayCount(_rowState.CompactTrackRows.First(row => row.EntryId == _queue.State.Current!.EntryId &&
                _queue.QueueList.IsAncestorOf(row.Root)));
            CaptureUiPreview("queue-continuation");
            var selection = _queue.State.Snapshot.Upcoming.First();
            await _queue.PlayQueueEntryAsync(selection.EntryId);
            await WaitForLoginFrameAsync();
            _shellControls.Menus.DismissUnfocused();
            if (!_queue.QueueOpen.Value) throw new InvalidOperationException("Selecting a queue track dismissed the queue panel.");
            _playerControls.Expanded.SetOpen(true); _playerControls.Expanded.TogglePanel(PlayerPanel.Queue);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning && !_playerControls.Expanded.PanelAnimation.IsRunning && _playerControls.Expanded.PanelReveal > .999);
            if (!_playerControls.Expanded.Queue.Data.Any(block => block.Key == "recommendations" && block.Title == "Похожие дальше") ||
                _playerControls.Expanded.Queue.Data.Single(block => block.Key == "source").Title != "Исходный плейлист" ||
                _playerControls.Expanded.Queue.Data.Any(block => block.Key == "upcoming") || _playerControls.Expanded.Queue.Data.Any(block => block.Track?.Id == 201))
                throw new InvalidOperationException("Expanded queue did not distinguish continuation from the original playlist.");
            await WaitForExpandedQueueSettledAsync();
            VerifyNowPlayingAnchor();
            VerifyPlayCount(_playerControls.Expanded.Queue.Rows.Values.First(row => row.EntryId == _queue.State.Current!.EntryId));
            for (var i = 0; i < 6; i++)
            {
                var previousEntry = _queue.State.Current!.EntryId;
                await _queue.SkipAsync(1, naturalEnd: true);
                await _queue.QueueLoader.EnsureAheadAsync();
                await WaitForExpandedQueueSettledAsync();
                if (_queue.State.Current is not { Origin: PlaybackEntryOrigin.Recommendation } next || next.EntryId == previousEntry)
                    throw new InvalidOperationException("The next recommended occurrence did not start playing.");
                VerifyNowPlayingAnchor();
            }
            var previousSize = Window.WindowSize;
            var previousViewport = _playerControls.Expanded.Host.Bounds.Size;
            try
            {
                Window.WindowSize = WindowSize.Resizable(1000, 681, minWidth: 1000, minHeight: 680);
                await WaitForLikedLayoutAsync(() => Math.Abs(_playerControls.Expanded.Host.ActualHeight - 681) <= 1 / Window.DpiScale);
                await WaitForExpandedQueueSettledAsync();
                VerifyNowPlayingAnchor();
                CaptureExpandedPanelPreview("queue-continuation-expanded");
            }
            finally { Window.WindowSize = previousSize; }
            await WaitForLikedLayoutAsync(() => _playerControls.Expanded.Host.Bounds.Size == previousViewport);
            await WaitForExpandedQueueSettledAsync();
            _playerControls.Expanded.Queue.Rows.Values.Single(row => row.EntryId == _queue.State.Current!.EntryId && row.Track != null)
                .PlaybackButton.Focus();
            for (var step = 0; step < 6 && _playerControls.Expanded.Queue.Scroll.VerticalOffset > 1; step++)
            {
                RouteSearchTestWheel(_playerControls.Expanded.Queue.Scroll.Bounds.Center, 6);
                await WaitForLikedLayoutAsync(() => !_navigation.SmoothScrolls[_playerControls.Expanded.Queue.Scroll].IsRunning);
            }
            if (_playerControls.Expanded.Queue.Scroll.VerticalOffset > 1)
                throw new InvalidOperationException($"Could not scroll to the beginning of the queue history: offset={_playerControls.Expanded.Queue.Scroll.VerticalOffset}.");
            _playerControls.Expanded.SetOpen(false);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Host.IsVisible);
            _playerControls.Expanded.SetOpen(true);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning);
            await WaitForExpandedQueueSettledAsync();
            VerifyNowPlayingAnchor();
            _playerControls.Expanded.SetOpen(false);
            var retained = AssertRecommendations().ToArray();
            _queue.CycleRepeat();
            await _queue.QueueLoader.EnsureAheadAsync();
            if (!_queue.State.Snapshot.Recommendations.SequenceEqual(retained) || _queue.State.Snapshot.CanLoadRecommendations ||
                !_queue.State.Snapshot.Source.Select(entry => entry.Track.Id).SequenceEqual(new long[] { 101, 102 }))
                throw new InvalidOperationException("Repeat cleared retained recommendations, kept refilling them or replaced the original source.");
            await _queue.SkipAsync(1, naturalEnd: true);
            if (_playbackState.CurrentTrack?.Id != 101 || _queue.State.Current?.Origin != PlaybackEntryOrigin.Context ||
                !_queue.State.Snapshot.Recommendations.SequenceEqual(retained))
                throw new InvalidOperationException("Repeat played a retained recommendation instead of restarting the original source.");
            await _playback.HandleMediaCommandAsync(new(Pookie.Media.MediaAction.Stop));
            if (_playbackState.AudioReady || _playbackState.IsPlaying.Value)
                throw new InvalidOperationException("System Stop did not stop playback.");
            Console.WriteLine("UI_QUEUE_CONTINUATION_OK: default prefetch, manual/source/recommendation priority, missing-track advance, retained source/history identity, popup/expanded sections and repeat priority");
        }
        catch (Exception error)
        {
            VerificationFailure = error; Environment.ExitCode = 1;
            Console.Error.WriteLine("UI_QUEUE_CONTINUATION_FAILED: " + error);
        }
        finally { _playbackState.AudioPlayer = originalPlayer; Window.Close(); }

        IReadOnlyList<PlaybackEntry> AssertRecommendations()
        {
            var state = _queue.State.Snapshot;
            if (state.Recommendations.Count == 0 || state.Recommendations.Any(entry => entry.Origin != PlaybackEntryOrigin.Recommendation ||
                state.Source.Concat(state.History).Any(previous => previous.Track.Id == entry.Track.Id)))
                throw new InvalidOperationException("Continuation is empty or repeats the original/played tracks.");
            return state.Recommendations;
        }
    }

    private sealed class ContinuationFixtureTransport : ISoundCloudBrowserTransport
    {
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Continuation must not modify SoundCloud likes.");
        public Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            if (uri.AbsolutePath.EndsWith("/related"))
            {
                var id = long.Parse(uri.AbsolutePath.Split('/')[2]);
                var ids = id == 101 ? [201] : Enumerable.Range(202, 14).Select(id => (long)id).ToArray();
                return Task.FromResult(JsonDocument.Parse(JsonSerializer.Serialize(new { collection = ids.Select(id => new { id, title = "Fixture " + id,
                    duration = 12000, playback_count = 1700000, user = new { id, username = "Artist " + id } }), next_href = (string?)null })));
            }
            if (uri.AbsolutePath.StartsWith("/tracks/"))
            {
                var id = long.Parse(uri.AbsolutePath.Split('/')[2]);
                if (id == 201) throw new SoundCloudException("Deleted fixture recommendation", 404);
                return Task.FromResult(JsonDocument.Parse($$$"""{"id":{{{id}}},"title":"Fixture {{{id}}}","duration":12000,"user":{"id":{{{id}}},"username":"Artist {{{id}}}"},"media":{"transcodings":[{"url":"https://api-v2.soundcloud.com/fixture-stream","format":{"protocol":"progressive"}}]}}"""));
            }
            if (uri.AbsolutePath == "/fixture-stream") return Task.FromResult(JsonDocument.Parse("""{"url":"https://cf-media.sndcdn.com/fixture"}"""));
            throw new InvalidOperationException("Unexpected continuation fixture request: " + uri.AbsolutePath);
        }
    }
}
