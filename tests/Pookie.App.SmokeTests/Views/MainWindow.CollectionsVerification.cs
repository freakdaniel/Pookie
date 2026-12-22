using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyCollectionsUiAsync()
    {
        try
        {
            if (webPlaylistEditingOnly) { await VerifyWebPlaylistEditingUiAsync(); return; }
            Window.WindowSize = WindowSize.Resizable(1160, 900, minWidth: 1000, minHeight: 680);
            var transport = new CollectionFixtureTransport();
            _runtime.Api.Session = new("fixture", "fixture-token", "Test"); _runtime.Api.BrowserTransport = transport;
            _identity.User = new() { Id = 42, Username = "Collection fixture" }; _identity.SignedIn.Value = true;
            _libraryView.State.Likes = new(transport.Playlist.Tracks, null); _social.LikedIdsReady = true;
            await _account.ShowWorkspaceAsync();
            await _runtime.ImageDiskCache.WriteAsync(transport.Playlist.ArtworkUrl!, ArtworkFixtureBitmap(500), _runtime.Lifetime.Token);
            var item = LibraryData.FromPlaylist(transport.Playlist with { Tracks = [], TrackCount = 0, Title = "Old title" });
            if (Environment.GetEnvironmentVariable("POOKIE_OVERLAY_FRAME_BUDGET") == "1")
            {
                await VerifyOverlayFrameBudgetAsync(item, transport.Playlist.Tracks[0]);
                return;
            }
            if (shareUiSmoke || playlistDialogUiSmoke)
            {
                await _library.OpenLibraryItemAsync(item);
                await WaitForLikedLayoutAsync(() => _collection.CollectionFilter.ActualWidth > 0);
                // Present the collection fixture before measuring Share's first
                // opening, rather than counting that page's initial raster work.
                await WaitForLoginFrameAsync(); await WaitForLoginFrameAsync();
                await Task.Delay(300, _runtime.Lifetime.Token);
                if (playlistDialogUiSmoke)
                {
                    await VerifyPlaylistMatteAsync(transport.Playlist.Tracks[0], transport);
                    await VerifyPlaylistDialogAsync(transport.Playlist.Tracks[0], transport);
                    return;
                }
                if (Environment.GetEnvironmentVariable("POOKIE_PRIVATE_SHARE_ONLY") == "1")
                { await VerifyPrivateShareAsync(LibraryData.FromPlaylist(transport.Playlist)); return; }
                if (Environment.GetEnvironmentVariable("POOKIE_WIDGET_REAL_ONLY") == "1") { await VerifyShareWidgetNativeAsync(transport.Playlist.Tracks[0]); return; }
                if (Environment.GetEnvironmentVariable("POOKIE_SHARE_FUNCTIONAL_ONLY") == "1")
                    PrepareShareWidgetFixture();
                else await VerifyShareGlassAsync(transport.Playlist.Tracks[0]);
                await VerifySharePanelAsync(transport.Playlist.Tracks[0], LibraryData.FromPlaylist(transport.Playlist));
                await VerifyPrivateShareAsync(LibraryData.FromPlaylist(transport.Playlist));
                return;
            }
            if (Environment.GetEnvironmentVariable("POOKIE_COMPACT_INTERACTION_PROBE") == "1")
            {
                await _library.OpenLibraryItemAsync(item);
                Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive &&
                    _rowState.CompactTrackRows.Any(row => row.CollectionRow && row.Track?.Id == 9000 && row.Root.ActualWidth > 200));
                var row = _rowState.CompactTrackRows.First(row => row.CollectionRow && row.Track?.Id == 9000 && row.Root.FindVisualRoot() == Window);
                await VerifyCompactTrackPresentationAsync(row, transport);
                return;
            }
            await VerifyOverviewCardHoverAsync(item);
            await VerifyCollectionCardPlaybackAsync(item);
            await _library.OpenLibraryItemAsync(item);
            await WaitForLikedLayoutAsync(() => _collection.CollectionCover.ActualWidth > 150 && _collection.CollectionTrackList.ActualHeight > 100 &&
                _rowState.CompactTrackRows.Any(row => row.CollectionRow && row.Track?.Id == 9000 && row.Root.ActualWidth > 200));
            if (!_libraryView.State.PlaylistVisible.Value || _collection.CollectionTitle.Text != transport.Playlist.Title || _libraryView.State.Title.Value != transport.Playlist.Title || _library.CollectionGrid.IsVisible && _library.CollectionGrid.ItemsSource.Count > 0 ||
                _libraryView.State.Collection?.Items.Length != 12 || _collection.CollectionCount.Text != "12" || _collection.CollectionDuration.Text != "24:00" || _collection.CollectionMeta.Text != "· " + TrackText.DetailAge(transport.Playlist.CreatedAt))
                throw new InvalidOperationException("Playlist did not hydrate its own metadata or show the track list.");
            await _social.LoadCollectionActionsAsync();
            if (_social.CollectionLike.StyleName != TrackButtons.Selected || _social.CollectionRepost.StyleName != TrackButtons.Glass)
                throw new InvalidOperationException("Saved playlist action states were not restored.");
            var unlike = _social.ToggleCollectionActionAsync(false);
            if (_social.CollectionLike.IsEnabled || !_social.CollectionRepost.IsEnabled || _social.CollectionLike.Opacity != 1)
                throw new InvalidOperationException("Playlist like pending disabled other actions or flashed.");
            await _social.ToggleCollectionActionAsync(false);
            if (transport.PlaylistLikeWrites != 1) throw new InvalidOperationException("Duplicate playlist like was sent.");
            transport.PlaylistLikeCompletion.SetResult(); await unlike;
            if (_social.LikedPlaylistIds.Contains(11) || !_social.CollectionLike.IsEnabled) throw new InvalidOperationException("Playlist unlike did not update.");
            await _social.ToggleCollectionActionAsync(true);
            if (!_social.RepostedPlaylistIds.Contains(11) || !transport.LastPlaylistReposted) throw new InvalidOperationException("Playlist repost did not update.");
            _collection.CollectionFilter.Text = "Трек 10"; await WaitForLikedLayoutAsync(() => !_collection.CollectionFilterDebounce.Pending);
            if (_lists.PageItems[_collection.CollectionTrackList].DataCount != 1 || _libraryView.State.Collection?.Items.Length != 12)
                throw new InvalidOperationException("Playlist filter changed source tracks.");
            _queue.SetQueue(_libraryView.State.Collection!.Items[9].Track!, 9);
            if (_queue.State.Snapshot.Source.Count != 1 || _queue.State.Current?.Track.Id != 9009 || _queue.State.Current.SourceIndex != 9)
                throw new InvalidOperationException("Filtered playlist playback did not keep the displayed result and its original occurrence.");
            _collection.CollectionFilter.Text = ""; await WaitForLikedLayoutAsync(() => !_collection.CollectionFilterDebounce.Pending);
            await _social.LoadFollowingAsync();
            var follow = _social.ArtistFollowButtons.Single(entry => entry.User()?.Id == 7 && entry.Button.FindVisualRoot() == Window).Button;
            if (follow.StyleName != TrackButtons.Confirmed || !follow.IsEnabled)
                throw new InvalidOperationException("Existing subscription did not appear selected.");
            var remove = _social.ToggleArtistFollowAsync(transport.Playlist.User!);
            if (follow.IsEnabled || follow.Opacity != 1 || transport.LastFollowing)
                throw new InvalidOperationException("Pending subscription flashed or sent the wrong action.");
            await _social.ToggleArtistFollowAsync(transport.Playlist.User!);
            if (transport.FollowWrites != 1) throw new InvalidOperationException("Duplicate subscription was sent.");
            transport.FollowCompletion.SetResult(); await remove;
            if (_social.FollowingIds.Contains(7) || !follow.IsEnabled || follow.StyleName != TrackButtons.Glass)
                throw new InvalidOperationException("Unfollow did not update the button.");
            transport.FollowCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var add = _social.ToggleArtistFollowAsync(transport.Playlist.User!); transport.FollowCompletion.SetResult(); await add;
            if (!_social.FollowingIds.Contains(7) || !transport.LastFollowing) throw new InvalidOperationException("Follow did not update the account state.");
            Window.WindowSize = WindowSize.Resizable(1000, 900, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => _collection.CollectionCover.ActualWidth is >= 224 and <= 280 && _collection.CollectionTitle.Bounds.Right < _collection.CollectionCover.Bounds.X);
            if (Math.Abs(_collection.CollectionPlay.ActualWidth - 64) >= 1 / Window.DpiScale || _collection.CollectionPlay.Bounds.Right >= _collection.CollectionTitle.Bounds.X ||
                Math.Abs(_social.CollectionLike.Bounds.X - _collection.CollectionPlay.Bounds.X) > 1 || _collection.CollectionShare.Bounds.Y <= _collection.CollectionTitle.Bounds.Bottom ||
                Math.Abs(_collection.CollectionAuthorLabel.Bounds.Y - _collection.CollectionMeta.Bounds.Y) > 2 || _collection.CollectionAuthorLabel.Bounds.X < _collection.CollectionTitle.Bounds.X ||
                Math.Abs(follow.Bounds.Y - _social.CollectionLike.Bounds.Y) > 1 || follow.Bounds.X <= _collection.CollectionShare.Bounds.X ||
                Math.Abs(_collection.CollectionCover.ActualWidth - _collection.CollectionCover.ActualHeight) > 1 ||
                _collection.CollectionCover.ActualHeight > 280 + 1 / Window.DpiScale)
                throw new InvalidOperationException("Playlist hero did not match the track hero's title, play button, bottom actions and right-hand square cover layout.");
            VerifyCollectionArtworkLayout();
            await WaitForLikedLayoutAsync(() => !_library.CollectionLoadingView.Skeleton.IsVisible && _collection.CollectionBackdrop.Source != null && _collection.CollectionBackdrop.Opacity == 1);
            await VerifyCardGlassSourceAsync(_artwork.CollectionGlass!, _collection.CollectionCover, _collection.CollectionBackdrop, _collection.CollectionPlay);
            var resting = _collection.CollectionAuthorLabel.Foreground;
            MoveActionPointer(SettingsCenter(_collection.CollectionAuthorLabel));
            await WaitForLikedLayoutAsync(() => _collection.CollectionAuthorLabel.Foreground == resting.Lerp(Color.White, .4));
            MoveActionPointer(new(2, 2));
            await WaitForLikedLayoutAsync(() => _collection.CollectionAuthorLabel.Foreground == resting);
            RouteWaveformClick(_collection.CollectionMore.Bounds.Center);
            var collectionMenu = PopupAppearance.MenuFor(_collection.CollectionMore);
            await WaitForLikedLayoutAsync(() => collectionMenu.IsOpen && collectionMenu.Reveal == 1);
            VerifyContextMenuIcons(collectionMenu);
            if (!collectionMenu.Buttons.Select(button => button.Command?.Id).SequenceEqual(["pookie.collection.queue", "pookie.collection.open"]))
                throw new InvalidOperationException("Another listener's playlist rendered unavailable menu actions.");
            await VerifyMoreClosesMenuAsync(_collection.CollectionMore, collectionMenu);
            await WaitForLoginFrameAsync(); CaptureUiPreview("playlist-page-narrow");
            Window.WindowSize = WindowSize.Resizable(1400, 900, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => Math.Abs(_collection.CollectionCover.ActualWidth - 280) < 1 / Window.DpiScale && _collection.CollectionTitle.Bounds.Right < _collection.CollectionCover.Bounds.X);
            await WaitForLoginFrameAsync(); CaptureUiPreview("playlist-page-wide");
            if (Math.Abs(_social.CollectionRepost.Bounds.X - _social.CollectionLike.Bounds.Right - 2) > 1 ||
                _social.CollectionLike is not MaterialTrackButton { IsConnected: true } || _social.CollectionRepost is not MaterialTrackButton { IsConnected: true } ||
                ((MaterialTrackButton)_social.CollectionLike).ConnectedCorners.TopRight != 8 ||
                ((MaterialTrackButton)_social.CollectionRepost).ConnectedCorners.TopLeft != 22 ||
                _social.CollectionRepost.Background != TrackButtons.RepostedSurface || follow.Background != TrackButtons.ConfirmedSurface)
                throw new InvalidOperationException("Connected playlist actions lost their gap, selected shape or colours.");
            TrackButtons.SetConfirmed(follow, false, TrackButtons.Glass);
            await WaitForLikedLayoutAsync(() => follow.Background == TrackButtons.GlassSurface);
            if (follow.Background != _collection.CollectionShare.Background) throw new InvalidOperationException("Playlist follow background differs from other inactive actions.");
            _social.RefreshFollowingButtons();
            var compact = _rowState.CompactTrackRows.First(row => row.CollectionRow && row.Track?.Id == 9000 && row.Root.FindVisualRoot() == Window);
            if (Math.Abs(compact.Cover.Bounds.X - compact.Root.Bounds.X - 8) > 1 || Math.Abs(compact.Root.ActualHeight - 64) >= 1 / Window.DpiScale || Math.Abs(compact.Cover.ActualWidth - 44) >= 1 / Window.DpiScale ||
                compact.Duration.Bounds.Right >= compact.Root.Bounds.Right ||
                _rowState.LikedRows.Values.Any(row => row.Root.FindVisualRoot() == Window && row.Track?.Id == 9000))
                throw new InvalidOperationException("Playlist rows did not use compact unnumbered tracks and trailing actions.");
            await VerifyCompactTrackPresentationAsync(compact, transport);
            await VerifyCompactArtworkBudgetAsync();
            MoveActionPointer(new(compact.Cover.Bounds.X + 4, compact.Cover.Bounds.Y + 4));
            await WaitForLikedLayoutAsync(() => compact.Actions.Strength > .999);
            if (compact.More == null) throw new InvalidOperationException("Hovered playlist row did not realize its action menu.");
            RouteWaveformClick(new(compact.More.Bounds.X + compact.More.ActualWidth / 2, compact.More.Bounds.Y + compact.More.ActualHeight / 2));
            if (PopupAppearance.MenuFor(compact.Root).PlacementTarget != compact.More) throw new InvalidOperationException("Playlist row menu did not open from its button.");
            RouteWaveformClick(new(_collection.CollectionMeta.Bounds.X + 4, _collection.CollectionMeta.Bounds.Y + 4));
            var savedDescription = _collection.CollectionDescription.Text;
            _collection.CollectionDescription.Text = string.Join("\n", Enumerable.Repeat("Подробное описание подборки.", 35));
            _libraryView.State.DescriptionExpanded = true; _collection.RefreshCollectionDescription();
            await WaitForLoginFrameAsync();
            if (_collection.CollectionTrackList.ActualHeight < 100 || !_collection.CollectionDescriptionToggle.IsVisible)
                throw new InvalidOperationException($"Expanded playlist description left {_collection.CollectionTrackList.ActualHeight} for tracks; collapse visible={_collection.CollectionDescriptionToggle.IsVisible}, description={_collection.CollectionDescriptionScroll.Bounds}, max={_collection.CollectionDescriptionScroll.MaxHeight}, tools={_collection.CollectionTools.Bounds}.");
            _collection.CollectionDescription.Text = savedDescription; _libraryView.State.DescriptionExpanded = false; _collection.RefreshCollectionDescription();
            _collection.CollectionFilter.Text = "нет совпадений"; await WaitForLikedLayoutAsync(() => !_collection.CollectionFilterDebounce.Pending);
            if (!_collection.CollectionEmpty.IsVisible || _lists.PageItems[_collection.CollectionTrackList].DataCount != 0) throw new InvalidOperationException("Missing filter results have no empty state.");
            await WaitForLoginFrameAsync();
            if (_collection.CollectionTrackList.IsVisible) throw new InvalidOperationException("Empty playlist filter still paints retained track rows.");
            CaptureUiPreview("playlist-filter-empty");
            // A lone result is the reported trigger: move it between window
            // sizes, then filter it out and restore it repeatedly.
            for (var attempt = 0; attempt < 3; attempt++)
            {
                _collection.CollectionFilter.Text = "Трек 10"; await WaitForLikedLayoutAsync(() => !_collection.CollectionFilterDebounce.Pending);
                await WaitForLikedLayoutAsync(() => _collection.CollectionTrackList.IsVisible && !_collection.CollectionEmpty.IsVisible &&
                    _rowState.CompactTrackRows.Any(row => row.CollectionRow && row.Track?.Id == 9009 && row.Root.ActualWidth > 200));
                Window.WindowSize = WindowSize.Resizable(attempt % 2 == 0 ? 1000 : 1400, 900, minWidth: 1000, minHeight: 680);
                await WaitForLoginFrameAsync();
                var filteredRow = _rowState.CompactTrackRows.First(row => row.CollectionRow && row.Track?.Id == 9009 && row.Root.FindVisualRoot() == Window);
                if (Math.Abs(filteredRow.Cover.Bounds.X - _collection.CollectionEmpty.Bounds.X) > 1)
                    throw new InvalidOperationException("Restored playlist result is offset from the empty-state alignment.");
                var previousListBounds = _collection.CollectionTrackList.Bounds;
                _collection.CollectionFilter.Text = "Трек 100-"; await WaitForLikedLayoutAsync(() => !_collection.CollectionFilterDebounce.Pending);
                await WaitForLoginFrameAsync();
                if (_collection.CollectionTrackList.IsVisible || !_collection.CollectionEmpty.IsVisible || _lists.PageItems[_collection.CollectionTrackList].DataCount != 0)
                    throw new InvalidOperationException("A removed lone playlist result overlaps the empty state.");
                VerifyEmptyCollectionPaint(previousListBounds);
            }
            _collection.CollectionFilter.Text = ""; await WaitForLikedLayoutAsync(() => !_collection.CollectionFilterDebounce.Pending);
            await WaitForLikedLayoutAsync(() => _collection.CollectionTrackList.IsVisible && !_collection.CollectionEmpty.IsVisible && _lists.PageItems[_collection.CollectionTrackList].DataCount == 12);
            var first = _libraryView.State.Collection!.Items[0].Track!;
            _queue.SetQueue(first);
            if (_queue.State.Context?.Key != item.Key || _queue.State.Context.Kind != Pookie.App.Playback.PlaybackContextKind.Playlist || _queue.State.Snapshot.Source.Count != 12)
                throw new InvalidOperationException("Playlist playback copied another page's queue.");
            _collection.CollectionFilter.Text = "Трек"; await WaitForLikedLayoutAsync(() => !_collection.CollectionFilterDebounce.Pending);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady);
            var viewer = _collection.CollectionScroll!; viewer.SetScrollOffsets(0, 220);
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady);
            // The shell owns the scrollbar. Collapsing the hero can change the
            // inner list's viewport/offset again after that first frame.
            var offset = _shellControls.ShellScroll.VerticalOffset;
            if (offset <= 0) throw new InvalidOperationException("The collection navigation fixture did not scroll.");
            _collection.CollectionFilter.Text = "Трек "; // Leave before the new debounce commits.
            _likes.ShowLibraryTracks(); await _navigation.PageCoordinator.MoveAsync(-1);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && Math.Abs(_shellControls.ShellScroll.VerticalOffset - offset) < 1);
            if (!_libraryView.State.PlaylistVisible.Value || _collection.CollectionTitle.Text != transport.Playlist.Title || _collection.CollectionFilter.Text != "Трек " || _collection.CollectionFilterDebounce.Pending)
                throw new InvalidOperationException("Back navigation lost playlist presentation.");
            await VerifyPlaylistDialogAsync(first, transport);
            await VerifySharePanelAsync(first, LibraryData.FromPlaylist(transport.Playlist));
            transport.ExistingPickerTrack = first.Id;
            await _dialogs.OpenPlaylistPickerAsync(first);
            await WaitForLikedLayoutAsync(() => _dialogs.PlaylistChoices.Children.Count == 2 && !_dialogs.PlaylistPickerLoading.Skeleton.IsVisible);
            var presentChoice = (Button)_dialogs.PlaylistChoices.Children[1];
            if (presentChoice.IsEnabled || presentChoice.StyleName != TrackButtons.Text || !((Button)_dialogs.PlaylistChoices.Children[0]).IsEnabled)
                throw new InvalidOperationException("Existing playlist membership was not applied before showing the picker.");
            RouteWaveformClick(SettingsCenter(presentChoice));
            if (transport.PlaylistWrites != 0) throw new InvalidOperationException("An already-present track could be added again from the picker.");
            CaptureUiPreview("playlist-picker-existing");
            transport.ExistingPickerTrack = null;
            await _dialogs.OpenPlaylistPickerAsync(first);
            await WaitForLikedLayoutAsync(() => _dialogs.PlaylistChoices.Children.Count == 2 && _dialogs.PlaylistChoices.ActualWidth > 100 &&
                !_dialogsView.PlaylistDialog.Running && !_dialogs.PlaylistDialogContent.Resizing && !_dialogs.PlaylistPickerLoading.Skeleton.IsVisible);
            var button = (Button)_dialogs.PlaylistChoices.Children[0];
            RouteWaveformClick(new(button.Bounds.X + button.ActualWidth / 2, button.Bounds.Y + button.ActualHeight / 2));
            await WaitForLikedLayoutAsync(() => transport.PlaylistWrites == 1);
            if (button.IsEnabled || !((Button)_dialogs.PlaylistChoices.Children[1]).IsEnabled || button.Opacity != 1)
                throw new InvalidOperationException("Playlist pending state disabled unrelated choices or flashed.");
            transport.PlaylistCompletion.SetResult();
            await WaitForLikedLayoutAsync(() => _dialogs.PendingPlaylistAdds.Count == 0);
            if (button.IsEnabled || button.StyleName != TrackButtons.Text) throw new InvalidOperationException("Completed playlist choice did not stay neutral and disabled.");
            VisualTree.Visit(button, element =>
            { if (element is TextBlock { Text: "Добавлено" }) throw new InvalidOperationException("Completed playlist choice retained its added label."); });
            await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistPickerLoading.Skeleton.IsVisible);
            await WaitForLoginFrameAsync(); CaptureUiPreview("playlist-picker");
            transport.PlaylistFails = true;
            var failedChoice = (Button)_dialogs.PlaylistChoices.Children[1];
            RouteWaveformClick(SettingsCenter(failedChoice));
            await WaitForLikedLayoutAsync(() => transport.PlaylistWrites == 2 && _dialogs.PendingPlaylistAdds.Count == 0);
            if (_dialogs.PlaylistPickerMessage.IsVisible || !failedChoice.IsEnabled || _navigation.Status.Value.Contains("Ресурс"))
                throw new InvalidOperationException("Failed playlist addition inserted a technical error row or left the choice locked.");
            transport.PlaylistFails = false;
            _dialogs.ClosePlaylistPicker();
            transport.PlaylistLikeCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var lateLike = _social.ToggleCollectionActionAsync(false);
            transport.FollowCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var late = _social.ToggleArtistFollowAsync(transport.Playlist.User!);
            _runtime.Api.Session = new("other", "fixture-token", "Other"); _social.ResetFollowing(); _social.ResetCollectionActions();
            transport.PlaylistLikeCompletion.SetResult(); await lateLike;
            if (_social.LikedPlaylistIds.Count != 0 || _social.CollectionLike.IsEnabled) throw new InvalidOperationException("Old account playlist reply changed the new account.");
            transport.FollowCompletion.SetResult(); await late;
            if (_social.FollowingIds.Count != 0) throw new InvalidOperationException("Old account subscription reply changed the new account.");
            await VerifyWebPlaylistEditingUiAsync();
            Console.WriteLine("COLLECTIONS_UI_OK: compact unnumbered playlist, row menu, filter/full queue, expandable description, responsive hero, history filter/scroll, playlist likes/reposts, following/picker and stale account replies");
        }
        catch (Exception error)
        { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("COLLECTIONS_UI_FAILED: " + error); }
        finally { Window.Close(); }
    }

    private async Task VerifyCollectionCardPlaybackAsync(LibraryItem item)
    {
        _library.Catalog.Store("collections", new([item], null));
        await _library.ShowLibrarySectionAsync(Page.LibraryPlaylists);
        await WaitForLikedLayoutAsync(() => _libraryView.CollectionCards.Any(pair => pair.Value.Item.Key == item.Key && pair.Key.ActualWidth > 100 && _library.CollectionGrid.IsAncestorOf(pair.Key)));
        var root = _libraryView.CollectionCards.First(pair => pair.Value.Item.Key == item.Key && _library.CollectionGrid.IsAncestorOf(pair.Key)).Key;
        var card = _library.CollectionCard(root);
        MoveActionPointer(new Point(2, 2));
        await WaitForLikedLayoutAsync(() => card.Playback.Opacity < .001);
        MoveActionPointer(new Point(card.Frame.Bounds.X + 10, card.Frame.Bounds.Y + 10));
        await WaitForLikedLayoutAsync(() => card.Playback.Opacity > .999 && Math.Abs(card.Playback.PlaybackButton!.ActualWidth - 46) < 1 / Window.DpiScale);
        CaptureUiPreview("playlist-card-hover");
        var originalPlayer = _playbackState.AudioPlayer;
        try
        {
            // Verify the real button's routing and full queue without requesting audio.
            _playbackState.AudioPlayer = null;
            var generation = _navigation.NavigationGeneration;
            var play = card.Playback.PlaybackButton!;
            MoveActionPointer(new Point(play.Bounds.X + play.ActualWidth / 2, play.Bounds.Y + play.ActualHeight / 2));
            RouteWaveformClick(new Point(play.Bounds.X + play.ActualWidth / 2, play.Bounds.Y + play.ActualHeight / 2));
            await WaitForLikedLayoutAsync(() => _queue.State.Context?.Key == item.Key);
            if (_navigation.CurrentPage.Value != Page.LibraryPlaylists || _navigation.NavigationGeneration != generation ||
                _queue.State.Snapshot.Source.Count != 12 || _queue.State.Current?.Track.Id != 9000)
                throw new InvalidOperationException("Playlist overlay navigated instead of starting its own complete queue.");
            _playbackState.CurrentTrack = _queue.State.Current.Track; _playbackState.IsPlaying.Value = true; _likes.RefreshLikedPlayback();
            MoveActionPointer(new Point(2, 2));
            await WaitForLikedLayoutAsync(() => card.Playback.Opacity > .999 && card.Playback.ShowsPause);
            _playbackState.IsPlaying.Value = false; _likes.RefreshLikedPlayback();
            if (card.Playback.ShowsPause) throw new InvalidOperationException("Paused playlist card still shows pause.");
            _queue.State.Clear(); _playbackState.CurrentTrack = null; _likes.RefreshLikedPlayback();
            await WaitForLikedLayoutAsync(() => card.Playback.Opacity < .001);
        }
        finally { _playbackState.AudioPlayer = originalPlayer; }
        Console.WriteLine("COLLECTION_CARD_PLAYBACK_OK: animated hover, isolated play-button click, full playlist queue, persistent active state and pause/play synchronization");
    }

    private async Task VerifyOverviewCardHoverAsync(LibraryItem item)
    {
        _library.Catalog.Store("recent", new([item], null));
        _library.Catalog.Store("collections", new([item], null));
        _navigation.PageCoordinator.Begin(new(Page.Library));
        _likes.ReplaceTracks(_libraryView.State.Likes!);
        _library.RefreshLibraryCards();
        _library.RefreshOverviewSections();
        var tabs = new[] { "Лайки", "Плейлисты", "Альбомы", "Станции", "Подписки", "История" };
        await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _library.OverviewSections["recent"].Grid.ActualWidth > 100);
        foreach (var title in tabs)
        {
            var tab = (Button)VisualTree.Find(Window.Content, element => element is Button { StyleName: "section-button" } button &&
                button.FindVisualChild<TextBlock>() is TextBlock label && label.Text == title)!;
            var label = (TextBlock)tab.FindVisualChild<TextBlock>()!;
            MoveActionPointer(tab.Bounds.Center);
            try { await WaitForLikedLayoutAsync(() => label.Foreground == Color.White, timeoutMs: 900); }
            catch (InvalidOperationException error)
            { throw new InvalidOperationException($"No hover for {title}: hit={Window.HitTest(tab.Bounds.Center)?.GetType().Name}, hover={tab.IsMouseOver}.", error); }
        }
        async Task CheckCard(string section)
        {
            var grid = _library.OverviewSections[section].Grid;
            await WaitForLikedLayoutAsync(() => _libraryView.CollectionCards.Keys.Any(root => grid.IsAncestorOf(root) && root.ActualWidth > 100));
            var root = _libraryView.CollectionCards.Keys.First(grid.IsAncestorOf);
            var card = _library.CollectionCard(root);
            var zoom = (TransformDecorator)card.Frame.FindVisualChild<TransformDecorator>()!;
            var before = card.Frame.Bounds;
            MoveActionPointer(before.Center);
            await WaitForLikedLayoutAsync(() => card.Playback.Opacity > .999 && zoom.Transform.M11 > 1.03f);
            if (card.Playback.Background != Color.FromArgb(64, 0, 0, 0) || card.Frame.Bounds.Size != before.Size)
                throw new InvalidOperationException("Artwork hover lost its dimming or changed the card layout.");
            if (!card.Playback.PlaybackButton!.Focus()) throw new InvalidOperationException("Overview play button cannot take focus.");
            _library.RefreshOverviewSections();
            await WaitForLoginFrameAsync();
            if (!card.Playback.PlaybackButton.IsFocused || !root.IsMouseOver || card.Playback.Opacity < .99)
                throw new InvalidOperationException($"Refreshing {section} discarded the play button's hover or focus.");
            CaptureUiPreview("overview-hover-" + section);
            MoveActionPointer(new Point(2, 2));
            Window.FocusManager.ClearFocus();
            await WaitForLikedLayoutAsync(() => card.Playback.Opacity < .001 && zoom.Transform.IsIdentity);
            if (card.Playback.PlaybackButton.IsHitTestVisible)
                throw new InvalidOperationException("A hidden playback button remains a pointer target.");
        }
        await CheckCard("recent");
        var recentGrid = _library.OverviewSections["recent"].Grid;
        var playlistCard = _library.CollectionCard(_libraryView.CollectionCards.Keys.First(recentGrid.IsAncestorOf));
        RouteContextRightClick(playlistCard.Frame.Bounds.Center);
        var playlistMenu = PopupAppearance.MenuFor(playlistCard.Root);
        await WaitForLikedLayoutAsync(() => playlistMenu.IsOpen && playlistMenu.Reveal == 1);
        VerifyContextMenuIcons(playlistMenu);
        if (playlistMenu.Items.OfType<MenuItem>().Any(entry => entry.Command?.Id.StartsWith("pookie.queue.", StringComparison.Ordinal) == true))
            throw new InvalidOperationException("A playlist card still offers track actions.");
        CaptureUiPreview("overview-playlist-menu");
        var add = playlistMenu.Buttons.Single(button => button.Command?.Id == "pookie.collection.card.queue");
        RouteWaveformClick(SettingsCenter(add));
        await WaitForLikedLayoutAsync(() => !playlistMenu.IsOpen && playlistMenu.Reveal == 0 &&
            _queue.State.Snapshot.ManualUpcoming.Count == _libraryView.State.Likes!.Tracks.Length);
        if (_navigation.CurrentPage.Value != Page.Library || !_queue.State.Snapshot.ManualUpcoming.Select(entry => entry.Track.Id).SequenceEqual(_libraryView.State.Likes!.Tracks.Select(track => track.Id)))
            throw new InvalidOperationException("The playlist card did not enqueue the whole playlist in order.");
        _queue.State.Clear();
        var tile = _library.LibraryTiles.Values.First(tile => tile.Track != null && tile.Root.ActualWidth > 100 && _shellControls.ShellScroll.IsAncestorOf(tile.Root));
        _shellControls.ShellScroll.SetScrollOffsets(0, Math.Max(0, _shellControls.ShellScroll.VerticalOffset + tile.Author.Bounds.Y - _shellControls.StartupHeader.Bounds.Bottom - 80));
        await WaitForLoginFrameAsync();
        await WaitForLikedLayoutAsync(() => tile.Author.Bounds.Y > _shellControls.StartupHeader.Bounds.Bottom && tile.Author.Bounds.Bottom < Window.ClientSize.Height - 100);
        MoveActionPointer(new Point(2, 2));
        await WaitForLoginFrameAsync();
        var authorPoint = tile.Author.Bounds.Center;
        if (Window.HitTest(authorPoint) != tile.Author)
            throw new InvalidOperationException($"Overview author at {authorPoint} obscured by {Window.HitTest(authorPoint)?.GetType().Name}.");
        MoveActionPointer(authorPoint);
        try { await WaitForLikedLayoutAsync(() => tile.Author.Foreground != ShellAppearance.Muted); }
        catch (InvalidOperationException error)
        {
            throw new InvalidOperationException($"Overview author hover failed at {authorPoint}: bounds={tile.Author.Bounds}, " +
                $"hit={Window.HitTest(authorPoint)?.GetType().Name}, hover={tile.Author.IsMouseOver}, user={tile.Track?.User?.Id}.", error);
        }
        MoveActionPointer(new Point(2, 2));
        await WaitForLikedLayoutAsync(() => tile.Author.Foreground == ShellAppearance.Muted);
        _shellControls.ShellScroll.SetScrollOffsets(0, Math.Max(0, _shellControls.ShellScroll.VerticalOffset + _library.OverviewSections["playlists"].Grid.Bounds.Y - _shellControls.StartupHeader.Bounds.Bottom - 24));
        await WaitForLoginFrameAsync();
        await CheckCard("playlists");
    }

    private void VerifyEmptyCollectionPaint(Rect previousBounds)
    {
        var scale = Window.DpiScale;
        var width = (int)Math.Ceiling(previousBounds.Width * scale);
        var height = (int)Math.Ceiling(Math.Min(256, previousBounds.Height) * scale);
        using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(Aprillz.MewUI.Rendering.RenderSurfaceDescriptor.CpuPixels(width, height, scale));
        using var context = Window.GraphicsFactory.CreateContext(surface);
        context.BeginFrame(surface); context.Clear(Color.Transparent);
        context.Translate(-previousBounds.X, -previousBounds.Y);
        _collection.CollectionTrackList.Render(context); context.EndFrame();
        var pixels = ((Aprillz.MewUI.Rendering.ICpuPixelSurface)surface).GetReadOnlyPixelSpan();
        for (var index = 3; index < pixels.Length; index += 4)
            if (pixels[index] != 0) throw new InvalidOperationException("Empty playlist still renders pixels from its previous track rows.");
    }

    private sealed class CollectionFixtureTransport : ISoundCloudBrowserTransport
    {
        public SoundCloudPlaylist Playlist { get; } = new()
        {
            Id = 11, Title = "Музыка для долгой дороги", Description = "Треки, которые хочется слушать по пути домой.", Sharing = "public",
            Genre = "Alternative Rock", CreatedAt = "2020-01-01T00:00:00Z",
            User = new() { Id = 7, Username = "Автор подборки" }, Duration = 1440000, TrackCount = 12,
            ArtworkUrl = "https://i1.sndcdn.com/collection-fixture-t500x500.jpg",
            PermalinkUrl = "https://soundcloud.com/fixture/sets/road",
            Tracks = Enumerable.Range(0, 12).Select(i => new SoundCloudTrack { Id = 9000 + i, Title = "Трек " + (i + 1), Duration = 120000,
                User = new() { Id = 7, Username = "Исполнитель" }, LikesCount = 12, PlaybackCount = 123456 + i * 100,
                PermalinkUrl = "https://soundcloud.com/fixture/track-" + i }).ToArray()
        };
        public int FollowWrites, PlaylistWrites, PlaylistLikeWrites;
        internal bool PlaylistFails;
        internal TaskCompletionSource? TrackLikeCompletion;
        public bool LastPlaylistReposted;
        public TaskCompletionSource PlaylistLikeCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool LastFollowing;
        public TaskCompletionSource FollowCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource PlaylistCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? PickerHold;
        internal int PickerCount = 2;
        internal bool PickerFails;
        internal long? ExistingPickerTrack;
        internal int CreateWrites;
        internal PlaylistCreateRequest? LastCreate;
        internal TaskCompletionSource? CreateHold;
        internal bool CreateFails;
        public async Task<JsonDocument> CreatePlaylistAsync(PlaylistCreateRequest request, CancellationToken cancellationToken = default)
        {
            CreateWrites++; LastCreate = request;
            if (CreateHold != null) await CreateHold.Task.WaitAsync(cancellationToken);
            if (CreateFails) throw new HttpRequestException("Fixture lost response");
            return JsonSerializer.SerializeToDocument(new SoundCloudPlaylist
            {
                Id = 777, Title = request.Title, Sharing = request.Sharing, TrackCount = 1,
                User = new() { Id = request.UserId }, Tracks = [new() { Id = request.TrackId }]
            }, SoundCloudJson.Default.SoundCloudPlaylist);
        }
        public Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            if (uri.AbsolutePath == "/search/users") return Task.FromResult(JsonDocument.Parse("{\"collection\":[]}"));
            if (uri.AbsolutePath == "/me/playlist_likes/ids") return Task.FromResult(JsonDocument.Parse("[11]"));
            if (uri.AbsolutePath == "/me/playlist_reposts/ids") return Task.FromResult(JsonDocument.Parse("[]"));
            if (uri.AbsolutePath == "/playlists/11") return Task.FromResult(JsonDocument.Parse(JsonSerializer.Serialize(Playlist, SoundCloudJson.Default.SoundCloudPlaylist)));
            if (uri.AbsolutePath == "/users/42/followings/ids") return Task.FromResult(JsonDocument.Parse("[7]"));
            if (uri.AbsolutePath == "/users/42/playlists" && PickerHold != null) return WaitPickerAsync(uri, cancellationToken);
            if (uri.AbsolutePath == "/users/42/playlists" && PickerFails) throw new SoundCloudException("Не удалось получить плейлисты", 503);
            if (uri.AbsolutePath == "/users/42/playlists" && PickerCount != 2)
                return Task.FromResult(JsonSerializer.SerializeToDocument(new { collection = Enumerable.Range(0, PickerCount).Select(i => new
                    { kind = "playlist", id = 100 + i, title = "Подборка " + i, track_count = i + 1, user = new { id = 42 },
                        tracks = Enumerable.Range(0, i + 1).Select(j => new { id = 10000 + i * 100 + j }) }) }));
            if (uri.AbsolutePath == "/users/42/playlists") return Task.FromResult(JsonSerializer.SerializeToDocument(new
            {
                collection = new[]
                {
                    new { kind = "playlist", id = 21, title = "Моя музыка", track_count = 2, sharing = "public", user = new { id = 42 }, tracks = new[] { new { id = 101L }, new { id = 102L } } },
                    new { kind = "playlist", id = 22, title = "На вечер", track_count = 4, sharing = "private", user = new { id = 42 }, tracks = new[] { 201L, 202L, 203L, ExistingPickerTrack ?? 204L }.Select(id => new { id }).ToArray() },
                    new { kind = "playlist", id = 23, title = "Чужая музыка", track_count = 0, sharing = "public", user = new { id = 8 }, tracks = Enumerable.Empty<long>().Select(id => new { id }).ToArray() }
                }
            }));
            throw new InvalidOperationException("Unexpected collection fixture request: " + uri.AbsolutePath);
        }
        private async Task<JsonDocument> WaitPickerAsync(Uri uri, CancellationToken token)
        { await PickerHold!.Task.WaitAsync(token); PickerHold = null; return await GetJsonAsync(uri, token); }
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default) =>
            TrackLikeCompletion?.Task.WaitAsync(cancellationToken) ?? Task.CompletedTask;
        public Task SetPlaylistLikedAsync(long userId, long playlistId, bool liked, CancellationToken cancellationToken = default)
        { PlaylistLikeWrites++; return PlaylistLikeCompletion.Task; }
        public Task SetPlaylistRepostedAsync(long playlistId, bool reposted, CancellationToken cancellationToken = default)
        { LastPlaylistReposted = reposted; return Task.CompletedTask; }
        public Task SetFollowingAsync(long userId, long artistId, bool following, CancellationToken cancellationToken = default)
        { FollowWrites++; LastFollowing = following; return FollowCompletion.Task; }
        public Task AddToPlaylistAsync(long userId, long playlistId, long trackId, CancellationToken cancellationToken = default)
        { PlaylistWrites++; return PlaylistFails ? Task.FromException(new SoundCloudException("Ресурс SoundCloud не найден.", 404)) : PlaylistCompletion.Task; }
    }
}
