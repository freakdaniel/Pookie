using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private static void VerifyDetailHeadingCentered(Button play, TextBlock title, FrameworkElement subtitle)
    {
        var textCenter = (title.Bounds.Y + subtitle.Bounds.Bottom) / 2;
        if (Math.Abs(textCenter - play.Bounds.Center.Y) > 1 || title.Bounds.Bottom > subtitle.Bounds.Y)
            throw new InvalidOperationException($"Detail heading is misaligned: title={title.Bounds}, subtitle={subtitle.Bounds}, play={play.Bounds}.");
    }

    private async Task VerifyTrackPageUiAsync()
    {
        var oldSession = _runtime.Api.Session; var oldTransport = _runtime.Api.BrowserTransport;
        var oldPlayer = _playbackState.AudioPlayer;
        try
        {
            _playbackState.AudioPlayer = new QueueVerificationPlayer();
            if (OperatingSystem.IsWindows() && !ProbeSetWindowPos(Window.Handle, -1, 0, 0, 0, 0, 0x53))
                throw new InvalidOperationException("Could not expose the native track fixture.");
            Window.WindowSize = WindowSize.Resizable(1160, 900, minWidth: 1000, minHeight: 680);
            var fixtures = _likesState.Tracks.Take(2).Select((track, index) => track with
            {
                Title = index == 0 ? "Дипинс — Этажи (speed up)" : "Следующий трек",
                User = new() { Id = 7, Username = "wqombo 🎧", FollowersCount = 4134, TrackCount = 69 },
                Duration = 119000, Description = "Здесь начинается история трека.\nОписание автора и детали релиза.",
                Genre = "Electronic", CreatedAt = "2022-07-10T12:00:00Z", PlaybackCount = 1140000, LikesCount = 12190, CommentCount = 273,
                RepostsCount = 28, License = "cc-by-nc-sa",
                ArtworkUrl = "https://i1.sndcdn.com/track-page-fixture-t500x500.jpg",
                Visuals = index == 0 ? new(true, [new("https://i1.sndcdn.com/track-art-fixture-original.jpg")]) : null,
                WaveformUrl = "https://wave.sndcdn.com/track-page-fixture.json",
                PermalinkUrl = "https://soundcloud.com/kar-tonw/dipins-etazhi-speed-up"
            }).ToArray();
            if (fixtures.Length != 2) throw new InvalidOperationException("Demo tracks unavailable.");
            var canvasProbe = Environment.GetEnvironmentVariable("POOKIE_TRACK_CANVAS_PROBE");
            if (canvasProbe is "fixture" or "network-dynasty")
            {
                fixtures[0] = fixtures[0] with { Sharing = "public" };
                fixtures[1] = fixtures[1] with
                {
                    Sharing = "public", Title = "ДИНАСТИЯ", Duration = 150558, FullDuration = 150511, Media = null,
                    PublisherMetadata = new() { Artist = "VILLIAN & madk1d", Isrc = canvasProbe == "fixture" ? "USRC12204584" : "QZMHL2662110" }
                };
            }
            var trackArt = TrackArtFixture();
            _artwork.Loader.TrackArtRequests[fixtures[0].TrackArtUrl!] = Task.FromResult<ImageSource?>(trackArt);
            await _runtime.ImageDiskCache.WriteAsync(fixtures[0].ArtworkUrl!, ArtworkFixtureBitmap(500), _runtime.Lifetime.Token);
            _rows.WaveformRequests[fixtures[0].WaveformUrl!] = Task.FromResult<float[]?>(Enumerable.Range(0, 300)
                .Select(i => (float)(.22 + .55 * Math.Abs(Math.Sin(i * .41)) * (.45 + .55 * Math.Abs(Math.Sin(i * .037))))).ToArray());
            var browser = new TrackPageFixtureBrowser(fixtures);
            _runtime.Api.Session = new("fixture", "fixture-token", "Test"); _runtime.Api.BrowserTransport = browser;
            _libraryView.State.Likes = new(fixtures, null); _likes.ShowLibraryTracks(); _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
            await WaitForLikedLayoutAsync(() => _rowState.LikedRows.Values.Any(row => row.Track?.Id == fixtures[0].Id && row.Title.ActualWidth > 100));
            await VerifyTrackArtRowAsync(_rowState.LikedRows.Values.First(row => row.Track?.Id == fixtures[0].Id), fixtures[0], trackArt);
            var originalPlayback = _playbackState.CurrentTrack?.Id; var originalGeneration = _playbackState.PlayGeneration;
            if (OperatingSystem.IsWindows())
            {
                var row = _rowState.LikedRows.Values.First(row => row.Track?.Id == fixtures[0].Id && row.Title.ActualWidth > 100);
                var point = new Point(row.Title.Bounds.X + 12, row.Title.Bounds.Y + row.Title.Bounds.Height / 2);
                SendLikedActionMouse(0x200, 0, point); SendLikedActionMouse(0x201, 1, point); SendLikedActionMouse(0x202, 0, point);
            }
            else await _track.Details.OpenAsync(fixtures[0]);
            await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Track && _track.Details.State is { CommentsLoading: false, RelatedLoading: false, SidebarLoading: false } &&
                !_navigation.NavigationHistory[_pages.NavigationIndex].Pending && _track.Details.Waveform.HasSamples && _track.Details.Cover.Source is ImageSource &&
                _track.Details.Waveform.ActualWidth > 100 && _track.Details.Comments.MarkerLayer.ActualHeight > 0 && !_track.Details.Scroll.IsArrangeDirty);
            VerifyDetailHeadingCentered(_track.Details.PlayButton, _track.Details.TitleLabel, _track.Details.MetadataLine);
            if (canvasProbe is "fixture" or "network-dynasty")
            { await VerifyTrackCanvasAsync(fixtures, trackArt, canvasProbe == "network-dynasty"); return; }
            if (Environment.GetEnvironmentVariable("POOKIE_SCROLL_PROBE") == "1")
            { await ProbeDetailScrollingAsync(); return; }
            if (Environment.GetEnvironmentVariable("POOKIE_TRACK_QUALITY_ONLY") == "1")
            { await VerifyTrackQualityUiAsync(browser); return; }
            if (Environment.GetEnvironmentVariable("POOKIE_COVER_PREVIEW_PROBE") == "1")
            { await VerifyArtworkPreviewUiAsync(); return; }
            if (trackDescriptionUiSmoke)
            { await VerifyDescriptionFocusScrollAsync(); return; }
            if (_artwork.HasTrackCoverImage)
            {
                var actualCover = _track.Details.Cover.Source;
                _track.Details.Cover.Source = Icons.Source(Icons.MissingTrackArtwork);
                RouteContextRightClick(SettingsCenter(_track.Details.Cover));
                await WaitForLoginFrameAsync();
                if (_artwork.CoverMenu.IsOpen) throw new InvalidOperationException("Placeholder artwork opened an image context menu.");
                _track.Details.Cover.Source = actualCover;
                RouteContextRightClick(SettingsCenter(_track.Details.Cover));
                await WaitForLikedLayoutAsync(() => _artwork.CoverMenu.Reveal > .999);
                if (_artwork.CoverMenu.Model.Items.OfType<MenuItem>().Count() != 4)
                    throw new InvalidOperationException("Artwork menu must expose viewing, copying, image-link copying and saving.");
                CaptureUiPreview("track-cover-menu", _artwork.CoverMenu.Card);
                _artwork.CoverMenu.Close();
                await WaitForLikedLayoutAsync(() => !_artwork.CoverMenu.IsVisible);
            }
            if (trackPlaybackUiSmoke)
            {
                if (Environment.GetEnvironmentVariable("POOKIE_TRACK_DURATION_ONLY") == "1")
                {
                    _playback.PollTimer.Stop();
                    var fixture = new BufferFixturePlayer(); _playbackState.AudioPlayer = fixture;
                    await VerifyTrackPreviewDurationAsync(_track.Details.State!.Track, fixture);
                    return;
                }
                VerifyCommentTextPixels(); await VerifyTrackPlaybackVisibilityAsync(); return;
            }
            if (waveformUiSmoke)
            {
                await VerifyWaveformRevealAsync(_track.Details.Waveform, "track");
                await _navigation.PageCoordinator.MoveAsync(-1);
                await WaitForLoginFrameAsync();
                await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _rowState.LikedRows.Values.Any(row => row.Track?.Id == fixtures[1].Id &&
                    _likes.LikedList.IsAncestorOf(row.Root) && row.Waveform.ActualWidth > 100 && row.Waveform.Bounds.IntersectsWith(_shellControls.ShellScroll.Bounds)));
                var row = _rowState.LikedRows.Values.First(row => row.Track?.Id == fixtures[1].Id && _likes.LikedList.IsAncestorOf(row.Root));
                await VerifyWaveformRevealAsync(row.Waveform, "list");
                var zoom = (TransformDecorator)row.Root.FindVisualChild<TransformDecorator>()!;
                var coverSize = row.Cover.Bounds.Size;
                MoveActionPointer(row.Cover.Bounds.Center);
                await WaitForLikedLayoutAsync(() => zoom.Transform.M11 > 1.03f);
                if (row.Cover.Bounds.Size != coverSize) throw new InvalidOperationException("Waveform cover hover changed the layout.");
                MoveActionPointer(new Point(2, 2));
                await WaitForLikedLayoutAsync(() => zoom.Transform.IsIdentity);
                var bound = row.Track!;
                _rowState.RevealedWaveforms.Remove(bound.Id);
                row.Waveform.SetSamples([]);
                await _rows.LoadLikedWaveformAsync(row, bound);
                await WaitForLoginFrameAsync();
                await WaitForLikedLayoutAsync(() => row.Waveform.RevealProgress == 1);
                row.Waveform.SetSamples([]);
                await _rows.LoadLikedWaveformAsync(row, bound);
                await WaitForLoginFrameAsync();
                if (!row.Waveform.HasSamples || row.Waveform.RevealProgress != 1)
                    throw new InvalidOperationException("A previously revealed list track lost its waveform or replayed its entrance after rebinding.");
                await VerifyWaveformMotionAsync(row);
                Console.WriteLine("WAVEFORM_UI_OK: track/list entrance, retained list reveal history, hover/play/progress/seek and recycling");
                return;
            }
            if (_playbackState.CurrentTrack?.Id != originalPlayback || _playbackState.PlayGeneration != originalGeneration)
                throw new InvalidOperationException("Opening a title started playback.");
            // Native hover needs the player at the bottom of the window to
            // be on screen even on a laptop with a scaled desktop.
            var viewport = VerificationWindowSize(1160, 900);
            if (OperatingSystem.IsWindows() && viewport.Height < 900)
            {
                Window.WindowSize = WindowSize.Resizable(1160, viewport.Height, minWidth: 1000, minHeight: 680);
                await WaitForLikedLayoutAsync(() => Window.ClientSize.Height <= Math.Max(680, viewport.Height) + 1);
            }
            await VerifyPlayerLinksAndWaveCommentsAsync(fixtures[0]);
            var seekPoint = new Point(_track.Details.Waveform.Bounds.X + 30, _track.Details.Waveform.Bounds.Y + 30);
            var seekHit = ((UIElement)Window.Content!).HitTest(seekPoint);
            if (seekHit != _track.Details.Waveform)
                throw new InvalidOperationException($"Comment avatars intercepted the waveform outside their buttons: hit={seekHit?.GetType().Name}, point={seekPoint}, waveform={_track.Details.Waveform.Bounds}, markers={_track.Details.Comments.MarkerLayer.Bounds}.");
            if (_track.Details.Comments.Markers.FirstOrDefault()?.Button is { } marker)
            {
                var hit = ((UIElement)Window.Content!).HitTest(new Point(marker.Bounds.X + 12, marker.Bounds.Y + 12));
                var belongs = false;
                VisualTree.Visit(marker, element => { if (ReferenceEquals(element, hit)) belongs = true; });
                if (!belongs) throw new InvalidOperationException("Cached comment avatars lost their input targets.");
            }
            if (_track.Details.State!.Comments.Comments.Length != 1 || _track.Details.RelatedRows.Count(row => row.Root.IsVisible) != 1 ||
                !_track.Details.TitleLabel.Text.Contains("Этажи") || !_track.Details.DescriptionText.Text.Contains("релиза"))
                throw new InvalidOperationException("Track metadata, comments or related tracks were not displayed.");
            if (_track.Details.State.Comments.Comments[0].Replies.Length != 1 || _track.Details.State.Sidebar?.Fans.Length != 1 ||
                _track.Details.Playlists.Children.Count != 4 || _track.Details.Albums.Children.Count != 1 || _track.Details.SidebarReposts.Text != "28" || _track.Details.RepostCount.Text != "28")
                throw new InvalidOperationException("Threaded replies or track sidebar information were not displayed.");
            var countedState = _track.Details.State;
            _track.Details.State = countedState with { Track = countedState.Track with { RepostsCount = 0 } };
            _social.RefreshRepostState();
            await WaitForLikedLayoutAsync(() => !_track.Details.RepostCount.IsVisible && Math.Abs(_track.Details.RepostButton.ActualWidth - 44) < 1 / Window.DpiScale);
            _track.Details.State = countedState; _social.RefreshRepostState();
            await WaitForLikedLayoutAsync(() => _track.Details.RepostCount.IsVisible && _track.Details.RepostCount.Text == "28" && _track.Details.RepostButton.ActualWidth > 44);
            await WaitForLikedLayoutAsync(() => _track.Details.DescriptionText.Bounds.Y > 350 && _track.Details.DescriptionText.Bounds.Y < 650 &&
                _track.Details.Comments.Title.ActualHeight > 0);
            await VerifyLongTrackHeroResizeAsync();
            await VerifyTrackPlayGlassEntranceAsync();
            await VerifyCardGlassSourceAsync(_track.Details.Glass!, _track.Details.Cover, _track.Details.Backdrop, _track.Details.PlayButton);
            await VerifyTrackArtHeroAsync(trackArt);
            await WaitForLoginFrameAsync(); CaptureUiPreview("track-page");
            if (_track.Details.TitleLabel.Bounds.Y >= _track.Details.Author.Bounds.Y || _track.Details.PlayButton.Bounds.X >= _track.Details.TitleLabel.Bounds.X ||
                _track.Details.LikeButton.Bounds.Bottom > _track.Details.Cover.Bounds.Bottom + 1 || _track.Details.LikeButton.Bounds.Y <= _track.Details.Waveform.Bounds.Y)
                throw new InvalidOperationException("Hero title, author, playback, waveform and actions do not follow the reference layout.");
            await VerifyTrackDescriptionAsync();
            Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            await VerifyCommentUserLinksAsync();
            await _track.Details.Comments.MoreRepliesAsync(fixtures[0], _track.Details.State.Comments.Comments[0]);
            if (_track.Details.State.Comments.Comments[0].Replies.Length != 2 || _track.Details.State.Comments.Comments[0].RepliesCursor != null)
                throw new InvalidOperationException("Replies did not append or deduplicate correctly.");
            Window.WindowSize = WindowSize.Resizable(1000, 900, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => _track.Details.Cover.ActualWidth is >= 270 and <= 282 && _track.Details.LikeButton.Bounds.Right <= _track.Details.Cover.Bounds.X);
            await WaitForLoginFrameAsync(); CaptureUiPreview("track-page-narrow");
            browser.DelayComments = true;
            var cancelledComments = _track.Details.Comments.MoreAsync();
            await _navigation.PageCoordinator.MoveAsync(-1); await _navigation.PageCoordinator.MoveAsync(1);
            browser.DelayedComments.SetResult(); await cancelledComments;
            if (_track.Details.State is not { CommentsLoading: false, Comments.NextHref: not null })
                throw new InvalidOperationException("Returning to a page kept a cancelled comments request in its loading state.");
            browser.DelayComments = false;
            await _track.Details.Comments.MoreAsync();
            if (_track.Details.State.Comments.Comments.Length != 2 || _track.Details.Comments.More.IsVisible)
                throw new InvalidOperationException("Comments pagination did not deduplicate entries or reach its end.");
            await _navigation.PageCoordinator.MoveAsync(-1);
            if (_navigation.CurrentPage.Value != Page.LibraryTracks || _libraryView.State.LikesMode.Value != TrackViewMode.Waveform || _likesState.Tracks.Count != 2)
                throw new InvalidOperationException("Back lost the likes view.");
            await _navigation.PageCoordinator.MoveAsync(1);
            if (_navigation.CurrentPage.Value != Page.Track || _track.Details.State?.Comments.Comments.Length != 2 || _track.Details.State.Sidebar?.Playlists.Length != 4)
                throw new InvalidOperationException("Forward lost loaded track comments.");
            await _track.Details.OpenAsync(fixtures[1]);
            browser.DelayTrack = fixtures[0].Id;
            var late = _track.Details.OpenAsync(fixtures[0]);
            await _track.Details.OpenAsync(fixtures[1]);
            browser.Delayed.SetResult(fixtures[0] with { Title = "Stale response" });
            await late;
            if (_track.Details.State?.Track.Id != fixtures[1].Id || _track.Details.TitleLabel.Text != fixtures[1].Title)
                throw new InvalidOperationException("A late metadata response replaced the new track page.");
            await WaitForLikedLayoutAsync(() => !_track.Details.Scroll.IsArrangeDirty && _track.Details.TrackTimelineInViewport());
            _queue.SetQueue(fixtures[1]);
            if (_queue.State.Current?.Track.Id != fixtures[1].Id || _queue.State.Context?.Kind != Pookie.App.Playback.PlaybackContextKind.Track)
                throw new InvalidOperationException("Track page playback copied the likes queue.");
            await _playback.PlayAsync(fixtures[1]);
            await _rows.SeekLikedTrackAsync(fixtures[1], .25);
            if (Math.Abs(_playerControls.Progress.Value - _playerControls.Progress.Maximum * .25) > .1 || _track.Details.PositionLabel.Text != TrackText.FormatTime(_playerControls.Progress.Value))
                throw new InvalidOperationException("Track page seek is not connected to the shared player.");
            await VerifyTrackPlaylistButtonAsync(FindTrackAction(_track.Details.Scroll, "Добавить в плейлист"), _track.Details.State!.Track);
            await VerifyTrackClipboardAsync(FindTrackAction(_track.Details.Scroll, "Поделиться"), _track.Details.State!.Track);
            _social.RepostedIds.Add(fixtures[1].Id); _social.RefreshRepostState();
            if (_track.Details.RepostButton.StyleName != TrackButtons.Reposted)
                throw new InvalidOperationException("Hero repost state was not selected.");
            _social.RepostedIds.Remove(fixtures[1].Id); _social.RefreshRepostState();
            await VerifyActionColorTransitionsAsync();
            await VerifyTrackSectionsUiAsync();
            _likes.ShowLibraryTracks(); _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
            await WaitForLikedLayoutAsync(() => _rowState.LikedRows.Values.Any(row => row.Track?.Id == fixtures[0].Id && row.Root.ActualHeight > 100));
            var copyRow = _rowState.LikedRows.Values.First(row => row.Track?.Id == fixtures[0].Id);
            var connectedActions = new List<MaterialTrackButton>();
            VisualTree.Visit(copyRow.Root, element => {
                if (element is MaterialTrackButton { IsConnected: true } button) connectedActions.Add(button);
            });
            var rowRepost = connectedActions[1];
            var rowCounter = ((Aprillz.MewUI.Controls.StackPanel)rowRepost.Content!).Children.OfType<Aprillz.MewUI.Controls.TextBlock>().Single();
            foreach (int? count in new int?[] { 0, null, 28 })
            {
                _rows.BindLibraryTrackRow(copyRow, fixtures[0] with { RepostsCount = count });
                await WaitForLikedLayoutAsync(() => count is > 0
                    ? rowCounter.IsVisible && rowCounter.Text == "28" && rowRepost.ActualWidth > TrackRowLayout.ActionSize
                    : !rowCounter.IsVisible && rowCounter.Text.Length == 0 && Math.Abs(rowRepost.ActualWidth - TrackRowLayout.ActionSize) < 1 / Window.DpiScale);
            }
            _rows.BindLibraryTrackRow(copyRow, fixtures[0] with { PermalinkUrl = null });
            await VerifyTrackPlaylistButtonAsync(FindTrackAction(copyRow.Root, "Добавить в плейлист"), fixtures[0]);
            await VerifyTrackClipboardAsync(FindTrackAction(copyRow.Root, "Поделиться"), fixtures[0]);
            Console.WriteLine("TRACK_PAGE_UI_OK: reference hero, responsive cover/sidebar, threaded comments/replies, shared seek, sidebar fans/playlists/albums, pagination, back/forward and stale response protection");
        }
        catch (Exception error)
        { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("TRACK_PAGE_UI_FAILED: " + error); }
        finally
        {
            if (OperatingSystem.IsWindows()) ProbeSetWindowPos(Window.Handle, -2, 0, 0, 0, 0, 0x13);
            _playbackState.AudioPlayer = oldPlayer; _runtime.Api.Session = oldSession; _runtime.Api.BrowserTransport = oldTransport; Window.Close();
        }
    }

    private async Task VerifyLongTrackHeroResizeAsync()
    {
        var title = _track.Details.TitleLabel.Text; var author = _track.Details.Author.Text; var meta = _track.Details.Meta.Text;
        var longTitle = "wtwice, plusix, lusgardd — Бай бай " + string.Concat(Enumerable.Repeat("очень длинное название трека ", 8));
        var longAuthor = string.Concat(Enumerable.Repeat("Исполнитель с длинным именем, ", 8));
        try
        {
            foreach (var width in new[] { 1600, 1320, 1160, 1000, 1120, 1400, 1000, 1160 }.Select(VerificationWindowWidth))
            {
                Window.WindowSize = WindowSize.Resizable(width, 900, minWidth: 1000, minHeight: 680);
                _track.Details.TitleLabel.Text = title; _track.Details.Author.Text = author; _track.Details.Meta.Text = meta;
                await WaitForLikedLayoutAsync(() => Math.Abs(Window.ClientSize.Width - width) < 1 &&
                    Window.Content is Aprillz.MewUI.Controls.FrameworkElement root && Math.Abs(root.ActualWidth - width) < 1 &&
                    Math.Abs(_shellControls.ContentFrame.ActualWidth - Math.Min(1440, width)) < 1 && _shellControls.ShellPageScroll.IsReady &&
                    !_track.Details.Scroll.IsMeasureDirty && !_track.Details.Scroll.IsArrangeDirty);
                await WaitForLoginFrameAsync();
                if (Math.Abs(_track.Details.Backdrop.Bounds.X - _shellControls.ContentFrame.Bounds.X - _shellControls.ContentFrame.Padding.Left) > 1 ||
                    Math.Abs(_track.Details.Backdrop.Bounds.Right - (_shellControls.ContentFrame.Bounds.Right - _shellControls.ContentFrame.Padding.Right)) > 1)
                    throw new InvalidOperationException($"The track page retained a scrollbar gutter at width {width}: card={_track.Details.Backdrop.Bounds}, frame={_shellControls.ContentFrame.Bounds}.");
                var titleY = _track.Details.TitleLabel.Bounds.Y; var authorY = _track.Details.Author.Bounds.Y;
                var waveY = _track.Details.Waveform.Bounds.Y; var waveHeight = _track.Details.Waveform.ActualHeight;
                var actionsY = _track.Details.Comments.Actions.Bounds.Y;
                foreach (var names in new[] { (longTitle, author, meta), (title, longAuthor, meta),
                    (longTitle, longAuthor, "· " + string.Concat(Enumerable.Repeat("Длинный жанр · ", 8)) + "3 месяца назад") })
                {
                    _track.Details.TitleLabel.Text = names.Item1; _track.Details.Author.Text = names.Item2; _track.Details.Meta.Text = names.Item3;
                    await WaitForLikedLayoutAsync(() => !_track.Details.Scroll.IsMeasureDirty && !_track.Details.Scroll.IsArrangeDirty);
                    await WaitForLoginFrameAsync();
                    var right = _track.Details.Cover.Bounds.X - 32;
                    if (Math.Abs(_track.Details.TitleLabel.Bounds.Y - titleY) > 1 || Math.Abs(_track.Details.Author.Bounds.Y - authorY) > 1 ||
                        Math.Abs(_track.Details.Waveform.Bounds.Y - waveY) > 1 || Math.Abs(_track.Details.Waveform.ActualHeight - waveHeight) > 1 ||
                        Math.Abs(_track.Details.Comments.Actions.Bounds.Y - actionsY) > 1 || _track.Details.Author.Bounds.Bottom > _track.Details.Waveform.Bounds.Y ||
                        _track.Details.TitleLabel.Bounds.Right > right + 1 || _track.Details.Author.Bounds.Right > right + 1 || _track.Details.Meta.Bounds.Right > right + 1)
                    {
                        CaptureUiPreview("track-page-long-title-failed");
                        throw new InvalidOperationException($"Long track names changed hero geometry at width {width}: title={_track.Details.TitleLabel.Bounds.Y - titleY:F1}, author={_track.Details.Author.Bounds.Y - authorY:F1}, wave={_track.Details.Waveform.Bounds.Y - waveY:F1}, titleBounds={_track.Details.TitleLabel.Bounds}, titleDesired={_track.Details.TitleLabel.DesiredSize}, heading={_track.Details.TitleLabel.Parent!.Bounds}, headingDesired={_track.Details.TitleLabel.Parent!.DesiredSize}, waveBounds={_track.Details.Waveform.Bounds}, cover={_track.Details.Cover.Bounds}, actions={_track.Details.Comments.Actions.Bounds}.");
                    }
                }
                if (width == 1000) CaptureUiPreview("track-page-long-title-narrow");
            }
            Console.WriteLine("TRACK_HERO_RESIZE_OK: short/long titles, artists and metadata retain vertical positions and fit the text column across repeated 1000–1600px resizes");
        }
        finally
        {
            _track.Details.TitleLabel.Text = title; _track.Details.Author.Text = author; _track.Details.Meta.Text = meta;
            Window.WindowSize = WindowSize.Resizable(1160, 900, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => !_track.Details.Scroll.IsMeasureDirty && !_track.Details.Scroll.IsArrangeDirty);
        }
    }

    private static Button FindTrackAction(FrameworkElement root, string hint)
    {
        var matches = new List<Button>();
        VisualTree.Visit(root, element =>
        {
            if (element is Button button && TooltipHints.TextFor(button) == hint) matches.Add(button);
        });
        return matches.Single();
    }

    private async Task VerifyTrackPlaylistButtonAsync(Button button, SoundCloudTrack track)
    {
        RouteWaveformClick(new(button.Bounds.X + button.ActualWidth / 2, button.Bounds.Y + button.ActualHeight / 2));
        await WaitForLikedLayoutAsync(() => _dialogs.PlaylistPickerOpen.Value && _dialogs.PlaylistPickerTarget?.Id == track.Id);
        _dialogs.ClosePlaylistPicker();
        await WaitForLikedLayoutAsync(() => !_dialogsView.PlaylistDialog.IsVisible);
        Console.WriteLine("TRACK_PLAYLIST_BUTTON_OK: real icon click opens the picker for the bound track");
    }

    private sealed class TrackPageFixtureBrowser(SoundCloudTrack[] fixtures) : ISoundCloudBrowserTransport
    {
        public long DelayTrack { get; set; }
        public bool DelayComments { get; set; }
        public TaskCompletionSource DelayedComments { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<SoundCloudTrack> Delayed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? DelayedQuality { get; set; }
        public bool FailQuality { get; set; }
        public async Task<JsonDocument> ReadTrackAsync(TrackReadRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Kind == "quality")
            {
                if (DelayedQuality != null) await DelayedQuality.Task.WaitAsync(cancellationToken);
                if (FailQuality) throw new SoundCloudException("Fixture quality unavailable", 503);
                return JsonDocument.Parse($$$"""{"data":{"tracks":[{"urn":"soundcloud:tracks:{{{request.TrackId}}}","mediaUpload":{"codec":"pcm_s24le","container":"wav","sampleRate":44100,"bitRate":2116800,"channels":2}}]}}""");
            }
            if (request.Kind == "sidebar") return JsonDocument.Parse("""
                {"data":{"topFans":{"hasArtistOptedOut":false,"allTime":{"fans":[{"fan":{"urn":"soundcloud:users:8","username":"Слушатель"},"totalPlays":210}]}},
                "playlists":[{"urn":"soundcloud:playlists:10","title":"Любимые треки","user":{"urn":"soundcloud:users:8","username":"Слушатель"}}, {"urn":"soundcloud:playlists:12","title":"Вторая подборка"}, {"urn":"soundcloud:playlists:13","title":"Третья подборка"}],
                "albums":[{"urn":"soundcloud:playlists:11","title":"Альбом","user":{"urn":"soundcloud:users:7","username":"wqombo"}}]}}
                """);
            if (request.Kind == "replies") return JsonDocument.Parse("""
                {"data":{"trackCommentReplies":{"total":2,"comments":[{"urn":"soundcloud:comments:10","body":"duplicate"},
                {"urn":"soundcloud:comments:11","body":"И мне нравится"}],"pageInfo":{"hasNextPage":false,"endCursor":null}}}}
                """);
            if (DelayComments && request.Cursor != null) await DelayedComments.Task;
            return JsonDocument.Parse(request.Cursor != null
                ? """{"data":{"trackComments":{"comments":[{"urn":"soundcloud:comments:1","body":"duplicate"},{"urn":"soundcloud:comments:2","body":"Ещё один комментарий"}],"pageInfo":{"endCursor":null}}}}"""
                : """
                {"data":{"trackComments":{"comments":[{"urn":"soundcloud:comments:1","body":"Этот момент особенно хорош 🎧","createdAt":"2026-09-09T12:00:00Z","trackTime":15000,
                "user":{"urn":"soundcloud:users:8","username":"Слушатель","avatarUrl":"https://i1.sndcdn.com/track-page-fixture-t500x500.jpg"},"replies":{"total":2,
                "comments":[{"urn":"soundcloud:comments:10","body":"Согласен, отличный трек","createdAt":"2026-09-15T12:00:00Z","trackTime":15000,"user":{"urn":"soundcloud:users:9","username":"Другой слушатель"}}],
                "pageInfo":{"hasNextPage":true,"endCursor":"reply-next"}}}],"pageInfo":{"endCursor":"next"}}}}
                """);
        }
        public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            var id = long.Parse(uri.AbsolutePath.Split('/')[2]);
            if (uri.AbsolutePath.StartsWith("/playlists/")) return JsonDocument.Parse($$$"""{"id":{{{id}}},"kind":"playlist","title":"Подборка","artwork_url":"https://i1.sndcdn.com/track-page-fixture-t500x500.jpg","is_album":{{{(id == 11 ? "true" : "false")}}}}""");
            if (uri.AbsolutePath.EndsWith("/comments"))
            {
                if (DelayComments && uri.Query.Contains("cursor=")) await DelayedComments.Task;
                return JsonDocument.Parse(uri.Query.Contains("cursor=")
                    ? """{"collection":[{"id":1,"body":"duplicate"},{"id":2,"body":"Ещё один комментарий"}],"next_href":null}"""
                    : $$$"""{"collection":[{"id":1,"body":"Этот момент особенно хорош 🎧","created_at":"2026-10-09T12:00:00Z","timestamp":15000,"user":{"id":8,"username":"Слушатель"}}],"next_href":"https://api-v2.soundcloud.com/tracks/{{{id}}}/comments?cursor=next"}""");
            }
            if (uri.AbsolutePath.EndsWith("/related"))
            {
                var related = JsonSerializer.Serialize(fixtures.Single(track => track.Id != id), SoundCloudJson.Default.SoundCloudTrack);
                return JsonDocument.Parse("{\"collection\":[" + related + "],\"next_href\":null}");
            }
            if (uri.AbsolutePath.EndsWith("/playlists_without_albums") && uri.Query.Contains("limit=4"))
                return JsonDocument.Parse(JsonSerializer.Serialize(new {
                    collection = Enumerable.Range(20, 4).Select(index => new {
                        id = index, kind = "playlist", title = "Подборка " + index,
                        artwork_url = "https://i1.sndcdn.com/track-page-fixture-t500x500.jpg", track_count = index,
                        user = new { id = 7, username = "Исполнитель" }
                    }), next_href = $"https://api-v2.soundcloud.com/tracks/{id}/playlists_without_albums?cursor=next"
                }));
            if (uri.AbsolutePath.EndsWith("/playlists_without_albums")) return JsonDocument.Parse(uri.Query.Contains("cursor=next")
                ? """{"collection":[{"id":13,"kind":"playlist","title":"Третья подборка"},{"id":14,"kind":"playlist","title":"Четвёртая подборка"}],"next_href":null}"""
                : $$$"""{"collection":[{"id":10,"kind":"playlist","title":"Любимые треки"},{"id":12,"kind":"playlist","title":"Вторая подборка"},{"id":13,"kind":"playlist","title":"Третья подборка"}],"next_href":"https://api-v2.soundcloud.com/tracks/{{{id}}}/playlists_without_albums?cursor=next"}""");
            if (uri.AbsolutePath.EndsWith("/reposters")) return JsonDocument.Parse("""{"collection":[{"id":8,"kind":"user","username":"Репостер","followers_count":5}],"next_href":null}""");
            if (uri.AbsolutePath.EndsWith("/albums")) return JsonDocument.Parse("""{"collection":[{"id":11,"kind":"playlist","is_album":true,"title":"Альбом"}],"next_href":null}""");
            var track = id == DelayTrack ? await Delayed.Task : fixtures.Single(track => track.Id == id);
            return JsonDocument.Parse(JsonSerializer.Serialize(track, SoundCloudJson.Default.SoundCloudTrack));
        }
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
