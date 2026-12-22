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
            sawGlyphMorph |= likedFilterGlyph.Progress is > 0 and < 1;
            sawSpinner |= likedFilterGlyph.Loading && likedFilterGlyph.SpinnerRunning;
            if (!FilteringLikes && !likedFilterDebounce.Pending) return;
            if (paginationLoading.Value && (likedFilterNotice.IsVisible || !likedFilterGlyph.Loading))
                invalidFrame = "Filtered loading lost its field spinner or displayed a separate notice.";
            if (likedFilterGlyph.ActualWidth > 0 && (Math.Abs(likedFilterGlyph.ActualWidth - 20) > .1 || Math.Abs(likedFilterGlyph.ActualHeight - 20) > .1))
                invalidFrame = "Morphing the search icon changed its layout slot.";
            if (libraryState.LikesEmpty.Value && (likedFilterDebounce.Pending || paginationLoading.Value || nextHref != null || likesLoadingView.Skeleton.IsVisible))
                invalidFrame = "Empty-result text appeared before all likes were checked.";
            if (pageItems[likedGrid].LoadingCount != 0 || pageItems[likedList].LoadingCount != 0 || pageItems[likedCompactList].LoadingCount != 0)
                invalidFrame = "Filtered metadata loading displayed unrelated track skeletons.";
        }
        try
        {
            var transport = new LikesFilterTransport();
            api.Session = new("fixture", "fixture-token", "Test"); api.BrowserTransport = transport;
            me = new() { Id = 42, Username = "Likes filter fixture" }; signedIn.Value = true;
            await ShowWorkspaceAsync(); likedIdsReady = true;
            Window.FrameRendered += Sample;
            static SoundCloudTrack Track(long id, string title = "Другой трек", string author = "Library artist") =>
                new() { Id = id, Title = title, Duration = 120000, User = new() { Username = author } };
            var initial = Enumerable.Range(1, 30).Select(i => Track(95000 + i)).ToArray();
            const string removedArtwork = "https://i1.sndcdn.com/likes-removed-artwork-fixture.jpg";
            artworkLoader.ArtworkRequests[removedArtwork] = Task.FromResult<ImageSource?>(null);
            initial[0] = initial[0] with { ArtworkUrl = removedArtwork };
            libraryState.Likes = new(initial, null);
            libraryState.LikesMode.Value = TrackViewMode.Cards;
            ShowLibraryTracks();
            var placeholder = Icons.Source(Icons.MissingTrackArtwork);
            await WaitForLikedLayoutAsync(() => likedTiles.Values.Any(tile => tile.Track?.Id == initial[0].Id &&
                ReferenceEquals(tile.Cover.Source, placeholder) && tile.Cover.ActualWidth > 0));
            var filter = (GlassToolGroup)likedFilter.Parent!.Parent!.Parent!;
            var modes = (GlassToolGroup)VisualTree.Find(filter.Parent!.Parent!, element =>
                element is GlassToolGroup group && !ReferenceEquals(group, filter))!;
            await WaitForLikedLayoutAsync(() => filter.PopupBackdropPaintVersion > 0 && modes.PopupBackdropPaintVersion > 0);
            if (modes.Content is not StackPanel modeButtons || modeButtons.Children.Count != 3 ||
                modeButtons.Children.Any(button => button is not HeaderButton))
                throw new InvalidOperationException("Library view choices lost their shared navigation button style.");
            var missingTile = likedTiles.Values.First(tile => tile.Track?.Id == initial[0].Id);
            MoveActionPointer(missingTile.Cover.Bounds.Center);
            await WaitForLikedLayoutAsync(() => missingTile.OverlayOpacity > .999);
            if (missingTile.PlaybackButton is not ExpandedGlassButton)
                throw new InvalidOperationException("The missing artwork tile lost its glass playback button.");
            CaptureUiPreview("likes-glass-missing-cover");
            MoveActionPointer(new Point(2, 2));
            libraryState.Likes = new([Track(94001, "Догвилль", "тёмный принц"), Track(94002)], null);
            ShowLibraryTracks();
            likedFilter.Text = "тем"; likedFilter.Text = "темный"; likedFilter.Text = "принц догвилль темный";
            if (!likedFilterDebounce.Pending || libraryState.LikesEmpty.Value || pageItems[likedList].DataCount != 2)
                throw new InvalidOperationException("Typing bypassed debounce or flashed an empty result.");
            await WaitForLikedLayoutAsync(() => !likedFilterDebounce.Pending && pageItems[likedList].DataCount == 1);
            if (pageItems[likedGrid].DataCount != 1 || pageItems[likedCompactList].DataCount != 1 || likedFilterStatus.IsVisible)
                throw new InvalidOperationException("Normalized multiword search differs across library views.");
            likedFilter.Text = "";
            if (likedFilterDebounce.Pending || pageItems[likedList].DataCount != 2)
                throw new InvalidOperationException("Clearing the query was delayed.");
            Console.WriteLine("LIKES_FILTER_INPUT_OK: debounced burst, immediate clear, ё/е and title/artist words in any order");
            string Cursor(string value) => "https://api-v2.soundcloud.com/users/42/likes?cursor=" + value;
            void Start(string cursor)
            {
                likedFilter.Text = "";
                libraryState.Likes = new(initial, Cursor(cursor));
                ShowLibraryTracks();
                likedFilter.Text = "ВШБ";
            }
            async Task Pending(int count)
            {
                await WaitForLikedLayoutAsync(() => transport.Requests.Count == count && paginationLoading.Value);
                if (transport.MaxConcurrent != 1 || libraryState.LikesEmpty.Value || likedFilterNotice.IsVisible || !likedFilterGlyph.Loading || likedFilterRetry.IsVisible)
                    throw new InvalidOperationException("Library filtering overlapped requests or lost its incomplete-search state.");
            }
            foreach (var mode in Enum.GetValues<TrackViewMode>())
            {
                libraryState.LikesMode.Value = mode;
                var before = transport.Requests.Count;
                Start(mode + "-1");
                if (mode == TrackViewMode.Cards)
                {
                    await Pending(before + 1);
                    await WaitForLikedLayoutAsync(() => !likedFilterGlyph.Animating && likedFilterGlyph.Progress > .99 && likedFilterGlyph.SpinnerRunning);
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
                if (pageItems[likedList].DataCount != 20)
                    throw new InvalidOperationException("Matches were not displayed while older likes were being checked.");
                transport.Reply([Track(98001, "ВШБ (feat. CUPSIZE)", "GRILLYAZH")], null);
                await WaitForLikedLayoutAsync(() => nextHref == null && !paginationLoading.Value && !likedFilterGlyph.Loading && !likedFilterGlyph.Animating && !likedFilterGlyph.SpinnerRunning && pageItems[likedList].DataCount == 21);
                if (libraryState.LikesEmpty.Value || likedFilterNotice.IsVisible || libraryState.Likes?.Tracks.Length != 81)
                    throw new InvalidOperationException("The oldest liked track was not retained in the completed library search.");
                likedFilter.Text = "grillyazh";
                await WaitForLikedLayoutAsync(() => !likedFilterDebounce.Pending);
                if (pageItems[likedList].DataCount != 1 || !tracks.Any(track => track.Id == 98001))
                    throw new InvalidOperationException("Author filtering lost an older liked track.");
                likedFilter.Text = "совсем отсутствующий трек";
                await WaitForLikedLayoutAsync(() => !likedFilterDebounce.Pending && !likedFilterGlyph.Loading && !likedFilterGlyph.Animating && !likedFilterGlyph.SpinnerRunning);
                if (!libraryState.LikesEmpty.Value || likedFilterNotice.IsVisible || transport.Requests.Count != before + 6)
                    throw new InvalidOperationException("A completed library search did not distinguish an absent song from loading.");
                if (mode == TrackViewMode.List && likedCompactList.IsVisible)
                    throw new InvalidOperationException("An empty compact library retains its previous row's paint and hit targets.");
                likedFilter.Text = "";
                if (pageItems[likedList].DataCount != 81 || transport.Requests.Count != before + 6)
                    throw new InvalidOperationException("Clearing the filter discarded loaded likes or fetched the library again.");
                Console.WriteLine($"LIKES_FILTER_UI_OK: {mode}; six metadata pages, three empty pages, full-viewport continuation, oldest title/author match, final empty result and cached reuse");
            }
            likedFilter.Text = "нет такого трека";
            SetLikesLoading(true); ReplaceTracks(new([], null));
            await WaitForLoginFrameAsync();
            SetLikesLoading(false);
            if (libraryState.LikesEmpty.Value)
                throw new InvalidOperationException("An empty result overlapped the initial skeleton's fade-out.");
            await WaitForLikedLayoutAsync(() => !likesLoadingView.Skeleton.IsVisible && libraryState.LikesEmpty.Value);

            var calls = transport.Requests.Count;
            Start("error"); await Pending(calls + 1);
            transport.Fail();
            await WaitForLikedLayoutAsync(() => !paginationLoading.Value && likedFilterRetry.IsVisible);
            for (var i = 0; i < 3; i++) await WaitForLoginFrameAsync();
            if (libraryState.LikesEmpty.Value || transport.Requests.Count != calls + 1)
                throw new InvalidOperationException("A failed library scan claimed no matches or retried automatically.");
            RetryLikedFilter(); await Pending(calls + 2);
            // A changed query uses the response against its current filter.
            likedFilter.Text = "grillyazh";
            transport.Reply([Track(98001, "ВШБ (feat. CUPSIZE)", "GRILLYAZH")], null);
            await WaitForLikedLayoutAsync(() => !likedFilterDebounce.Pending && !likedFilterGlyph.Loading && !likedFilterGlyph.Animating && !likedFilterGlyph.SpinnerRunning && !paginationLoading.Value && nextHref == null && pageItems[likedList].DataCount == 1);
            if (likedFilterRetry.IsVisible || likedFilterNotice.IsVisible)
                throw new InvalidOperationException("A successful retry retained the failed-filter notice.");

            calls = transport.Requests.Count;
            Start("clear"); await Pending(calls + 1);
            likedFilter.Text = "";
            transport.Reply(Enumerable.Range(1, 30).Select(n => Track(99000 + n)).ToArray(), Cursor("after-clear"));
            await WaitForLikedLayoutAsync(() => !paginationLoading.Value && tracks.Count == 60);
            for (var i = 0; i < 3; i++) await WaitForLoginFrameAsync();
            if (transport.Requests.Count != calls + 1 || likedFilterStatus.IsVisible || likedFilterRetry.IsVisible)
                throw new InvalidOperationException("Clearing the query kept scanning the remaining library.");

            calls = transport.Requests.Count;
            Start("cycle"); await Pending(calls + 1);
            transport.Reply([], Cursor("cycle"));
            await WaitForLikedLayoutAsync(() => !paginationLoading.Value && likedFilterRetry.IsVisible);
            for (var i = 0; i < 3; i++) await WaitForLoginFrameAsync();
            if (transport.Requests.Count != calls + 1 || libraryState.LikesEmpty.Value)
                throw new InvalidOperationException("A repeated library cursor looped or pretended the search was complete.");

            calls = transport.Requests.Count;
            Start("late"); await Pending(calls + 1);
            await pageCoordinator.OpenAsync(Page.Feed);
            transport.Reply([Track(99999, "ВШБ late")], null);
            await WaitForLoginFrameAsync(); await WaitForLoginFrameAsync();
            if (page.Value != Page.Feed || tracks.Any(track => track.Id == 99999) || paginationLoading.Value || invalidFrame != null)
                throw new InvalidOperationException(invalidFrame ?? "A cancelled library response changed another page.");
            await WaitForLikedLayoutAsync(() => !likedFilterGlyph.Loading && !likedFilterGlyph.Animating && !likedFilterGlyph.SpinnerRunning);
            if (!sawGlyphMorph || !sawSpinner || likedFilterGlyph.Progress != 0)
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
