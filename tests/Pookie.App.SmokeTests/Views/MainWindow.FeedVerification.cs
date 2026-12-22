using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyFeedAsync()
    {
        try
        {
            _playback.PollTimer.Stop();
            var fixture = new FeedFixture(); _runtime.Api.Session = new("fixture", "fixture-token", "Test"); _runtime.Api.BrowserTransport = fixture;
            var performance = Environment.GetEnvironmentVariable("POOKIE_FEED_SCROLL_PERF") == "1";
            if (performance) fixture.Tracks = fixture.Tracks.Select(track => track with
            { Visuals = new(true, [new("https://i1.sndcdn.com/feed-fixture-art.jpg")]) }).ToArray();
            _identity.User = new() { Id = 42, Username = "Мой профиль" }; _identity.SignedIn.Value = true;
            var art = TrackArtFixture();
            _artwork.Loader.CollectionImages["https://i1.sndcdn.com/feed-playlist.jpg"] = ImageSource.FromBytes(ArtworkFixtureBitmap(184));
            foreach (var track in fixture.Tracks)
            {
                _artwork.Loader.LibraryCoverCache[track.Id] = performance ? await Task.Run(() => ArtworkLoader.PrepareImage(ArtworkFixtureBitmap(500), 500)) : ImageSource.FromBytes(ArtworkFixtureBitmap(184));
                if (track.WaveformUrl != null) _rows.WaveformRequests[track.WaveformUrl] = Task.FromResult<float[]?>(Enumerable.Range(0, 240).Select(i => (float)(.3 + .6 * Math.Abs(Math.Sin(i * .3)))).ToArray());
                if (track.TrackArtUrl != null) _artwork.Loader.TrackArtRequests[track.TrackArtUrl] = Task.FromResult<ImageSource?>(art);
            }
            _library.Catalog.ClearRecent(); _library.Catalog.Played(fixture.Tracks[1]);
            Window.WindowSize = WindowSize.Resizable(1440, 900, minWidth: 1000, minHeight: 680);
            await _account.ShowWorkspaceAsync();
            await _feed.OpenFeedAsync();
            await WaitForLikedLayoutAsync(() => _feed.State?.Entries.Length == 30 && _feed.FeedViews.Values.Any(view => view.Track?.Cover.ActualWidth > 100) && _shellControls.ShellPageScroll.IsReady);
            if (performance)
            {
                await MeasureScrollCaseAsync("feed-Waveform-art");
                await VerifyScrollRasterReuseAsync(_shellControls.ShellScroll, 0, SmoothScroll.Maximum(_shellControls.ShellScroll) - 1);
                Console.WriteLine("FEED_SCROLL_PERF_OK"); return;
            }
            if (_feed.FeedViews.Count > 15 || !_feed.FeedSidebar.IsVisible || !_feed.FeedViews.Values.Any(view => view.Entry.IsRepost) || _feed.FeedSidebarRows.Count != 1)
                throw new InvalidOperationException("Feed did not virtualize publications or show the responsive sidebar.");
            var recentSection = _feed.FeedSidebar.Children.OfType<StackPanel>().Last();
            var recentHeader = recentSection.Children.OfType<Button>().First();
            var recentRow = _feed.FeedSidebarRows.Single();
            if (Math.Abs(recentHeader.Bounds.X - recentRow.Cover.Bounds.X) > 1 || recentRow.Root.Bounds.X >= recentHeader.Bounds.X ||
                recentHeader.FindVisualChild<Image>() is not Image { Opacity: < .01 } || _feed.FeedFilters.Bounds.Y < ShellHeader.HeaderHeight)
                throw new InvalidOperationException("Feed history alignment/hover heading diverged from the shared section style");
            var first = _feed.FeedViews.Values.First(view => view.Track?.Track?.TrackArtUrl != null).Track!;
            TextBlock? counter = null;
            VisualTree.Visit(first.Root, element => { if (element is TextBlock { Text: "944" } text) counter = text; });
            await WaitForLikedLayoutAsync(() => counter is { IsVisible: true, ActualWidth: > 0 });
            await WaitForLoginFrameAsync(); CaptureUiPreview("feed-wide");
            if (Math.Abs(first.Cover.ActualWidth - TrackRowLayout.CoverSize) > 1 / Window.DpiScale ||
                Math.Abs(first.Root.ActualHeight - TrackRowLayout.Height) > 1 / Window.DpiScale || first.TrackArt.Source != art)
                throw new InvalidOperationException("Feed did not reuse the shared artwork/waveform geometry or custom track art.");
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) > 800);
            _shellControls.ShellScroll.SetScrollOffsets(0, 800);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellScroll.VerticalOffset > 799 && _shellControls.ShellPageScroll.IsReady && _feed.FeedViews.Values.Any(view => view.Entry.Item.Playlist != null && view.Preview.Count == 3));
            var playlistView = _feed.FeedViews.Values.First(view => view.Entry.Item.Playlist != null);
            if (playlistView.Preview.Any(row => row.Root.Height != 24) ||
                Math.Abs(playlistView.Covers[0].ActualHeight - TrackRowLayout.CoverSize) > 1 / Window.DpiScale)
                throw new InvalidOperationException("Playlist preview did not fit the shared 184px publication geometry.");
            await WaitForLoginFrameAsync();
            var pinnedTop = _shellControls.ShellScroll.Bounds.Y + ShellHeader.HeaderHeight + 16;
            try { await WaitForLikedLayoutAsync(() => Math.Abs(_feed.FeedSidebar.Bounds.Y - pinnedTop) <= 1); }
            catch (Exception error)
            {
                throw new InvalidOperationException($"Feed sidebar did not pin below the chrome: side={_feed.FeedSidebar.Bounds}, headerBottom={pinnedTop}, columns={_feed.FeedColumns.Bounds}, shell={_shellControls.ShellPageScroll.Bounds}, content={_shellControls.ContentFrame.Bounds}, inner={_pages.PageContentScroll()?.Bounds}, scroll={_shellControls.ShellScroll.VerticalOffset}/{SmoothScroll.Maximum(_shellControls.ShellScroll)}.", error);
            }
            CaptureUiPreview("feed-playlist");
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            _feed.SetFeedReposts(false);
            await WaitForLikedLayoutAsync(() => _feed.FeedViews.Count > 0 && _feed.FeedViews.Values.All(view => !view.Entry.IsRepost));
            if (_feed.VisibleFeedEntries.Length != 15) throw new InvalidOperationException("Repost filter removed originals or retained reposts.");
            await _feed.PlayFeedTrackAsync(fixture.Tracks[1]);
            if (_queue.State.Context?.Key != "feed:originals" || _queue.State.Snapshot.Source.Any(entry => entry.Track.Id % 2 == 0))
                throw new InvalidOperationException("Feed playback included filtered reposts.");
            await _queue.QueueLoader.EnsureAheadAsync(force: true);
            if (_queue.State.Context?.NextHref != null || _queue.State.Snapshot.Source.Count != 19 ||
                _queue.State.Snapshot.Source.Any(entry => entry.Track.Id % 2 == 0))
                throw new InvalidOperationException("Queue pagination lost the feed's repost filter.");
            _feed.SetFeedReposts(true);
            await _pages.LoadNextVisiblePageAsync();
            if (_feed.State!.Entries.Length != 40 || _feed.State.Cursor != null) throw new InvalidOperationException("Feed pagination lost order, duplicated events or retained the final cursor.");
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady);
            _shellControls.ShellScroll.SetScrollOffsets(0, 600);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellScroll.VerticalOffset > 500 && !_feed.FeedList.IsArrangeDirty);
            var saved = _shellControls.ShellScroll.VerticalOffset;
            await _navigation.PageCoordinator.LoadAsync(new(Page.Settings), _ => Task.CompletedTask);
            await _navigation.PageCoordinator.MoveAsync(-1);
            await WaitForLikedLayoutAsync(() => _pages.PageScroll.PendingOffset == null && Math.Abs(_shellControls.ShellScroll.VerticalOffset - saved) < 2);
            Window.WindowSize = WindowSize.Resizable(1000, 760, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => !_feed.FeedSidebar.IsVisible && _feed.FeedList.ActualWidth > 850 && _shellControls.ShellPageScroll.IsReady);
            _shellControls.ShellScroll.SetScrollOffsets(0, 0);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _shellControls.ShellScroll.VerticalOffset < .5 && _feed.FeedFilters.Bounds.Y > ShellHeader.HeaderHeight);
            await WaitForLoginFrameAsync(); CaptureUiPreview("feed-narrow");
            await VerifyFeedRecyclingAsync(fixture);
            // No new page can overwrite a route selected while a refresh is pending.
            fixture.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var retained = _feed.State;
            var refresh = _feed.OpenFeedAsync(true);
            await WaitForLikedLayoutAsync(() => _feed.FeedLoading);
            await _navigation.PageCoordinator.LoadAsync(new(Page.Settings), _ => Task.CompletedTask);
            fixture.Hold.SetResult(); await refresh;
            if (_navigation.CurrentPage.Value != Page.Settings || _feed.State != retained) throw new InvalidOperationException("A late feed response replaced a newer route.");
            fixture.Hold = null; await _feed.OpenFeedAsync();
            fixture.Fail = true;
            try { await _feed.OpenFeedAsync(true); throw new InvalidOperationException("Refresh error was not reported"); }
            catch (SoundCloudException) { }
            if (_feed.State != retained || !_feed.FeedNotice.IsVisible || !_feed.FeedRetry.IsVisible) throw new InvalidOperationException("Failed refresh discarded the previous feed or omitted retry.");
            fixture.Fail = false; await _feed.OpenFeedAsync(true);
            _feed.SetFeedReposts(false); _feed.State = _feed.State! with { Entries = _feed.State.Entries.Where(entry => entry.IsRepost).ToArray(), Cursor = null }; _feed.RenderFeed();
            if (!_feed.FeedEmpty.IsVisible) throw new InvalidOperationException("Filtered empty feed has no explanation.");
            var retainedRows = _feed.FeedPublicationPool.Values.Select(view => view.Track).OfType<LikedTrackRow>().ToArray();
            var retainedPreviews = _feed.FeedPublicationPool.Values.SelectMany(view => view.Preview).ToArray();
            _feed.DisposeFeed();
            var raster = typeof(TrackWaveform).GetField("raster", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            if (_feed.FeedViews.Count != 0 || _feed.FeedPublicationPool.Count != 0 || _feed.FeedPlaylistActions.Count != 0 ||
                retainedRows.Any(row => _rowState.LikedRows.ContainsKey(row.Root) || raster.GetValue(row.Waveform) != null) ||
                retainedPreviews.Any(_rowState.CompactTrackRows.Contains))
                throw new InvalidOperationException("Disposing the feed retained pooled controls/render resources.");
            Console.WriteLine("FEED_UI_OK: virtualized shared track/playlist publications, actor/repost/date, custom art, sidebar, responsive widths, filtering, pagination/dedup, history scroll and stale response isolation");
        }
        catch (Exception error) { VerificationFailure = error; Environment.ExitCode = 1; CaptureUiPreview("feed-failure"); Console.Error.WriteLine("FEED_UI_FAILED: " + error); }
        finally { Window.Close(); }
    }

    private sealed class FeedFixture : ISoundCloudBrowserTransport
    {
        private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        internal TaskCompletionSource? Hold;
        internal bool Fail;
        internal readonly Dictionary<long, Task<SoundCloudPlaylist>> Details = [];
        internal int DetailReads;
        internal SoundCloudTrack[] Tracks = Enumerable.Range(0, 40).Select(i => new SoundCloudTrack
        {
            Id = 64000 + i, Title = i % 2 == 0 ? "Всё ещё звучит — " + (i + 1) : "Где-то между ночью и утром", Duration = 174000,
            User = new() { Id = 100 + i % 4, Username = new[] { "whitek3d", "Cold Carti", "T-Fest", "kurokovvv" }[i % 4] },
            CreatedAt = DateTimeOffset.UtcNow.AddHours(-i - 1).ToString("O"), WaveformUrl = $"https://wave.sndcdn.com/feed-fixture-{i}.json",
            Visuals = i == 0 ? new(true, [new("https://i1.sndcdn.com/feed-fixture-art.jpg")]) : null,
            LikesCount = 944 + i, RepostsCount = 7, PlaybackCount = 13520, CommentCount = 31, PermalinkUrl = "https://soundcloud.com/artist/feed-" + i
        }).ToArray();
        public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken token = default)
        {
            if (uri.AbsolutePath.StartsWith("/playlists/") && long.TryParse(uri.AbsolutePath.Split('/')[^1], out var id) && Details.TryGetValue(id, out var detail))
            { DetailReads++; return JsonSerializer.SerializeToDocument(await detail, Json); }
            if (uri.AbsolutePath == "/stream")
            {
                if (Fail) throw new SoundCloudException("Не удалось обновить ленту");
                if (Hold != null) await Hold.Task;
                var next = uri.Query.Contains("cursor=next");
                return JsonSerializer.SerializeToDocument(new { collection = Tracks.Skip(next ? 29 : 0).Take(next ? 11 : 30).Select((track, i) => new
                { type = track.Id % 2 == 0 ? "track-repost" : track.Id == 64003 ? "playlist" : "track", created_at = track.CreatedAt,
                    user = track.Id % 2 == 0 ? new SoundCloudUser { Id = 99, Username = "ПОШЛАЯ МОЛЛИ" } : track.User,
                    origin = track.Id == 64003 ? (object)new SoundCloudPlaylist { Id = 900, Title = "Ночной маршрут", TrackCount = 3,
                        ArtworkUrl = "https://i1.sndcdn.com/feed-playlist.jpg", User = track.User, Tracks = Tracks.Take(3).ToArray() } : track }),
                    next_href = next ? null : "https://api-v2.soundcloud.com/stream?cursor=next" }, Json);
            }
            if (uri.AbsolutePath is "/me/playlist_likes/ids" or "/me/playlist_reposts/ids") return JsonDocument.Parse("[]");
            throw new InvalidOperationException("Unexpected feed fixture route: " + uri.AbsolutePath);
        }
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken token = default) => Task.CompletedTask;
    }
}
