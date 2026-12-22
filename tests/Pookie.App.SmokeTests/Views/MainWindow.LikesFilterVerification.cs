using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyLikesFilterUiAsync()
    {
        string? invalidFrame = null;
        var sawGlyphMorph = false; var sawSpinner = false;
        void Sample()
        {
            sawGlyphMorph |= _likes.LikedFilterGlyph.Progress is > 0 and < 1;
            sawSpinner |= _likes.LikedFilterGlyph.Loading && _likes.LikedFilterGlyph.SpinnerRunning;
            if (!_likes.FilteringLikes && !_likes.LikedFilterDebounce.Pending) return;
            if (_navigation.PaginationLoading.Value && (_likes.LikedFilterNotice.IsVisible || !_likes.LikedFilterGlyph.Loading))
                invalidFrame = "Filtered loading lost its field spinner or displayed a separate notice.";
            if (_likes.LikedFilterGlyph.ActualWidth > 0 && (Math.Abs(_likes.LikedFilterGlyph.ActualWidth - 20) > .1 || Math.Abs(_likes.LikedFilterGlyph.ActualHeight - 20) > .1))
                invalidFrame = "Morphing the search icon changed its layout slot.";
            if (_libraryView.State.LikesEmpty.Value && (_likes.LikedFilterDebounce.Pending || _navigation.PaginationLoading.Value || _likesState.NextHref != null || _library.LikesLoadingView.Skeleton.IsVisible))
                invalidFrame = "Empty-result text appeared before all likes were checked.";
            if (_lists.PageItems[_likes.LikedGrid].LoadingCount != 0 || _lists.PageItems[_likes.LikedList].LoadingCount != 0 || _lists.PageItems[_likes.LikedCompactList].LoadingCount != 0)
                invalidFrame = "Filtered metadata loading displayed unrelated track skeletons.";
        }
        try
        {
            var transport = new LikesFilterTransport();
            _runtime.Api.Session = new("fixture", "fixture-token", "Test"); _runtime.Api.BrowserTransport = transport;
            _identity.User = new() { Id = 42, Username = "Likes filter fixture" }; _identity.SignedIn.Value = true;
            await _account.ShowWorkspaceAsync(); _social.LikedIdsReady = true;
            Window.FrameRendered += Sample;
            static SoundCloudTrack Track(long id, string title = "Другой трек", string author = "Library artist") =>
                new() { Id = id, Title = title, Duration = 120000, User = new() { Username = author } };
            var initial = Enumerable.Range(1, 30).Select(i => Track(95000 + i)).ToArray();
            const string removedArtwork = "https://i1.sndcdn.com/likes-removed-artwork-fixture.jpg";
            _artwork.Loader.ArtworkRequests[removedArtwork] = Task.FromResult<ImageSource?>(null);
            initial[0] = initial[0] with { ArtworkUrl = removedArtwork };
            _libraryView.State.Likes = new(initial, null);
            _libraryView.State.LikesMode.Value = TrackViewMode.Cards;
            _likes.ShowLibraryTracks();
            var placeholder = Icons.Source(Icons.MissingTrackArtwork);
            await WaitForLikedLayoutAsync(() => _likes.LikedTiles.Values.Any(tile => tile.Track?.Id == initial[0].Id &&
                ReferenceEquals(tile.Cover.Source, placeholder) && tile.Cover.ActualWidth > 0));
            var filter = (GlassToolGroup)_likes.LikedFilter.Parent!.Parent!.Parent!;
            var modes = (GlassToolGroup)VisualTree.Find(filter.Parent!.Parent!, element =>
                element is GlassToolGroup group && !ReferenceEquals(group, filter))!;
            await WaitForLikedLayoutAsync(() => filter.PopupBackdropPaintVersion > 0 && modes.PopupBackdropPaintVersion > 0);
            if (modes.Content is not StackPanel modeButtons || modeButtons.Children.Count != 3 ||
                modeButtons.Children.Any(button => button is not HeaderButton))
                throw new InvalidOperationException("Library view choices lost their shared navigation button style.");
            var missingTile = _likes.LikedTiles.Values.First(tile => tile.Track?.Id == initial[0].Id);
            MoveActionPointer(missingTile.Cover.Bounds.Center);
            await WaitForLikedLayoutAsync(() => missingTile.OverlayOpacity > .999);
            if (missingTile.PlaybackButton is not ExpandedGlassButton)
                throw new InvalidOperationException("The missing artwork tile lost its glass playback button.");
            CaptureUiPreview("likes-glass-missing-cover");
            MoveActionPointer(new Point(2, 2));
            _libraryView.State.Likes = new([Track(94001, "Догвилль", "тёмный принц"), Track(94002)], null);
            _likes.ShowLibraryTracks();
            _likes.LikedFilter.Text = "тем"; _likes.LikedFilter.Text = "темный"; _likes.LikedFilter.Text = "принц догвилль темный";
            if (!_likes.LikedFilterDebounce.Pending || _libraryView.State.LikesEmpty.Value || _lists.PageItems[_likes.LikedList].DataCount != 2)
                throw new InvalidOperationException("Typing bypassed debounce or flashed an empty result.");
            await WaitForLikedLayoutAsync(() => !_likes.LikedFilterDebounce.Pending && _lists.PageItems[_likes.LikedList].DataCount == 1);
            if (_lists.PageItems[_likes.LikedGrid].DataCount != 1 || _lists.PageItems[_likes.LikedCompactList].DataCount != 1 || _likes.LikedFilterStatus.IsVisible)
                throw new InvalidOperationException("Normalized multiword search differs across library views.");
            _likes.LikedFilter.Text = "";
            if (_likes.LikedFilterDebounce.Pending || _lists.PageItems[_likes.LikedList].DataCount != 2)
                throw new InvalidOperationException("Clearing the query was delayed.");
            Console.WriteLine("LIKES_FILTER_INPUT_OK: debounced burst, immediate clear, ё/е and title/artist words in any order");
            string Cursor(string value) => "https://api-v2.soundcloud.com/users/42/likes?cursor=" + value;
            void Start(string cursor)
            {
                _likes.LikedFilter.Text = "";
                _libraryView.State.Likes = new(initial, Cursor(cursor));
                _likes.ShowLibraryTracks();
                _likes.LikedFilter.Text = "ВШБ";
            }
            async Task Pending(int count)
            {
                await WaitForLikedLayoutAsync(() => transport.Requests.Count == count && _navigation.PaginationLoading.Value);
                if (transport.MaxConcurrent != 1 || _libraryView.State.LikesEmpty.Value || _likes.LikedFilterNotice.IsVisible || !_likes.LikedFilterGlyph.Loading || _likes.LikedFilterRetry.IsVisible)
                    throw new InvalidOperationException("Library filtering overlapped requests or lost its incomplete-search state.");
            }
            foreach (var mode in Enum.GetValues<TrackViewMode>())
            {
                _libraryView.State.LikesMode.Value = mode;
                var before = transport.Requests.Count;
                Start(mode + "-1");
                if (mode == TrackViewMode.Cards)
                {
                    await Pending(before + 1);
                    await WaitForLikedLayoutAsync(() => !_likes.LikedFilterGlyph.Animating && _likes.LikedFilterGlyph.Progress > .99 && _likes.LikedFilterGlyph.SpinnerRunning);
                    CaptureUiPreview("likes-filter-spinner");
                }
                // Three empty metadata pages must not end the search. The fourth
                // contains tracks but still no match, reproducing old-liked songs.
                for (var i = 1; i <= 4; i++)
                {
                    await Pending(before + i);
                    transport.Reply(i < 4 ? [] : Enumerable.Range(1, 30).Select(n => Track(96000 + n)).ToArray(), Cursor("older-" + (i + 1)));
                }
                await Pending(before + 5);
                transport.Reply(Enumerable.Range(1, 20).Select(n => Track(97000 + n, "ВШБ mix " + n)).ToArray(), Cursor("oldest"));
                // Continue even after matches fill the viewport: this is a search
                // of the whole library, rather than its first matching screenful.
                await Pending(before + 6);
                if (_lists.PageItems[_likes.LikedList].DataCount != 20)
                    throw new InvalidOperationException("Matches were not displayed while older likes were being checked.");
                transport.Reply([Track(98001, "ВШБ (feat. CUPSIZE)", "GRILLYAZH")], null);
                await WaitForLikedLayoutAsync(() => _likesState.NextHref == null && !_navigation.PaginationLoading.Value && !_likes.LikedFilterGlyph.Loading && !_likes.LikedFilterGlyph.Animating && !_likes.LikedFilterGlyph.SpinnerRunning && _lists.PageItems[_likes.LikedList].DataCount == 21);
                if (_libraryView.State.LikesEmpty.Value || _likes.LikedFilterNotice.IsVisible || _libraryView.State.Likes?.Tracks.Length != 81)
                    throw new InvalidOperationException("The oldest liked track was not retained in the completed library search.");
                _likes.LikedFilter.Text = "grillyazh";
                await WaitForLikedLayoutAsync(() => !_likes.LikedFilterDebounce.Pending);
                if (_lists.PageItems[_likes.LikedList].DataCount != 1 || !_likesState.Tracks.Any(track => track.Id == 98001))
                    throw new InvalidOperationException("Author filtering lost an older liked track.");
                _likes.LikedFilter.Text = "совсем отсутствующий трек";
                await WaitForLikedLayoutAsync(() => !_likes.LikedFilterDebounce.Pending && !_likes.LikedFilterGlyph.Loading && !_likes.LikedFilterGlyph.Animating && !_likes.LikedFilterGlyph.SpinnerRunning);
                if (!_libraryView.State.LikesEmpty.Value || _likes.LikedFilterNotice.IsVisible || transport.Requests.Count != before + 6)
                    throw new InvalidOperationException("A completed library search did not distinguish an absent song from loading.");
                if (mode == TrackViewMode.List && _likes.LikedCompactList.IsVisible)
                    throw new InvalidOperationException("An empty compact library retains its previous row's paint and hit targets.");
                _likes.LikedFilter.Text = "";
                if (_lists.PageItems[_likes.LikedList].DataCount != 81 || transport.Requests.Count != before + 6)
                    throw new InvalidOperationException("Clearing the filter discarded loaded likes or fetched the library again.");
                Console.WriteLine($"LIKES_FILTER_UI_OK: {mode}; six metadata pages, three empty pages, full-viewport continuation, oldest title/author match, final empty result and cached reuse");
            }
            _likes.LikedFilter.Text = "нет такого трека";
            _library.SetLikesLoading(true); _likes.ReplaceTracks(new([], null));
            await WaitForLoginFrameAsync();
            _library.SetLikesLoading(false);
            if (_libraryView.State.LikesEmpty.Value)
                throw new InvalidOperationException("An empty result overlapped the initial skeleton's fade-out.");
            await WaitForLikedLayoutAsync(() => !_library.LikesLoadingView.Skeleton.IsVisible && _libraryView.State.LikesEmpty.Value);

            var calls = transport.Requests.Count;
            Start("error"); await Pending(calls + 1);
            transport.Fail();
            await WaitForLikedLayoutAsync(() => !_navigation.PaginationLoading.Value && _likes.LikedFilterRetry.IsVisible);
            for (var i = 0; i < 3; i++) await WaitForLoginFrameAsync();
            if (_libraryView.State.LikesEmpty.Value || transport.Requests.Count != calls + 1)
                throw new InvalidOperationException("A failed library scan claimed no matches or retried automatically.");
            _likes.RetryLikedFilter(); await Pending(calls + 2);
            // A changed query uses the response against its current filter.
            _likes.LikedFilter.Text = "grillyazh";
            transport.Reply([Track(98001, "ВШБ (feat. CUPSIZE)", "GRILLYAZH")], null);
            await WaitForLikedLayoutAsync(() => !_likes.LikedFilterDebounce.Pending && !_likes.LikedFilterGlyph.Loading && !_likes.LikedFilterGlyph.Animating && !_likes.LikedFilterGlyph.SpinnerRunning && !_navigation.PaginationLoading.Value && _likesState.NextHref == null && _lists.PageItems[_likes.LikedList].DataCount == 1);
            if (_likes.LikedFilterRetry.IsVisible || _likes.LikedFilterNotice.IsVisible)
                throw new InvalidOperationException("A successful retry retained the failed-filter notice.");

            calls = transport.Requests.Count;
            Start("clear"); await Pending(calls + 1);
            _likes.LikedFilter.Text = "";
            transport.Reply(Enumerable.Range(1, 30).Select(n => Track(99000 + n)).ToArray(), Cursor("after-clear"));
            await WaitForLikedLayoutAsync(() => !_navigation.PaginationLoading.Value && _likesState.Tracks.Count == 60);
            for (var i = 0; i < 3; i++) await WaitForLoginFrameAsync();
            if (transport.Requests.Count != calls + 1 || _likes.LikedFilterStatus.IsVisible || _likes.LikedFilterRetry.IsVisible)
                throw new InvalidOperationException("Clearing the query kept scanning the remaining library.");

            calls = transport.Requests.Count;
            Start("cycle"); await Pending(calls + 1);
            transport.Reply([], Cursor("cycle"));
            await WaitForLikedLayoutAsync(() => !_navigation.PaginationLoading.Value && _likes.LikedFilterRetry.IsVisible);
            for (var i = 0; i < 3; i++) await WaitForLoginFrameAsync();
            if (transport.Requests.Count != calls + 1 || _libraryView.State.LikesEmpty.Value)
                throw new InvalidOperationException("A repeated library cursor looped or pretended the search was complete.");

            calls = transport.Requests.Count;
            Start("late"); await Pending(calls + 1);
            await _navigation.PageCoordinator.OpenAsync(Page.Feed);
            transport.Reply([Track(99999, "ВШБ late")], null);
            await WaitForLoginFrameAsync(); await WaitForLoginFrameAsync();
            if (_navigation.CurrentPage.Value != Page.Feed || _likesState.Tracks.Any(track => track.Id == 99999) || _navigation.PaginationLoading.Value || invalidFrame != null)
                throw new InvalidOperationException(invalidFrame ?? "A cancelled library response changed another page.");
            await WaitForLikedLayoutAsync(() => !_likes.LikedFilterGlyph.Loading && !_likes.LikedFilterGlyph.Animating && !_likes.LikedFilterGlyph.SpinnerRunning);
            if (!sawGlyphMorph || !sawSpinner || _likes.LikedFilterGlyph.Progress != 0)
                throw new InvalidOperationException("Filtered loading did not morph the field icon or stop its spinner.");
            Console.WriteLine("LIKES_FILTER_SPINNER_OK: fixed search slot, intermediate morph frames, continuous multi-page spinner, stopped on completion/error/clear/navigation");
            Console.WriteLine("LIKES_FILTER_LIFECYCLE_OK: no empty/skeleton overlap, sequential requests, failure/retry, live query changes, clear stops scanning, cursor-cycle guard, navigation cancellation; no global search or writes");
        }
        catch (Exception error)
        { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("LIKES_FILTER_UI_FAILED: " + error); }
        finally { Window.FrameRendered -= Sample; Window.Close(); }
    }

    private sealed class LikesFilterTransport : ISoundCloudBrowserTransport
    {
        internal List<TaskCompletionSource<string>> Requests { get; } = [];
        private int concurrent;
        internal int MaxConcurrent { get; private set; }
        public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            if (uri.AbsolutePath.Contains("search", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Library filtering called global search.");
            if (uri.AbsolutePath != "/users/42/likes") return JsonDocument.Parse("{\"collection\":[],\"next_href\":null}");
            var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            Requests.Add(reply); MaxConcurrent = Math.Max(MaxConcurrent, ++concurrent);
            try { return JsonDocument.Parse(await reply.Task.WaitAsync(cancellationToken)); }
            finally { --concurrent; }
        }
        internal void Reply(SoundCloudTrack[] tracks, string? next) => Requests[^1].TrySetResult(JsonSerializer.Serialize(new
        {
            collection = tracks.Select(track => new { track = new
            { id = track.Id, title = track.Title, duration = track.Duration, user = new { username = track.Author } } }),
            next_href = next
        }));
        internal void Fail() => Requests[^1].SetException(new HttpRequestException("Fixture library page failure"));
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Library filtering wrote a like.");
    }
}
