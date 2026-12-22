using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyLibraryMixesUiAsync(HomeFixtureTransport transport)
    {
        var reads = transport.MixReads;
        var mixes = _library.LibraryItems("mixes");
        if (mixes.Length != 9 || mixes.Select(item => item.Key).Distinct().Count() != 9)
            throw new InvalidOperationException("Library must include all personal mixes, Daily Drops and Weekly Wave, without editorial charts.");
        await _library.ShowLibrarySectionAsync(Page.LibraryMixes);
        await WaitForLikedLayoutAsync(() => _library.CollectionGrid.ItemsSource.Count == 9 && _library.CollectionGrid.ActualWidth > 100 && _likes.Tabs.IsVisible);
        if (_libraryView.State.Title.Value != "Миксы" || transport.MixReads != reads)
            throw new InvalidOperationException("Library mixes did not reuse the account's discover cache.");
        await Task.Delay(260, _runtime.Lifetime.Token);
        CaptureUiPreview("library-mixes-wide");

        Window.WindowSize = WindowSize.Resizable(1000, 900, minWidth: 1000, minHeight: 680);
        await WaitForLikedLayoutAsync(() => _likesState.LibraryColumns == 4 && _likes.Tabs.Children.Last().Bounds.Width > 0);
        if (_likes.Tabs.Children.Last().Bounds.Right > _shellControls.ContentFrame.Bounds.Right + 1)
            throw new InvalidOperationException("The Mixes tab pushes library navigation outside the narrow viewport.");
        var card = _libraryView.CollectionCards.Keys.First(root => _library.CollectionGrid.IsAncestorOf(root) && _libraryView.CollectionCards[root].Item.Key == mixes[0].Key);
        ClickHomeElement(card);
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.LibraryCollection && !_library.CollectionLoadingView.Skeleton.IsVisible &&
            _collection.CollectionCover.ActualWidth is >= 224 and <= 280 && _collection.CollectionTitle.Bounds.Right < _collection.CollectionCover.Bounds.X && _collection.CollectionBackdrop.Opacity == 1);
        if (_likes.Tabs.IsVisible || _collection.CollectionHero.HeroArtworkLeading || _collection.CollectionHero.HeroFitContent ||
            !_collection.CollectionPlay.IsVisible || !_collection.CollectionPlay.IsEnabled || _collectionView.CollectionSocialActions.IsVisible || _collection.CollectionFollow.IsVisible ||
            _collection.CollectionMore.IsVisible || _collection.CollectionTitle.FontSize != 28 || _collection.CollectionTitle.Height != 36 || !_collection.CollectionStats.IsVisible)
            throw new InvalidOperationException("Mix detail did not use the track page's shared header layout.");
        VerifyCollectionArtworkLayout();
        if (_collection.CollectionPlay.Bounds.Right >= _collection.CollectionTitle.Bounds.X || _collection.CollectionTags.Text != "#Electronic  #Alternative Rock  #ambient" ||
            _collection.CollectionMeta.Text != "Исполнитель 1, Исполнитель 2, Исполнитель 3" || _collection.CollectionDescriptionHost.IsVisible ||
            _collection.CollectionCount.Text != "6" || _collection.CollectionCountLabel.Text != "Треков" || _collection.CollectionDuration.Text != "18:00")
            throw new InvalidOperationException("The mix lost its title, tags, track count or duration.");
        if (_collection.CollectionPlay.ActualWidth != 64 || _collection.CollectionPlay.ActualHeight != 64 ||
            _collection.CollectionPlay.StyleName != TrackButtons.Glass || ((MaterialTrackButton)_collection.CollectionPlay).GlassAccentSurface != null)
            throw new InvalidOperationException("Mix playback must use the shared neutral round glass button.");
        VerifyMixActionAlignment();
        MoveActionPointer(new Point(2, 2));
        if (Environment.GetEnvironmentVariable("POOKIE_GLASS_PERF") == "1") await ProbeMixGlassPerformanceAsync();
        CaptureUiPreview("mix-detail-narrow");
        await VerifyMixSharingAsync(transport);
        var originalMix = _libraryView.State.Displayed!;
        var longMix = originalMix with { Title = "Музыка для долгих поездок, встреч с друзьями и тихих вечеров",
            Playlist = originalMix.Playlist! with { Genre = "Очень длинное название жанра", Tags = ["Ещё одно длинное название", "Третий музыкальный жанр"] } };
        _collection.SetCollectionPresentation(longMix);
        await WaitForLikedLayoutAsync(() => _collection.CollectionTitle.ActualHeight == 36 && _shellControls.ShellPageScroll.IsReady && _collection.CollectionTitle.Text == longMix.Title);
        VerifyCollectionArtworkLayout();
        CaptureUiPreview("mix-detail-long-title");
        _collection.SetCollectionPresentation(originalMix);
        await WaitForLikedLayoutAsync(() => _collection.CollectionTitle.ActualHeight < 60 && _shellControls.ShellPageScroll.IsReady);
        ClickHomeElement(_shell.ProfileButton);
        await WaitForLikedLayoutAsync(() => _shellControls.ProfileOpen.Value &&
            _shellControls.Menus.Entries.Single(menu => ReferenceEquals(menu.State, _shellControls.ProfileOpen)).Layer.Reveal > .999);
        CaptureUiPreview("mix-profile-glass");
        _shellControls.Menus.CloseAll(true);
        _collection.CollectionFilter.Text = "Тихая гавань";
        await WaitForLikedLayoutAsync(() => _lists.PageItems[_collection.CollectionTrackList].DataCount == 1);
        if (_libraryView.State.Collection?.Items.Length != transport.Recent.Length)
            throw new InvalidOperationException("Mix filtering changed its full source track list.");
        _collection.CollectionFilter.Text = "";
        await WaitForLikedLayoutAsync(() => _lists.PageItems[_collection.CollectionTrackList].DataCount == transport.Recent.Length);
        ClickHomeElement(_collection.CollectionPlay);
        await WaitForLikedLayoutAsync(() => _queue.State.Context?.Key == mixes[0].Key);
        if (_queue.State.Snapshot.Source.Count != transport.Recent.Length)
            throw new InvalidOperationException("The mix playback button did not use the complete mix queue.");
        var listenBounds = _collection.CollectionPlay.Bounds;
        _playbackState.CurrentTrack = _queue.State.Current!.Track; _playbackState.IsPlaying.Value = true; _collection.RefreshCollectionPlayback();
        await WaitForLoginFrameAsync();
        if (TooltipHints.TextFor(_collection.CollectionPlay) != "Приостановить микс" || _collection.CollectionPlay.Bounds != listenBounds)
            throw new InvalidOperationException("Mix pause changed the button layout or lost its playback feedback.");
        CaptureUiPreview("mix-button-paused");
        _playbackState.IsPlaying.Value = false; _collection.RefreshCollectionPlayback();
        await WaitForLoginFrameAsync();
        if (TooltipHints.TextFor(_collection.CollectionPlay) != "Воспроизвести микс" ||
            ((MaterialTrackButton)_collection.CollectionPlay).GlassAccentSurface != null || _collection.CollectionPlay.Bounds != listenBounds)
            throw new InvalidOperationException("Mix playback changed the shared neutral button style.");
        _playbackState.CurrentTrack = null; _playbackState.IsPlaying.Value = false; _queue.State.Clear(); _collection.RefreshCollectionPlayback();

        await _navigation.PageCoordinator.MoveAsync(-1);
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.LibraryMixes && _likes.Tabs.IsVisible && _library.CollectionGrid.ItemsSource.Count == 9);
        Window.WindowSize = WindowSize.Resizable(1400, 980, minWidth: 1000, minHeight: 680);
        await _library.OpenLibraryItemAsync(mixes[0]);
        await WaitForLikedLayoutAsync(() => _collection.CollectionCover.ActualWidth is >= 224 and <= 280 && _collection.CollectionBackdrop.Opacity == 1 &&
            !_library.CollectionLoadingView.Skeleton.IsVisible && _shellControls.ShellPageScroll.IsReady);
        await Task.Delay(260, _runtime.Lifetime.Token);
        VerifyCollectionArtworkLayout();
        CaptureUiPreview("mix-detail-wide");
        VerifyMixActionAlignment();
        foreach (var personal in mixes.Where(mix => mix.Playlist!.Urn.Contains(":new-for-you:") || mix.Playlist.Urn.Contains(":weekly:")))
        {
            await _library.OpenLibraryItemAsync(personal);
            await WaitForLikedLayoutAsync(() => _collection.CollectionBackdrop.Opacity == 1 && !_library.CollectionLoadingView.Skeleton.IsVisible);
            if (!_collection.CollectionPlay.IsVisible || !_collection.CollectionStats.IsVisible || _collection.CollectionHero.HeroArtworkLeading ||
                ((MaterialTrackButton)_collection.CollectionPlay).GlassAccentSurface != null)
                throw new InvalidOperationException("Daily Drops/Weekly Wave did not share the neutral mix presentation.");
        }
        var regularTransport = new CollectionFixtureTransport();
        var regular = LibraryData.FromPlaylist(regularTransport.Playlist);
        _artwork.Loader.CollectionImages[ArtworkLoader.CollectionArtworkUrl(regular)!] = _artwork.Loader.CollectionImages[HomeFixtureTransport.MixArtwork(1)];
        _runtime.Api.BrowserTransport = regularTransport;
        try
        {
            await _library.OpenLibraryItemAsync(regular);
            await WaitForLikedLayoutAsync(() => _collection.CollectionCover.ActualWidth is >= 224 and <= 280 && _shellControls.ShellPageScroll.IsReady &&
                !_library.CollectionLoadingView.Skeleton.IsVisible && _collection.CollectionBackdrop.Opacity == 1);
            if (_collection.CollectionHero.HeroArtworkLeading || _collection.CollectionTitle.FontSize != 28 || !_collection.CollectionPlay.IsVisible ||
                !_collection.CollectionStats.IsVisible || !_collection.CollectionTags.IsVisible ||
                _collection.CollectionTitle.Bounds.Right >= _collection.CollectionCover.Bounds.X)
                throw new InvalidOperationException("Ordinary playlist did not share the mix presentation.");
            VerifyCollectionArtworkLayout();
            CaptureUiPreview("playlist-after-mix");
            _collection.SetCollectionPresentation(regular with { Title = "Музыка для долгой дороги и прогулок по вечернему городу с друзьями" });
            await WaitForLikedLayoutAsync(() => _collection.CollectionTitle.ActualHeight > 45 && !_collection.CollectionTitleBlock.IsArrangeDirty);
            VerifyCollectionArtworkLayout();
            var avatarUrl = HomeFixtureTransport.MixArtwork(2);
            var coverless = regularTransport.Playlist with { ArtworkUrl = null, User = regularTransport.Playlist.User! with { AvatarUrl = avatarUrl } };
            _collection.SetCollectionPresentation(LibraryData.FromPlaylist(coverless));
            await WaitForLikedLayoutAsync(() => ReferenceEquals(_collection.CollectionCover.Source, _artwork.Loader.CollectionImages[avatarUrl]));
            VerifyCollectionArtworkLayout();
        }
        finally { _runtime.Api.BrowserTransport = transport; }
        await _navigation.PageCoordinator.OpenAsync(Page.Library);
        await WaitForLikedLayoutAsync(() => _library.LibraryMixGrid.Children.Count == 7 && _library.LibraryMixGrid.Children[^1].Bounds.Width > 0 && !_library.LibraryMixLoading.Loading);
        if (!_likes.Tabs.IsVisible || !_library.LibraryMixItems.Select(item => item.Key).SequenceEqual(mixes.Take(7).Select(item => item.Key)) ||
            _library.LibraryMixGrid.Children.Any(card => card.Bounds.Y != _library.LibraryMixGrid.Children[0].Bounds.Y || card.Bounds.Right > _library.LibraryMixGrid.Bounds.Right + 1))
            throw new InvalidOperationException("The first seven mixes must fit in one overview row.");
        _shellControls.ShellScroll.SetScrollOffsets(0, Math.Max(0, _shellControls.ShellScroll.VerticalOffset + _library.LibraryMixGrid.Bounds.Y - _shellControls.StartupHeader.Bounds.Bottom - 80));
        await WaitForLoginFrameAsync();
        CaptureUiPreview("library-mixes-overview");

        _library.Catalog.Invalidate("mixes"); _library.Overview.Ready.Remove("mixes");
        transport.FailMixes = true;
        try { await _library.ShowLibrarySectionAsync(Page.LibraryMixes); }
        catch (Exception error) when (error is HttpRequestException or Pookie.SoundCloud.SoundCloudException) { }
        if (!_libraryView.State.Retry.Value) throw new InvalidOperationException("Failed library mixes have no retry action.");
        transport.FailMixes = false;
        await _library.RetryLibrarySectionAsync();
        await WaitForLikedLayoutAsync(() => _library.CollectionGrid.ItemsSource.Count == 9 && !_library.CollectionLoadingView.Loading);
        if (_libraryView.State.Retry.Value) throw new InvalidOperationException("Library mix retry did not recover.");
        await _home.NavigateHomeAsync();
        _shellControls.ShellScroll.SetScrollOffsets(0, 0);
        await WaitForLoginFrameAsync();
        Console.WriteLine("LIBRARY_MIXES_OK: all personal mixes, overview shelf, detail actions, playback, filtering, back and retry");
    }

    private async Task VerifyMixSharingAsync(HomeFixtureTransport transport)
    {
        var mix = _libraryView.State.Displayed!;
        var messageTab = _dialogsView.ShareDialog.Tabs[1];
        bool DestinationsFadingWithTab() => _dialogsView.ShareDialog.DestinationsPanel.IsVisible && messageTab.IsVisible &&
            messageTab.Opacity is > 0 and < 1 && _dialogsView.ShareDialog.DestinationsPanel.Opacity == messageTab.Opacity;
        ClickHomeElement(_collection.CollectionShare);
        await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.Dialog.IsOpen && !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Resizing &&
            _dialogsView.ShareDialog.Preview.Opacity == 1 && !_dialogsView.ShareDialog.MixShareLoading && _dialogsView.ShareDialog.AccessButton.IsEnabled);
        if (_dialogsView.ShareDialog.MixLockOpen.Opacity != 0 || _dialogsView.ShareDialog.MixLockClosed.Opacity != 1 || !_dialogsView.ShareDialog.MixLinkPlaceholder.IsVisible || _dialogsView.ShareDialog.Link.Text.Length != 0 || _dialogsView.ShareDialog.Copy.IsEnabled ||
            _dialogsView.ShareDialog.DestinationsPanel.IsVisible || !_dialogsView.ShareDialog.PrivatePanel.IsVisible || !_dialogsView.ShareDialog.AccessButton.IsVisible || _dialogsView.ShareDialog.ResetIcon.IsVisible ||
            _dialogsView.ShareDialog.Tabs[1].IsVisible || _dialogsView.ShareDialog.Tabs[1].IsEnabled || _dialogsView.ShareDialog.Tabs[2].IsVisible || transport.MixPrivacyWrites != 0)
            throw new InvalidOperationException("Opening a private mix exposed sharing or changed its privacy.");
        var field = _dialogsView.ShareDialog.LinkGlass.Bounds;
        if (!_dialogsView.ShareDialog.LinkGlass.IsAncestorOf(_dialogsView.ShareDialog.AccessButton) || !field.Contains(_dialogsView.ShareDialog.AccessButton.Bounds) ||
            _dialogsView.ShareDialog.MixLinkPlaceholder.Bounds.X > field.X + 17 || _dialogsView.ShareDialog.MixLinkPlaceholder.Bounds.Right > _dialogsView.ShareDialog.AccessButton.Bounds.Left ||
            _dialogsView.ShareDialog.Copy.Bounds.X <= field.Right || _dialogsView.ShareDialog.PrivatePanel.Bounds.Y < field.Bottom ||
            Math.Abs(_dialogsView.ShareDialog.PrivatePanel.Bounds.X - field.X) > 1 || _dialogsView.ShareDialog.PrivateTitle.Text != "Приватный микс")
            throw new InvalidOperationException("Private mix controls do not follow the private playlist link layout.");
        await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Animating && !_dialogsView.ShareDialog.Dialog.Running);
        await WaitForLoginFrameAsync();
        CaptureUiPreview("mix-share-private");
        var header = _shellControls.StartupHeader.NavigationCard;
        var painted = header.PopupBackdropPaintVersion;
        await WaitForLoginFrameAsync();
        if (_shellControls.ContentSurface.CacheMode == null || header.PopupBackdropPaintVersion != painted)
            throw new InvalidOperationException("A stationary page was repainted into the header while sharing.");
        _shellControls.ContentSurface.InvalidateVisual();
        await WaitForLikedLayoutAsync(() => header.PopupBackdropPaintVersion > painted);
        async Task OpenConfirmation(ShareAccessAction action)
        {
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.AccessPopup?.IsVisible != true && !_dialogsView.ShareDialog.Content.Resizing);
            var bounds = _dialogsView.ShareDialog.Content.Bounds;
            RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.AccessButton));
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.AccessPopup?.Reveal == 1 && _dialogsView.ShareDialog.AccessCancel.IsFocused);
            if (_dialogsView.ShareDialog.AccessAction != action || _dialogsView.ShareDialog.Content.Bounds != bounds ||
                _dialogsView.ShareDialog.AccessLabel.Text != (action == ShareAccessAction.PublishMix ? "Открыть" : "Закрыть ссылку"))
                throw new InvalidOperationException("Mix link confirmation has the wrong action or resized the share dialog.");
        }
        await OpenConfirmation(ShareAccessAction.PublishMix);
        CaptureUiPreview("mix-open-confirm", _dialogsView.ShareDialog.AccessPopup);
        RouteShareKey(Key.Enter);
        if (transport.MixPrivacyWrites != 0 || _dialogsView.ShareDialog.Copy.IsEnabled || _dialogsView.ShareDialog.DestinationsPanel.IsVisible || !_dialogsView.ShareDialog.Dialog.IsOpen)
            throw new InvalidOperationException("Cancelling public access changed the mix.");
        await OpenConfirmation(ShareAccessAction.PublishMix);
        transport.MixWriteGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.AccessConfirm));
        if (_dialogsView.ShareDialog.Copy.IsEnabled || _dialogsView.ShareDialog.AccessButton.IsEnabled || transport.MixPrivacyWrites != 1 || _dialogsView.ShareDialog.MixLockClosed.Opacity != 1)
            throw new InvalidOperationException("Mix link was usable before the privacy change was confirmed.");
        await VerifyAccessResizeAsync(opening: true);
        await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.MixShareLoading && _dialogsView.ShareDialog.Copy.IsEnabled && _dialogsView.ShareDialog.AccessButton.IsEnabled && _dialogsView.ShareDialog.MixLockOpen.Opacity == 1);
        if (_dialogsView.ShareDialog.MixLockClosed.Opacity != 0 || _dialogsView.ShareDialog.Link.Text != "https://soundcloud.com/discover/sets/your-moods:42:1" ||
            !_dialogsView.ShareDialog.Tabs[1].IsEnabled || !_dialogsView.ShareDialog.DestinationsPanel.IsVisible || _dialogsView.ShareDialog.Destinations.Any(button => !button.IsEnabled) || _dialogsView.ShareDialog.Tabs[2].IsVisible)
            throw new InvalidOperationException("Reopening did not restore public sharing for the same mix.");
        await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.Preview.Opacity == 1);
        if (_dialogsView.ShareDialog.MixLinkPlaceholder.IsVisible || _dialogsView.ShareDialog.PrivateTitle.Text != "Публичный микс" ||
            _dialogsView.ShareDialog.PrivatePanel.Bounds.Y < _dialogsView.ShareDialog.LinkRow.Bounds.Bottom)
            throw new InvalidOperationException("Public mix link and explanation are out of order.");
        await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Animating && !_dialogsView.ShareDialog.Dialog.Running);
        await WaitForLoginFrameAsync();
        CaptureUiPreview("mix-share-public");
        transport.MixWriteGate = null;
        transport.FailMixPrivacy = true;
        await OpenConfirmation(ShareAccessAction.HideMix);
        CaptureUiPreview("mix-close-confirm", _dialogsView.ShareDialog.AccessPopup);
        RouteShareKey(Key.Escape);
        if (transport.MixPrivacyWrites != 1 || !_dialogsView.ShareDialog.Copy.IsEnabled)
            throw new InvalidOperationException("Dismissed confirmation revoked the public link.");
        await OpenConfirmation(ShareAccessAction.HideMix);
        RouteShareKey(Key.Tab); RouteShareKey(Key.Enter);
        await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.AccessButton.IsEnabled && _dialogsView.ShareDialog.Message.IsVisible);
        if (transport.MixPrivacyWrites != 2 || !_dialogsView.ShareDialog.Copy.IsEnabled || _dialogsView.ShareDialog.MixLockOpen.Opacity != 1 || !messageTab.IsVisible || messageTab.Opacity != 1 || !_dialogsView.ShareDialog.DestinationsPanel.IsVisible || _dialogsView.ShareDialog.Destinations.Any(button => !button.IsEnabled))
            throw new InvalidOperationException("Failed privacy change did not restore the public mix state.");
        transport.FailMixPrivacy = false;
        await OpenConfirmation(ShareAccessAction.HideMix);
        transport.MixWriteGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.AccessConfirm));
        if (!messageTab.IsVisible || messageTab.Opacity != 1 || messageTab.IsEnabled || _dialogsView.ShareDialog.DestinationsPanel.Opacity != 1 || _dialogsView.ShareDialog.Destinations.Any(button => button.IsEnabled))
            throw new InvalidOperationException("Pending revocation changed the confirmed tab visibility or allowed sending.");
        await VerifyAccessResizeAsync(opening: false);
        if (messageTab.IsVisible || messageTab.IsEnabled || _dialogsView.ShareDialog.DestinationsPanel.IsVisible)
            throw new InvalidOperationException("Revocation retained public sharing controls.");
        await OpenConfirmation(ShareAccessAction.PublishMix);
        transport.MixWriteGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.AccessConfirm));
        _dialogsView.ShareDialog.Close(true); _dialogsView.ShareDialog.Open(mix);
        if (_dialogsView.ShareDialog.Copy.IsEnabled) throw new InvalidOperationException("Reopening exposed a pending link.");
        transport.MixWriteGate.SetResult();
        await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.MixShareLoading && _dialogsView.ShareDialog.Copy.IsEnabled && messageTab.IsVisible && messageTab.Opacity == 1);
        if (!messageTab.IsEnabled || !transport.MixPublic || transport.MixPrivacyWrites != 4)
            throw new InvalidOperationException("Reopening the mix lost the confirmed sharing state or replayed a write.");
        // Reverse a committed close while the row and the card are still moving.
        await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Resizing);
        var publicHeight = _dialogsView.ShareDialog.Content.BodyBounds.Height;
        transport.MixWriteGate = null;
        _dialogsView.ShareDialog.ToggleAccessMenu(); _dialogsView.ShareDialog.ConfirmAccess();
        await WaitForLikedLayoutAsync(() => DestinationsFadingWithTab() && _dialogsView.ShareDialog.Content.BodyBounds.Height < publicHeight - 2);
        var partialOpacity = messageTab.Opacity;
        var partialHeight = _dialogsView.ShareDialog.Content.BodyBounds.Height;
        _dialogsView.ShareDialog.ToggleAccessMenu(); _dialogsView.ShareDialog.ConfirmAccess();
        if (Math.Abs(messageTab.Opacity - partialOpacity) > .01 || Math.Abs(_dialogsView.ShareDialog.Content.BodyBounds.Height - partialHeight) > 1)
            throw new InvalidOperationException("Reversing mix access restarted the transition from an endpoint.");
        await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.ActionsFade.IsRunning && !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.Copy.IsEnabled);
        if (!transport.MixPublic || !_dialogsView.ShareDialog.DestinationsPanel.IsVisible || messageTab.Opacity != 1 ||
            Math.Abs(_dialogsView.ShareDialog.Content.BodyBounds.Height - publicHeight) > 1 || transport.MixPrivacyWrites != 6)
            throw new InvalidOperationException("Interrupted mix resize settled at the wrong height or access state.");
        _dialogsView.ShareDialog.Close(true);
        transport.MixListener = 77; transport.MixPublic = true;
        _dialogsView.ShareDialog.Open(mix);
        await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.MixShareLoading && _dialogsView.ShareDialog.Copy.IsEnabled);
        if (_dialogsView.ShareDialog.AccessButton.IsVisible) throw new InvalidOperationException("Another listener can change the mix privacy.");
        _dialogsView.ShareDialog.Close(true);
        transport.MixListener = 42; transport.MixPublic = false;
        if (_shellControls.ContentSurface.CacheMode != null) throw new InvalidOperationException("Closed mix dialog retained the page bitmap.");
        Console.WriteLine("MIX_SHARING_OK");

        async Task VerifyAccessResizeAsync(bool opening)
        {
            // Isolate the privacy acknowledgement from popup dismissal and previous error feedback.
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.AccessPopup?.IsVisible != true);
            var samples = new List<(double Height, double Opacity, long Time)>();
            var backdrop = _dialogsView.ShareDialog.Dialog.BackdropVersion;
            var allocations = _dialogsView.ShareDialog.Dialog.OpticalAllocations;
            var fadedTogether = false;
            var lockFaded = false;
            var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Frame()
            {
                samples.Add((_dialogsView.ShareDialog.Content.BodyBounds.Height, _dialogsView.ShareDialog.DestinationsPanel.Opacity, System.Diagnostics.Stopwatch.GetTimestamp()));
                fadedTogether |= DestinationsFadingWithTab();
                lockFaded |= _dialogsView.ShareDialog.MixLockOpen.Opacity is > 0 and < 1 && _dialogsView.ShareDialog.MixLockClosed.Opacity is > 0 and < 1;
                if (!_dialogsView.ShareDialog.MixShareLoading && !_dialogsView.ShareDialog.ActionsFade.IsRunning && !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.DestinationsPanel.IsVisible == opening)
                    settled.TrySetResult();
            }
            Frame();
            Window.FrameRendered += Frame;
            try
            {
                transport.MixWriteGate!.SetResult();
                await settled.Task.WaitAsync(TimeSpan.FromSeconds(4), _runtime.Lifetime.Token);
            }
            finally { Window.FrameRendered -= Frame; }

            var start = samples[0].Height;
            var end = samples[^1].Height;
            var direction = opening ? 1 : -1;
            var steps = samples.Zip(samples.Skip(1), (a, b) => direction * (b.Height - a.Height)).ToArray();
            var distinct = samples.Select(f => f.Height).Distinct().Count();
            var finalOpacity = opening ? 1 : 0;
            var late = samples.Where(f => f.Opacity == finalOpacity).Max(f => Math.Abs(end - f.Height));
            var gaps = samples.Zip(samples.Skip(1), (a, b) => System.Diagnostics.Stopwatch.GetElapsedTime(a.Time, b.Time).TotalMilliseconds).Order().ToArray();
            Console.WriteLine($"MIX_ACCESS_RESIZE open={opening} height={start:F1}->{end:F1} sizes={distinct} late={late:F2}dip p95={gaps[(int)((gaps.Length - 1) * .95)]:F2}ms max={gaps[^1]:F2}ms backdrops={_dialogsView.ShareDialog.Dialog.BackdropVersion - backdrop} optical_allocations={_dialogsView.ShareDialog.Dialog.OpticalAllocations - allocations}");
            if (!fadedTogether || !lockFaded || distinct < 4 || direction * (end - start) < 24 ||
                steps.Min() < -1 || late > 2 || _dialogsView.ShareDialog.Dialog.BackdropVersion != backdrop || _dialogsView.ShareDialog.Dialog.OpticalAllocations != allocations)
                throw new InvalidOperationException("Mix access resize reversed, jumped after fading, or rebuilt its glass surface.");
        }
    }

    private void VerifyCollectionArtworkLayout()
    {
        VerifyDetailHeadingCentered(_collection.CollectionPlay, _collection.CollectionTitle, _collection.CollectionMetadataLine);
        foreach (var label in new[] { _collection.CollectionAuthorLabel, _collection.CollectionMeta })
            if (label.FontSize != _track.Details.Author.FontSize || label.FontWeight != _track.Details.Author.FontWeight ||
                label.FontFamily != _track.Details.Author.FontFamily)
                throw new InvalidOperationException("Collection subtitle typography differs from the track subtitle.");
        var cover = _collection.CollectionCover.Bounds;
        var circle = _collection.CollectionStats.Bounds;
        if (_collection.CollectionDuration.IsVisible && (Math.Abs((_collection.CollectionCountLabel.Bounds.Top - _collection.CollectionCount.Bounds.Bottom) -
                (_collection.CollectionDuration.Bounds.Top - _collection.CollectionCountLabel.Bounds.Bottom - 2)) > 1 || _collection.CollectionDuration.Opacity >= _collection.CollectionCountLabel.Opacity))
            throw new InvalidOperationException("The collection duration lost its spacing or secondary contrast.");
        if (Math.Abs(cover.Width - cover.Height) > 1 || cover.Width <= 208 ||
            Math.Abs(circle.Width - 100) > 1 || circle.Width != circle.Height || _collection.CollectionStats.CornerRadius != circle.Width / 2 ||
            circle.Right >= cover.X || Math.Abs(circle.Bottom - cover.Bottom) > 1 ||
            (_collection.CollectionMore.IsVisible ? _collection.CollectionMore : _collection.CollectionMixQueue).Bounds.Right >= circle.X ||
            _collection.CollectionStats.IsHitTestVisible || _collection.CollectionTags.IsVisible && (Math.Abs(_collection.CollectionTags.Bounds.Y - cover.Y) > 1 ||
                Math.Abs(_collection.CollectionTags.Bounds.Right - circle.Right) > 1 || _collection.CollectionTitle.Bounds.Right >= _collection.CollectionTags.Bounds.X ||
                _collection.CollectionTags.Bounds.Width > 169 || _collection.CollectionTags.Bounds.Bottom >= circle.Y))
            throw new InvalidOperationException($"Collection artwork layout: tags={_collection.CollectionTags.Bounds}, cover={cover}, stats={circle}, hero={_collection.CollectionHero.Bounds}");
    }

    private void VerifyMixActionAlignment()
    {
        if (Math.Abs(_collection.CollectionShare.Bounds.X - _collection.CollectionPlay.Bounds.X) > 1 ||
            Math.Abs(_collection.CollectionMixQueue.Bounds.X - _collection.CollectionShare.Bounds.Right - TrackButtons.ActionSpacing) > 1 ||
            Math.Abs(_collection.CollectionMixQueue.Bounds.Y - _collection.CollectionShare.Bounds.Y) > 1)
            throw new InvalidOperationException("Mix bottom actions moved away from the leading edge of the content column.");
    }

    private async Task ProbeMixGlassPerformanceAsync()
    {
        var frames = new List<double>(); var gaps = new List<double>();
        long last = 0, index = -1, openedAt = 0;
        var openings = new List<double>();
        var menuTiming = true;
        var menu = _shellControls.Menus.Entries.Single(value => ReferenceEquals(value.State, _shellControls.ProfileOpen)).Layer;
        void Sample()
        {
            var now = System.Diagnostics.Stopwatch.GetTimestamp();
            var stats = Window.LastFramePerformanceStats;
            if (stats.FrameIndex == index) return;
            index = stats.FrameIndex;
            if (openedAt != 0 && menu.Reveal > 0)
            { openings.Add(System.Diagnostics.Stopwatch.GetElapsedTime(openedAt, now).TotalMilliseconds); openedAt = 0; }
            // Idle time between completed animations isn't a missed frame.
            if (menuTiming && menu.Reveal is <= 0 or >= 1) { last = 0; return; }
            if (last != 0) gaps.Add(System.Diagnostics.Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
            last = now; frames.Add(stats.FrameMs);
        }
        void Report(string phase)
        {
            var times = frames.Order().ToArray(); var intervals = gaps.Order().ToArray();
            Console.WriteLine($"GLASS_PERF {phase}: frames={times.Length}, render_p95={times[(int)((times.Length - 1) * .95)]:F2}ms, render_max={times[^1]:F2}ms, gap_p95={intervals[(int)((intervals.Length - 1) * .95)]:F2}ms, gap_max={intervals[^1]:F2}ms");
            frames.Clear(); gaps.Clear(); last = 0;
        }
        Window.FrameRendered += Sample;
        var mode = _libraryView.State.CollectionMode.Value;
        try
        {
            // Include the first opening and subsequent reversals with no preview
            // readbacks in the timed region.
            for (var i = 0; i < 5; i++)
            {
                openedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                _shellControls.ProfileOpen.Value = true; await Task.Delay(300, _runtime.Lifetime.Token);
                _shellControls.ProfileOpen.Value = false; await Task.Delay(300, _runtime.Lifetime.Token);
            }
            Report("menus");
            Console.WriteLine($"GLASS_PERF menu-first-paint: cold={openings[0]:F2}ms, max={openings.Max():F2}ms");
            menuTiming = false;
            _libraryView.State.CollectionMode.Value = TrackViewMode.Waveform;
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) > 100);
            frames.Clear(); gaps.Clear(); last = 0;
            var motion = _navigation.SmoothScrolls[_shellControls.ShellScroll];
            for (var i = 0; i < 160; i++)
            {
                motion.Scroll(i % 80 < 40 ? 18 : -18);
                await Task.Delay(16, _runtime.Lifetime.Token);
            }
            Report("mix-scroll");
            motion.Stop(); _shellControls.ShellScroll.SetScrollOffsets(0, 0);
        }
        finally { Window.FrameRendered -= Sample; _shellControls.Menus.CloseAll(true); _libraryView.State.CollectionMode.Value = mode; }
    }

}
