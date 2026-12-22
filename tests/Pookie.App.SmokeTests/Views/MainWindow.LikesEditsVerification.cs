using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyLikesEditsUiAsync()
    {
        try
        {
            var transport = new LikesEditTransport();
            _runtime.Api.Session = new("fixture", "fixture-token", "Test"); _runtime.Api.BrowserTransport = transport;
            _identity.User = new() { Id = 42, Username = "Likes fixture" }; _identity.SignedIn.Value = true;
            await _account.ShowWorkspaceAsync();
            _social.LikedIdsReady = true;
            var fixtures = Enumerable.Range(1, 30).Select(id => new SoundCloudTrack
            {
                Id = 81000 + id, Title = "Likes edit " + id, Duration = 120000, LikesCount = 12,
                PermalinkUrl = "https://soundcloud.com/fixture/track-" + id,
                User = new() { Username = "Fixture artist" }
            }).ToArray();
            _social.LikedIds.UnionWith(fixtures.Select(track => track.Id));
            await _social.LoadRepostedIdsAsync();
            _libraryView.State.Likes = new(fixtures, "https://api-v2.soundcloud.com/fixture-next");
            _likes.ShowLibraryTracks(); _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
            await WaitForLikedLayoutAsync(() => _rowState.LikedRows.Values.Any(row => row.Track?.Id == fixtures[1].Id && row.Root.ActualHeight > 100));
            var generation = _navigation.NavigationGeneration;
            var cursor = _likesState.NextHref;
            var viewer = (ScrollViewer)_likes.LikedList.FindVisualChild<ScrollViewer>()!;
            var scroll = viewer.VerticalOffset;
            var first = _rowState.LikedRows.Values.Single(row => row.Track?.Id == fixtures[0].Id);
            var second = _rowState.LikedRows.Values.Single(row => row.Track?.Id == fixtures[1].Id);
            Button Like(LikedTrackRow row) => FindLikeAction(row.Root);
            _playbackState.CurrentTrack = fixtures[0]; _social.UpdateLikeState();
            Like(first).Focus();
            // Sample the edit after the waveform rows and focus cue have been painted.
            await WaitForLoginFrameAsync();
            var fade = new List<double>(); var shift = new List<double>(); var appearance = new List<double>();
            void Sample()
            {
                var outgoing = _likes.LikedItemMotions.FirstOrDefault(pair => pair.Value == _likes.LikedList && pair.Key.TrackId == fixtures[0].Id).Key;
                var following = _likes.LikedItemMotions.FirstOrDefault(pair => pair.Value == _likes.LikedList && pair.Key.TrackId == fixtures[1].Id).Key;
                if (outgoing != null) { fade.Add(outgoing.Opacity); appearance.Add(outgoing.Opacity); }
                if (following != null) shift.Add(following.PaintedPosition.Y);
            }
            Window.FrameRendered += Sample;
            try
            {
                var remove = _social.ToggleTrackLikeAsync(fixtures[0]);
                if (_social.IsTrackLiked(fixtures[0]) || _social.IsLiked.Value || !_social.LikedIds.Contains(fixtures[0].Id) || Like(first).StyleName == TrackButtons.Selected)
                    throw new InvalidOperationException("Unlike did not update row/player immediately while retaining confirmed IDs.");
                if (Like(first).IsEnabled || !Like(second).IsEnabled || !_social.CanLikeTrack(fixtures[1]))
                    throw new InvalidOperationException("A pending like disabled unrelated tracks.");
                if (Like(first).Opacity != 1) throw new InvalidOperationException("Pending like flashed a faded disabled state.");
                await _social.ToggleTrackLikeAsync(fixtures[0]);
                if (transport.Requests != 1) throw new InvalidOperationException("Duplicate like was sent while pending.");
                transport.Complete(fixtures[0].Id);
                await remove;
                await WaitForLoginFrameAsync();
                await WaitForLikedLayoutAsync(() => !_likes.LikedItemMotions.Keys.Any(motion => motion.Moving));
                if (fade.Count(value => value is > .02 and < .98) < 3 || shift.Select(y => Math.Round(y, 1)).Distinct().Count() < 4)
                    throw new InvalidOperationException($"Missing removal frames: fade={string.Join(',', fade)}, shift={string.Join(',', shift)}");
                if (_likesState.Tracks.Any(track => track.Id == fixtures[0].Id) || _libraryView.State.Likes.Tracks.Length != 29 ||
                    _navigation.NavigationGeneration != generation || _likesState.NextHref != cursor || Math.Abs(viewer.VerticalOffset - scroll) > 1)
                    throw new InvalidOperationException("Like removal reloaded navigation, lost loaded tracks/cursor or moved the viewport.");
                foreach (var row in _rowState.LikedRows.Values.Where(row => row.Track != null))
                    if (Like(row).IsFocused || Like(row).BorderThickness != 0 || !Like(row).IsEnabled)
                        throw new InvalidOperationException("Recycled row retained focus, outline or disabled state.");

                appearance.Clear();
                var add = _social.ToggleTrackLikeAsync(fixtures[0]);
                if (!_social.IsTrackLiked(fixtures[0]) || !_social.IsLiked.Value || _social.LikedIds.Contains(fixtures[0].Id))
                    throw new InvalidOperationException("Like waited for the request before appearing selected.");
                transport.Complete(fixtures[0].Id); await add;
                await WaitForLoginFrameAsync();
                await WaitForLikedLayoutAsync(() => !_likes.LikedItemMotions.Keys.Any(motion => motion.Moving));
                if (_likesState.Tracks[0].Id != fixtures[0].Id || appearance.Count(value => value is > .02 and < .98) < 3)
                    throw new InvalidOperationException("Re-added like did not fade in at the start of the collection.");
            }
            finally { Window.FrameRendered -= Sample; }

            MoveActionPointer(new Point(2, 2));
            var failedRow = _rowState.LikedRows.Values.Single(row => row.Track?.Id == fixtures[2].Id);
            _playbackState.CurrentTrack = fixtures[2]; _social.UpdateLikeState();
            var failed = _social.ToggleTrackLikeAsync(fixtures[2]);
            if (_social.IsLiked.Value || _social.IsTrackLiked(fixtures[2])) throw new InvalidOperationException("Pending unlike did not change its visible state.");
            await WaitForLikedLayoutAsync(() => Like(failedRow).Background == TrackButtons.GlassSurface);
            var rollbackFrames = new HashSet<Color>();
            void SampleRollback() => rollbackFrames.Add(Like(failedRow).Background);
            Window.FrameRendered += SampleRollback;
            try
            {
                transport.Fail(fixtures[2].Id);
                var surfaced = false;
                try { await failed; }
                catch (HttpRequestException) { surfaced = true; }
                if (!surfaced || !_social.IsLiked.Value || !_social.IsTrackLiked(fixtures[2])) throw new InvalidOperationException("Failed unlike did not restore the confirmed player state.");
                await WaitForLikedLayoutAsync(() => Like(failedRow).Background == TrackButtons.SelectedSurface);
            }
            finally { Window.FrameRendered -= SampleRollback; }
            if (rollbackFrames.Count < 3) throw new InvalidOperationException("Like rollback had no intermediate surface colors.");
            if (!_social.CanLikeTrack(fixtures[2]) || !_social.LikedIds.Contains(fixtures[2].Id) || !_likesState.Tracks.Any(track => track.Id == fixtures[2].Id))
                throw new InvalidOperationException("Failed like lost the track or left its button disabled.");

            var pending = _social.ToggleTrackLikeAsync(fixtures[1]);
            _navigation.CurrentPage.Value = Page.Home; _likes.ReplaceTracks(new([fixtures[20]], null));
            transport.Complete(fixtures[1].Id); await pending;
            if (_likesState.Tracks.Count != 1 || _likesState.Tracks[0].Id != fixtures[20].Id || _libraryView.State.Likes!.Tracks.Any(track => track.Id == fixtures[1].Id))
                throw new InvalidOperationException("Late like reply overwrote another page or failed to update cached likes.");
            _likes.ShowLibraryTracks(); _libraryView.State.LikesMode.Value = TrackViewMode.Cards;
            await WaitForLikedLayoutAsync(() => _likes.LikedTiles.Values.Any(tile => tile.Track?.Id == fixtures[0].Id && tile.Root.ActualWidth > 100));
            var gridFade = new List<double>();
            void SampleGrid()
            {
                var item = _likes.LikedItemMotions.FirstOrDefault(pair => pair.Value == _likes.LikedGrid && pair.Key.TrackId == fixtures[0].Id).Key;
                if (item != null) gridFade.Add(item.Opacity);
            }
            Window.FrameRendered += SampleGrid;
            try
            {
                var remove = _social.ToggleTrackLikeAsync(fixtures[0]); transport.Complete(fixtures[0].Id); await remove;
                await WaitForLoginFrameAsync();
                await WaitForLikedLayoutAsync(() => !_likes.LikedItemMotions.Keys.Any(motion => motion.Moving));
                if (gridFade.Count(value => value is > .02 and < .98) < 3) throw new InvalidOperationException("Grid removal had no fade frames.");
            }
            finally { Window.FrameRendered -= SampleGrid; }

            _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
            await WaitForLikedLayoutAsync(() => _likes.LikedList.IsVisible && _shellControls.ShellPageScroll.IsReady && !_likes.LikedList.IsArrangeDirty);
            viewer.SetScrollOffsets(0, TrackRowLayout.Stride * 6);
            await WaitForLikedLayoutAsync(() => _rowState.LikedRows.Values.Any(row => row.Track?.Id == fixtures[8].Id));
            var scrolled = viewer.VerticalOffset;
            var removeScrolled = _social.ToggleTrackLikeAsync(fixtures[8]); transport.Complete(fixtures[8].Id); await removeScrolled;
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => !_likes.LikedItemMotions.Keys.Any(motion => motion.Moving));
            if (Math.Abs(viewer.VerticalOffset - scrolled) > 1 || _likesState.NextHref != cursor)
                throw new InvalidOperationException("Removing a visible row changed a scrolled viewport or pagination cursor.");
            CaptureUiPreview("likes-edits");
            await VerifyRepostsUiAsync(transport, fixtures);
            await VerifyThreeLikedViewsAsync();
            await VerifyOptimisticLikeReadsAsync();
            Console.WriteLine("UI_LIKES_EDITS_OK: immediate like/unlike in rows and player, animated rollback, isolated pending likes, duplicate suppression, stable viewport/cursor/navigation, failure recovery, late replies and grid fade");
        }
        catch (Exception error) { VerificationFailure = error; Console.Error.WriteLine("UI_LIKES_EDITS_FAILED: " + error); }
        finally { Window.Close(); }
    }

    private static Button FindLikeAction(FrameworkElement root)
    {
        Button? found = null;
        VisualTree.Visit(root, element =>
        {
            if (found == null && element is MaterialTrackButton { IsConnected: true } button)
                found = button;
        });
        return found ?? throw new InvalidOperationException("Like action missing.");
    }

    private sealed class LikesEditTransport : ISoundCloudBrowserTransport
    {
        private readonly Dictionary<long, TaskCompletionSource> pending = [];
        internal TaskCompletionSource<JsonDocument>? LikedIdsResponse;
        internal bool LastLiked;
        public int Requests { get; private set; }
        public Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default) =>
            uri.AbsolutePath == "/me/track_reposts/ids" ? Task.FromResult(JsonDocument.Parse("[81004]")) :
            uri.AbsolutePath == "/me/track_likes/ids" && LikedIdsResponse != null ? LikedIdsResponse.Task.WaitAsync(cancellationToken) :
            throw new InvalidOperationException("Like edit unexpectedly fetched a page: " + uri.AbsolutePath);
        public int RepostRequests { get; private set; }
        public bool LastReposted { get; private set; }
        public Task SetRepostedAsync(long trackId, bool reposted, CancellationToken cancellationToken = default)
        {
            RepostRequests++; LastReposted = reposted;
            var response = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            pending.Add(trackId, response);
            return response.Task.WaitAsync(cancellationToken);
        }
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default)
        {
            Requests++; LastLiked = liked;
            var response = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            pending.Add(trackId, response);
            return response.Task.WaitAsync(cancellationToken);
        }
        public void Complete(long id) { pending.Remove(id, out var response); response!.SetResult(); }
        public void Fail(long id) { pending.Remove(id, out var response); response!.SetException(new HttpRequestException("Fixture network failure")); }
    }
}
