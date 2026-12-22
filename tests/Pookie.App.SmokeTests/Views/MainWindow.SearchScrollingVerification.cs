using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifySearchScrollingAsync()
    {
        await VerifyLyricSearchAsync();
        await _navigation.PageCoordinator.OpenAsync(Page.Library);
        await WaitForLikedLayoutAsync(() => _library.OverviewScroll.ActualHeight > 100 && SmoothScroll.Maximum(_shellControls.ShellScroll) > 400 && _navigation.SmoothScrolls.ContainsKey(_shellControls.ShellScroll));
        _shellControls.ShellScroll.SetScrollOffsets(0, 0);
        var preview = _library.OverviewSections["recent"].Grid;
        await WaitForLikedLayoutAsync(() => preview.ActualWidth > 100);
        var point = new Point(preview.Bounds.X + 30, preview.Bounds.Y + 30);
        RouteSearchTestWheel(point);
        await WaitForLikedLayoutAsync(() => _shellControls.ShellScroll.VerticalOffset > 20);
        var wheelOffset = _shellControls.ShellScroll.VerticalOffset;
        RouteSearchTestWheel(new Point(preview.Bounds.X + 30, Math.Max(80, preview.Bounds.Y + 40)));
        await WaitForLikedLayoutAsync(() => _shellControls.ShellScroll.VerticalOffset > wheelOffset + 20);
        if (preview.FindVisualChild<ScrollViewer>() is not ScrollViewer { VerticalOffset: 0 })
            throw new InvalidOperationException("Overview wheel scrolled a nested card grid instead of the page");
        var artGate = new TaskCompletionSource<ImageSource?>();
        const string url = "https://i1.sndcdn.com/search-fixture-large.jpg";
        _artwork.Loader.ArtworkRequests[url] = artGate.Task;
        var pixels = new byte[32 * 32 * 4];
        for (var y = 0; y < 32; y++)
        for (var x = 0; x < 32; x++)
        {
            var i = (y * 32 + x) * 4;
            pixels[i] = (byte)(x < 16 ? 220 : 40);
            pixels[i + 1] = (byte)(y < 16 ? 120 : 40);
            pixels[i + 2] = (byte)(x < 16 ? 40 : 220);
            pixels[i + 3] = 255;
        }
        var art = ImageSource.FromBgraPixels(32, 32, pixels);
        var track = new SoundCloudTrack { Id = 70001, Title = "Кис — поиск", Duration = 126000, ArtworkUrl = url, User = new() { Id = 70, Username = "Исполнитель" } };
        var prepared = _artwork.PrepareTrackArtworkAsync([track], _runtime.Lifetime.Token);
        var cover = new Image(); _ = _artwork.Covers.ArtworkLayer(cover);
        _artwork.Covers.SetCardArtwork(cover, null, url);
        if (prepared.IsCompleted || cover.Source != null || !ArtworkSkeleton(cover).IsVisible || !ReferenceEquals(_artwork.Loader.SharedArtworkAsync(url), artGate.Task))
            throw new InvalidOperationException("Pending artwork became a placeholder or did not share its request");
        artGate.SetResult(art); await prepared;
        _artwork.Covers.SetCardArtwork(cover, await _artwork.Loader.GetLibraryArtworkAsync(track), url, finished: true);
        if (!ReferenceEquals(cover.Source, art) || ArtworkSkeleton(cover).IsVisible)
            throw new InvalidOperationException("Artwork shimmer did not resolve directly to the cover");
        const string missingUrl = "https://i1.sndcdn.com/search-missing-artwork-fixture.jpg";
        var missing = new Image();
        var missingLayer = _artwork.Covers.ArtworkLayer(missing);
        _track.Details.Playlists.Add(missingLayer);
        try
        {
            _artwork.Covers.SetCardArtwork(missing, null, missingUrl, finished: true);
            _artwork.Covers.ClearCardArtwork(missing);
            _artwork.Covers.SetCardArtwork(missing, null, missingUrl);
            var fallback = Icons.Source(Icons.MissingTrackArtwork);
            var skipped = _artwork.Loader.FetchImageAsync(missingUrl, _runtime.Lifetime.Token);
            if (!ReferenceEquals(missing.Source, fallback) || ArtworkSkeleton(missing).IsVisible ||
                !skipped.IsCompletedSuccessfully || skipped.Result != null)
                throw new InvalidOperationException("Rebinding missing artwork restarted the shimmer or image request.");
            _artwork.Covers.SetCardArtwork(missing, null, url);
            if (!ReferenceEquals(missing.Source, fallback) || ArtworkSkeleton(missing).IsVisible)
                throw new InvalidOperationException("A new artwork URL hid the existing placeholder before its image was ready.");
            _artwork.Covers.SetCardArtwork(missing, art, url, finished: true);
            if (!ReferenceEquals(missing.Source, art) || missingLayer.Children[1] is not Image old || !ReferenceEquals(old.Source, fallback))
                throw new InvalidOperationException("Recovered artwork did not replace the placeholder with a local fade.");
        }
        finally
        {
            _artwork.Covers.ClearCardArtwork(missing);
            _track.Details.Playlists.Remove(missingLayer);
        }

        var user = new SoundCloudUser { Id = 70, Username = "Исполнитель", FollowersCount = 1234, AvatarUrl = url };
        var playlist = new SoundCloudPlaylist { Id = 80, Title = "Альбом", IsAlbum = true, ArtworkUrl = url, TrackCount = 8, User = user };
        LibraryItem[] results = [LibraryItem.FromTrack(track), new("user:70", user.Username, "1 234 подписчика", url, User: user), LibraryData.FromPlaylist(playlist),
            LibraryItem.FromTrack(track with { Id = 70002, Title = "Кис-Кис — ЛБТД" }),
            LibraryItem.FromTrack(track with { Id = 70003, Title = "Кис — любимая песня" }),
            LibraryItem.FromTrack(track with { Id = 70004, Title = "Кис — ночной плейлист" }),
            LibraryData.FromPlaylist(playlist with { Id = 81, IsAlbum = false, Title = "Кис — подборка" })];
        async Task SearchFixture(SearchSection section, LibraryItem[] items) => await _navigation.PageCoordinator.LoadAsync(new(Page.Search, Search: "Кис", Section: section), async _ =>
        {
            _searchState.Query.Value = "Кис"; _searchState.Section.Value = section; _search.SearchHeading.Value = "Результаты для «Кис»";
            await _artwork.PrepareCollectionArtworkAsync(items, _runtime.Lifetime.Token, rows: true);
            _search.SetSearchResults(new(items, null));
        });
        await SearchFixture(SearchSection.All, [results[1]]);
        await WaitForLikedLayoutAsync(() => _search.SearchViews.Values.Any(view => view.Block?.Kind == SearchBlockKind.Hero &&
            view.Hero?.Item?.User == user));
        var artistHero = _search.SearchViews.Values.Single(view => view.Block?.Kind == SearchBlockKind.Hero).Hero!;
        if (artistHero.Play.Parent is not Button { StyleName: TrackButtons.Glass } ||
            !ReferenceEquals(artistHero.Play.Source, Icons.Source("arrow-right", TrackButtons.OnSurface)))
            throw new InvalidOperationException("The top artist result lost its glass navigation button.");
        await SearchFixture(SearchSection.All, results);
        await WaitForLikedLayoutAsync(() => _search.SearchViews.Values.Any(view => view.Block?.Kind == SearchBlockKind.Hero && view.Hero!.Card.ActualWidth > 100));
        var hero = _search.SearchViews.Values.Single(view => view.Block?.Kind == SearchBlockKind.Hero).Hero!;
        await WaitForLikedLayoutAsync(() => hero.Backdrop.Source != null && hero.Backdrop.Opacity > .999);
        if (hero.Item?.Key != "track:70001" || hero.Tracks.Count(row => row.Track != null) != 4 || Math.Abs(hero.Tracks[0].Root.ActualHeight - 64) > 1 / Window.DpiScale ||
            !_search.SearchBlocks().Any(block => block.Title == "Исполнители") || !_search.SearchBlocks().Any(block => block.Title == "Альбомы") || !_search.SearchBlocks().Any(block => block.Title == "Плейлисты"))
            throw new InvalidOperationException("Search did not show a best result, compact songs and grouped entity cards");
        void CheckCompactSearchClip(CompactTrackRow row)
        {
            var viewport = (ScrollViewer)_search.SearchList.FindVisualChild<ScrollViewer>()!;
            if (row.HoverFill.Bounds.X < viewport.Bounds.X - .5 || row.HoverFill.Bounds.Right > viewport.Bounds.Right + .5 ||
                row.Duration.Bounds.Right + 6 > row.HoverFill.Bounds.Right + 1)
                throw new InvalidOperationException($"Search hover was clipped by its actual scroll viewport: hover={row.HoverFill.Bounds}, viewport={viewport.Bounds}");
        }
        CheckCompactSearchClip(hero.Tracks[0]);
        hero.Tracks[0].Hovered = true; _rows.RefreshCompactTrackRow(hero.Tracks[0]);
        await WaitForLikedLayoutAsync(() => hero.Tracks[0].HoverFill.Strength > .999);
        CaptureUiPreview("search-song-hover");
        hero.Tracks[0].Hovered = false; _rows.RefreshCompactTrackRow(hero.Tracks[0]);
        var songsHeading = hero.SongsSection.Children.OfType<TextBlock>().Single();
        if (Math.Abs(hero.Tracks[0].Cover.Bounds.X - songsHeading.Bounds.X) > 1 ||
            hero.Tracks[0].HoverFill.Bounds.X >= songsHeading.Bounds.X ||
            !hero.SongsSection.Bounds.Contains(hero.Tracks[0].HoverFill.Bounds))
            throw new InvalidOperationException("Search compact song hover background clips or no longer aligns its cover with the heading.");
        var searchTitle = (TextBlock)VisualTree.Find(Window.Content, element => element is TextBlock title && title.Text == _search.SearchHeading.Value)!;
        if (searchTitle.Bounds.Y - _shellControls.ContentFrame.Bounds.Y > _shellControls.ContentFrame.Padding.Top + 1 ||
            ((DockPanel)_searchState.SearchLoadingView.Root.Parent!.Parent!).Bounds.Bottom - _search.SearchList.Bounds.Bottom > 1)
            throw new InvalidOperationException("Search retained the empty page header or pagination footer spacing");
        CaptureUiPreview("search-all");
        var savedTrack = _playbackState.CurrentTrack; var savedPlaying = _playbackState.IsPlaying.Value;
        _playback.PollTimer.Stop();
        try
        {
            _playbackState.CurrentTrack = track; _playbackState.IsPlaying.Value = true; _social.LikedIds.Add(track.Id); _search.RefreshSearchPlayback();
            if (!ReferenceEquals(hero.Play.Source, Icons.Source("pause-solid", TrackButtons.OnSurface)) ||
                !hero.Tracks[0].Overlay.ShowsPause)
                throw new InvalidOperationException("Search playback icons did not react immediately");
            await WaitForLikedLayoutAsync(() => ReferenceEquals(hero.Tracks[0].Heart.Source, Icons.Source("heart-filled", PlayerAppearance.LikedHeart)));
            _playbackState.IsPlaying.Value = false; _search.RefreshSearchPlayback();
            if (!ReferenceEquals(hero.Play.Source, Icons.Source("play-solid", TrackButtons.OnSurface)) || hero.Tracks[0].Overlay.ShowsPause)
                throw new InvalidOperationException("Search pause did not restore its play icon");
        }
        finally { _playbackState.CurrentTrack = savedTrack; _playbackState.IsPlaying.Value = savedPlaying; _social.LikedIds.Remove(track.Id); _search.RefreshSearchPlayback(); _playback.PollTimer.Start(); }
        Window.WindowSize = WindowSize.Resizable(720, 840, minWidth: 640, minHeight: 680);
        await WaitForLikedLayoutAsync(() => Window.ClientSize.Width < 760 && _search.SearchViews.Values.Any(view => view.Block?.Kind == SearchBlockKind.Hero &&
            view.Hero!.SongsSection.Bounds.Y > view.Hero!.Card.Bounds.Bottom));
        hero = _search.SearchViews.Values.Single(view => view.Block?.Kind == SearchBlockKind.Hero).Hero!;
        CheckCompactSearchClip(hero.Tracks[0]);
        CaptureUiPreview("search-narrow");
        Window.WindowSize = WindowSize.Resizable(1000, 840, minWidth: 1000, minHeight: 680);
        await WaitForLikedLayoutAsync(() => Window.ClientSize.Width >= 999 && _search.SearchViews.Values.Any(view => view.Block?.Kind == SearchBlockKind.Hero &&
            view.Hero!.SongsSection.Bounds.X > view.Hero!.Card.Bounds.Right));
        await SearchFixture(SearchSection.People, [results[1]]);
        await _navigation.PageCoordinator.MoveAsync(-1);
        if (_navigation.CurrentPage.Value != Page.Search || _searchState.Section.Value != SearchSection.All || _searchState.Results?.Items.Length != results.Length || _searchState.Query.Value != "Кис")
            throw new InvalidOperationException("Search back history lost the category, query or mixed results");
        await _navigation.PageCoordinator.MoveAsync(1);
        if (_searchState.Section.Value != SearchSection.People || _searchState.Results?.Items.Single().User?.Id != user.Id)
            throw new InvalidOperationException("Search forward history lost people results");
        var playlistFixtures = Enumerable.Range(0, 36).Select(index => LibraryData.FromPlaylist(
            playlist with { Id = 72000 + index, IsAlbum = false, Title = "Подборка " + index })).ToArray();
        await SearchFixture(SearchSection.Playlists, playlistFixtures);
        await WaitForLikedLayoutAsync(() => _search.SearchBlocks().First().Items?.Length == 4 && _search.RenderedSearchColumns == 4);
        Window.WindowSize = WindowSize.Resizable(1440, 840, minWidth: 640, minHeight: 680);
        await WaitForLikedLayoutAsync(() => Window.ClientSize.Width >= 1439 && _search.RenderedSearchColumns == 6 &&
            _search.SearchViews.Values.Any(view => view.Block?.Kind == SearchBlockKind.Cards && view.Block.Items?.Length == 6 &&
                view.CardGrid?.ItemsSource.Count == 6 && view.CardGrid.ActualWidth > 1000));
        if (_search.SearchBlocks().Where(block => block.Kind == SearchBlockKind.Cards).SelectMany(block => block.Items!).Count() != 36)
            throw new InvalidOperationException("Expanding a search grid lost cards while regrouping rows");
        await Task.Delay(350, _runtime.Lifetime.Token);
        var visiblePlaylistCards = _libraryView.CollectionCards.Values.Where(card => card.Item.Playlist is { Id: >= 72000 and < 72036 } && card.Cover.Bounds.Y >= _search.SearchList.Bounds.Y && card.Cover.Bounds.Y < _search.SearchList.Bounds.Bottom).ToArray();
        if (visiblePlaylistCards.GroupBy(card => Math.Round(card.Cover.Bounds.Y)).First().Count() != 6)
            throw new InvalidOperationException("Expanded search bound six cards but did not arrange them across the visible row");
        CaptureUiPreview("search-playlists-wide");
        Window.WindowSize = WindowSize.Resizable(1000, 840, minWidth: 1000, minHeight: 680);
        await WaitForLikedLayoutAsync(() => Window.ClientSize.Width < 1001 && _search.RenderedSearchColumns == 4 &&
            _search.SearchViews.Values.Any(view => view.Block?.Kind == SearchBlockKind.Cards && view.Block.Items?.Length == 4));
        await SearchFixture(SearchSection.Tracks, Enumerable.Range(0, 100).Select(index => LibraryItem.FromTrack(track with { Id = 71000 + index })).ToArray());
        // Binding updates the track ID immediately. A recycled row may still
        // have the bounds of an earlier page until the new layout is rendered.
        await WaitForLoginFrameAsync();
        await WaitForLikedLayoutAsync(() => _search.SearchViews.Values.Any(view => view.LibraryTrack is { Track.Id: 71000 } row &&
            Math.Abs(row.Root.ActualHeight - TrackRowLayout.Height) < 1 / Window.DpiScale && Math.Abs(row.Cover.ActualWidth - TrackRowLayout.CoverSize) < 1 / Window.DpiScale && Math.Abs(row.Waveform.ActualHeight - TrackRowLayout.WaveformHeight) < 1 / Window.DpiScale) &&
            _search.SearchViews.Values.Any(view => view.LibraryTrack is { Track.Id: 71001 } next && next.Root.ActualHeight > 0));
        var librarySearchRows = _search.SearchViews.Values.Where(view => view.Block?.Kind == SearchBlockKind.LibraryTrack &&
            view.LibraryTrack?.Track != null).Select(view => view.LibraryTrack!).OrderBy(row => row.Root.Bounds.Y).ToArray();
        var firstSearchRow = librarySearchRows.First(row => row.Track!.Id == 71000);
        var nextSearchRow = librarySearchRows.First(row => row.Track!.Id == 71001);
        if (_search.SearchList.ItemsSource.Count != 100 || librarySearchRows.Length > 20 ||
            Math.Abs(nextSearchRow.Root.Bounds.Y - firstSearchRow.Root.Bounds.Y - TrackRowLayout.Stride) > 1 ||
            firstSearchRow.Author.Bounds.Y >= firstSearchRow.Title.Bounds.Y ||
            !ReferenceEquals(_rowState.LikedRows[firstSearchRow.Root], firstSearchRow) ||
            _searchState.SearchLoadingView.Skeleton.CompactList || _lists.PageItems[_search.SearchList].Style != LoadingRowStyle.Waveform)
            throw new InvalidOperationException($"Unexpected search rows, items={_search.SearchList.ItemsSource.Count}, " +
                $"realized={librarySearchRows.Length}, stride={nextSearchRow.Root.Bounds.Y - firstSearchRow.Root.Bounds.Y}, " +
                $"author={firstSearchRow.Author.Bounds.Y}, title={firstSearchRow.Title.Bounds.Y}, " +
                $"shared={ReferenceEquals(_rowState.LikedRows[firstSearchRow.Root], firstSearchRow)}, " +
                $"compact={_searchState.SearchLoadingView.Skeleton.CompactList}, style={_lists.PageItems[_search.SearchList].Style}.");
        _playback.PollTimer.Stop();
        var savedPosition = _rowState.LikedPlaybackPosition;
        try
        {
            _playbackState.CurrentTrack = firstSearchRow.Track; _playbackState.IsPlaying.Value = true; _rows.RefreshLikedRows(30);
            if (!firstSearchRow.ShowsPause || firstSearchRow.Waveform.Progress < .2 || nextSearchRow.ShowsPause)
                throw new InvalidOperationException("Library-style search rows did not react to playback and progress");
            _playbackState.IsPlaying.Value = false; _rows.RefreshLikedRows();
            if (firstSearchRow.ShowsPause) throw new InvalidOperationException("Search waveform row did not restore play after pausing");
        }
        finally { _playbackState.CurrentTrack = savedTrack; _playbackState.IsPlaying.Value = savedPlaying; _rows.RefreshLikedRows(savedPosition); _playback.PollTimer.Start(); }
        await Task.Delay(350, _runtime.Lifetime.Token);
        CaptureUiPreview("search-tracks");

        var previousSession = _runtime.Api.Session; var previousTransport = _runtime.Api.BrowserTransport;
        var browser = new PaginationBrowser();
        try
        {
            _runtime.Api.Session = new("fixture", "fixture-token", "Test"); _runtime.Api.BrowserTransport = browser;
            // A mixed response can insert another artist row above the tracks being
            // read. Preserve the visible track, not an obsolete absolute pixel offset.
            var groupedTracks = Enumerable.Range(0, 60).Select(index => LibraryItem.FromTrack(track with { Id = 73000 + index })).ToArray();
            await SearchFixture(SearchSection.All, results.Where(item => item.User != null || item.Playlist != null).Concat(groupedTracks).ToArray());
            _searchState.Results = _searchState.Results! with { NextHref = "https://api-v2.soundcloud.com/search?cursor=grouped" };
            await WaitForLikedLayoutAsync(() => _pages.NavigationScroll() is { } scroll && SmoothScroll.Maximum(scroll) > 1000);
            var groupedScroll = _pages.NavigationScroll()!;
            await Task.Delay(200, _runtime.Lifetime.Token);
            _search.SearchList.ScrollIntoView(_search.SearchList.ItemsSource.Count - 1); _pages.CheckPageEnd();
            try { await WaitForLikedLayoutAsync(() => browser.Calls == 1 && _navigation.PaginationLoading.Value); }
            catch (Exception error) { throw new InvalidOperationException($"Grouped pagination did not start: calls={browser.Calls}, loading={_navigation.PaginationLoading.Value}, cursor={_pages.PageCursor()}, failed={_navigation.Pagination.FailedCursor}, status={_navigation.Status.Value}, offset={groupedScroll.VerticalOffset}, max={SmoothScroll.Maximum(groupedScroll)}", error); }
            await Task.Delay(150, _runtime.Lifetime.Token);
            _search.SearchList.ScrollIntoView(40);
            await Task.Delay(150, _runtime.Lifetime.Token);
            var anchor = _rowState.CompactTrackRows.Where(row => row.Track?.Id is >= 73000 and < 73060 &&
                row.Root.Bounds.Y >= groupedScroll.Bounds.Y && row.Root.Bounds.Y < groupedScroll.Bounds.Bottom).OrderBy(row => row.Root.Bounds.Y).First();
            CheckCompactSearchClip(anchor);
            anchor.Hovered = true; _rows.RefreshCompactTrackRow(anchor);
            await WaitForLikedLayoutAsync(() => anchor.HoverFill.Strength > .999);
            CaptureUiPreview("search-more-song-hover");
            anchor.Hovered = false; _rows.RefreshCompactTrackRow(anchor);
            var anchorId = anchor.Track!.Id; var anchorY = anchor.Root.Bounds.Y;
            var newArtists = Enumerable.Range(71, 4).Select(id => (object)new { kind = "user", id, username = "New artist " + id });
            var newTracks = Enumerable.Range(73060, 10).Select(id => (object)new { kind = "track", id, title = "Next track " + id, duration = 120000 });
            browser.Reply.SetResult(JsonSerializer.Serialize(new { collection = newArtists.Concat(newTracks).ToArray(), next_href = (string?)null }));
            await WaitForLikedLayoutAsync(() => !_navigation.PaginationLoading.Value && _searchState.Results?.NextHref == null);
            await Task.Delay(200, _runtime.Lifetime.Token);
            var retained = _rowState.CompactTrackRows.FirstOrDefault(row => row.Track?.Id == anchorId && Math.Abs(row.Root.Bounds.Y - anchorY) < 2);
            if (retained == null) throw new InvalidOperationException($"Grouped pagination moved track {anchorId} from Y={anchorY}: now={string.Join(';', _rowState.CompactTrackRows.Where(row => row.Track?.Id == anchorId).Select(row => row.Root.Bounds.Y))}, offset={groupedScroll.VerticalOffset}");
            browser = new PaginationBrowser(); _runtime.Api.BrowserTransport = browser;
            _likes.LikedFilter.Text = ""; _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
            var fixtures = Enumerable.Range(1, 30).Select(id => new SoundCloudTrack { Id = 80000 + id, Title = "Трек " + id, Duration = 120000 }).ToArray();
            _likes.ShowLibraryTracks(); _likes.ReplaceTracks(new(fixtures, "https://api-v2.soundcloud.com/users/42/likes?cursor=next"));
            await WaitForLikedLayoutAsync(() => _pages.NavigationScroll() is { } scroll && SmoothScroll.Maximum(scroll) > 1000);
            var viewer = _pages.NavigationScroll()!;
            await WaitForLikedLayoutAsync(() => _navigation.SmoothScrolls.ContainsKey(viewer));
            if (((DockPanel)_library.LikesLoadingView.Root.Parent!.Parent!).Bounds.Bottom - _likes.LikedList.Bounds.Bottom > 15)
                throw new InvalidOperationException("Likes retained the empty footer and its dock spacing");
            var motion = _navigation.SmoothScrolls[viewer];
            viewer.SetScrollOffsets(0, 0);
            motion.Scroll(240);
            if (viewer.VerticalOffset > 1) throw new InvalidOperationException("Smooth scrolling jumped to its destination immediately");
            await WaitForLikedLayoutAsync(() => viewer.VerticalOffset is > 1 and < 239);
            motion.Scroll(240);
            await WaitForLikedLayoutAsync(() => Math.Abs(viewer.VerticalOffset - 480) < 1);
            var previousOffset = viewer.VerticalOffset;
            for (var index = 0; index < 20; index++)
            {
                motion.Scroll(48);
                await Task.Delay(16, _runtime.Lifetime.Token);
                if (viewer.VerticalOffset < previousOffset - .5)
                    throw new InvalidOperationException("Continuous wheel input reversed the scroll movement");
                previousOffset = viewer.VerticalOffset;
            }
            await WaitForLikedLayoutAsync(() => Math.Abs(viewer.VerticalOffset - 1440) < 1);
            motion.Scroll(240); viewer.SetScrollOffsets(0, 120);
            await Task.Delay(280, _runtime.Lifetime.Token);
            if (Math.Abs(viewer.VerticalOffset - 120) > 1) throw new InvalidOperationException("Scrolling animation overrode an external scroll change");
            viewer.SetScrollOffsets(0, SmoothScroll.Maximum(viewer));
            await WaitForLikedLayoutAsync(() => browser.Calls == 1 && _navigation.PaginationLoading.Value);
            if (_lists.PageItems[_likes.LikedList].LoadingCount != 3 || _likes.LikedList.ItemsSource.GetItem(30) is not LoadingSlot)
                throw new InvalidOperationException("Pagination did not append skeletons inside the list");
            await Task.Delay(150, _runtime.Lifetime.Token);
            viewer.SetScrollOffsets(0, SmoothScroll.Maximum(viewer));
            await Task.Delay(150, _runtime.Lifetime.Token);
            CaptureUiPreview("likes-pagination-skeleton");
            _libraryView.State.LikesMode.Value = TrackViewMode.Cards;
            if (_lists.PageItems[_likes.LikedList].LoadingCount != 0 || _lists.PageItems[_likes.LikedGrid].LoadingCount != _likesState.LibraryColumns)
                throw new InvalidOperationException("Pagination skeletons did not follow a list/grid view change");
            _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _likes.LikedList.IsVisible);
            // The user keeps scrolling while the network reply is pending. The arriving
            // page must preserve this position in real rows. Scroll past all three
            // temporary rows so their removal cannot legitimately clamp the offset.
            viewer.SetScrollOffsets(0, viewer.VerticalOffset - 3 * TrackRowLayout.Stride);
            var offset = viewer.VerticalOffset;
            for (var i = 0; i < 10; i++) _pages.CheckPageEnd();
            if (browser.Calls != 1) throw new InvalidOperationException("Infinite scrolling issued overlapping page requests");
            browser.Reply.SetResult("{\"collection\":[{\"track\":{\"id\":80030,\"title\":\"Duplicate\"}},{\"track\":{\"id\":80031,\"title\":\"Next\"}}],\"next_href\":null}");
            await WaitForLikedLayoutAsync(() => _likesState.Tracks.Count == 31 && !_navigation.PaginationLoading.Value && _pages.PageScroll.PendingOffset == null);
            if (Math.Abs(viewer.VerticalOffset - offset) > 1 || _likesState.NextHref != null || _lists.PageItems[_likes.LikedList].LoadingCount != 0 || _likes.LikedList.ItemsSource.Count != 31)
                throw new InvalidOperationException("Appending a page moved the viewport or retained a finished cursor");
            browser.Reply = new();
            _likes.ReplaceTracks(new(fixtures, "https://api-v2.soundcloud.com/users/42/likes?cursor=failed"));
            viewer.SetScrollOffsets(0, SmoothScroll.Maximum(viewer)); _pages.CheckPageEnd();
            await WaitForLikedLayoutAsync(() => browser.Calls == 2);
            browser.Reply.SetException(new HttpRequestException("Fixture network failure"));
            await WaitForLikedLayoutAsync(() => !_navigation.PaginationLoading.Value && _navigation.Pagination.FailedCursor != null);
            for (var i = 0; i < 10; i++) _pages.CheckPageEnd();
            if (browser.Calls != 2 || _lists.PageItems[_likes.LikedList].LoadingCount != 0)
                throw new InvalidOperationException("Failed pagination silently retried in a loop");
            browser.Reply = new();
            _likes.ReplaceTracks(new(fixtures, "https://api-v2.soundcloud.com/users/42/likes?cursor=late"));
            viewer.SetScrollOffsets(0, SmoothScroll.Maximum(viewer)); _pages.CheckPageEnd();
            await WaitForLikedLayoutAsync(() => browser.Calls == 3);
            await _navigation.PageCoordinator.OpenAsync(Page.Feed);
            var feedIds = _likesState.Tracks.Select(item => item.Id).ToArray();
            browser.Reply.TrySetResult("{\"collection\":[{\"track\":{\"id\":89999,\"title\":\"Late\"}}]}");
            await Task.Delay(100, _runtime.Lifetime.Token);
            if (!feedIds.SequenceEqual(_likesState.Tracks.Select(item => item.Id)) || _navigation.PaginationLoading.Value)
                throw new InvalidOperationException("A stale pagination response changed the new page");
        }
        finally { _runtime.Api.Session = previousSession; _runtime.Api.BrowserTransport = previousTransport; _artwork.Covers.StopCardArtwork(cover); }
        Console.WriteLine("UI_SEARCH_SCROLL_OK: overview wheel routing through cards, removed pagination indicators, search header spacing, responsive search regrouping from 4 to 6 columns and back, shared virtualized library track rows and waveform skeletons, compact overview songs, in-page pagination skeletons, immediate playback/like icons, category history, cover readiness, continuous smooth wheel input, single pagination requests, stable viewport while appending and inserting grouped results, cancellation");
    }

    private sealed class PaginationBrowser : ISoundCloudBrowserTransport
    {
        public int Calls { get; private set; }
        public TaskCompletionSource<string> Reply { get; set; } = new();
        public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default)
        { Calls++; return JsonDocument.Parse(await Reply.Task.WaitAsync(cancellationToken)); }
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Unexpected write");
    }

    private void RouteSearchTestWheel(Point point, double delta = -3)
    {
        var router = typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowInputRouter", throwOnError: true)!;
        var method = router.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            .Single(method => method.Name == "MouseWheel" && method.GetParameters().Length == 8);
        method.Invoke(null, [Window, point, new Point(0, 0), new Vector(0, delta), false, false, false, ModifierKeys.None]);
    }
}
