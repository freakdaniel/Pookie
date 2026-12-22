using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatWorkspaceAsync(ChatFixtureTransport transport)
    {
        _chat.Page.Composer.Input.Text="";_chat.Page.Composer.SaveDraft();
        _chat.Page.Inbox.TogglePin(transport.Third.Id);
        if(_chat.Page.Inbox.Items[0].Recipient.Id!=transport.Third.Id)throw new InvalidOperationException("Pinned dialog did not move to the front.");
        VisualTree.Visit((FrameworkElement)_chat.Page.Columns.Children[0], element =>
        {
            if (element is Button button && TooltipHints.TextFor(button) is "Избранное" or "Создать папку")
                throw new InvalidOperationException("Saved messages and folders must be hidden from the sidebar.");
        });
        var target = _chat.Page.Data.Messages.Last();
        _chat.Page.Selection.Toggle(target);
        if(!_chat.Page.Selection.Bar.IsVisible||_chat.Page.Selection.Ids.Count!=1)throw new InvalidOperationException("Multiple selection toolbar missing.");
        RouteChatEscape();if(_chat.Page.Selection.Bar.IsVisible)throw new InvalidOperationException("Escape did not close selection.");
        await VerifyChatReplyUiAsync(target);_chat.Page.Composer.Input.Text="Связанный ответ";await _chat.Page.Composer.SendAsync();
        if(_chat.Page.Composer.Reply!=null||!_chat.Page.Data.Messages.Any(m=>ChatProtocol.Project(m,42,90).Reply?.MessageId==target.Id))throw new InvalidOperationException("Reply was not confirmed and projected through the outbox.");
        var shortReply=_chat.Page.Data.Messages.Last(m=>ChatProtocol.Project(m,42,90).Reply?.MessageId==target.Id);
        if(!ChatEnvelopeHosting.IsReference(shortReply.Body) || shortReply.Body.Length>36 || shortReply.ClientContent==null)
            throw new InvalidOperationException("Reply leaked its inline payload into the SoundCloud transport.");
        await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && _chat.Page.Messages.Rows.Any(row => row.Bound && row.Quote.IsVisible && row.Quote.Title.Length > 0));
        await WaitForLoginFrameAsync(); CaptureUiPreview("chats-reply-message");
        await VerifyChatFooterUiAsync(target);
        var visibleCount=_chat.Page.Messages.Items.Count;await _chat.Page.Composer.ReactAsync(target,"🔥");
        if(_chat.Page.Messages.Items.Count!=visibleCount||_chat.Page.Data.Reactions.GetValueOrDefault(target.Id)?.GetValueOrDefault(42)!="🔥")throw new InvalidOperationException("Reaction became a text bubble or was not projected.");
        await _chat.Page.Composer.ReactAsync(target,"🔥");if(_chat.Page.Data.Reactions.GetValueOrDefault(target.Id)?.ContainsKey(42)==true)throw new InvalidOperationException("Second reaction did not remove own emoji.");
        if(_chat.Page.Data.Messages.Where(m=>ChatProtocol.Project(m,42,90).IsReaction).Any(m=>!ChatEnvelopeHosting.IsReference(m.Body) || m.Body.Length>36))
            throw new InvalidOperationException("Reaction leaked its inline payload into the SoundCloud transport.");
        var avatarBeforeSearch = _identity.User!.AvatarUrl;
        const string cachedAvatarUrl = "https://i1.sndcdn.com/search-avatar-fixture.jpg";
        var cachedAvatar = ImageSource.FromBgraPixels(1,1,[220,140,80,255],hasAlpha:false);
        _identity.User = _identity.User with { AvatarUrl = cachedAvatarUrl }; _artwork.Loader.ArtworkRequests[cachedAvatarUrl] = Task.FromResult<ImageSource?>(cachedAvatar);
        // Same own-author path as a thread result, before the result enters a visual tree.
        _chat.Page.Search.OpenThread();
        var detachedResult = _chat.Page.Search.BuildResult(new(90,new("cached-avatar-test",42,"Аватар",DateTimeOffset.UtcNow)),()=>{});
        if (detachedResult.FindVisualChild<Image>() is not Image { Source: var avatar } || !ReferenceEquals(avatar,cachedAvatar))
            throw new InvalidOperationException("Synchronously cached search avatar was discarded before attachment.");
        _identity.User = _identity.User with { AvatarUrl = avatarBeforeSearch };
        // Automatic timeline paging may already have indexed the older page.
        // Establish the cold-search fixture explicitly, retaining current local
        // replies/reactions but requiring this page to be fetched and indexed.
        await _chat.Page.Data.History!.ClearAsync();
        await _chat.Page.Data.History.SaveDialogsAsync(_chat.Page.Data.Conversations);
        await _chat.Page.Data.History.SavePageAsync(42,90,new(_chat.Page.Data.Messages.Where(message=>!message.Body.StartsWith("Старое сообщение ",StringComparison.Ordinal)).ToArray(),
            "https://api-v2.soundcloud.com/users/42/conversations/90/messages?older=1"));
        transport.DelayThread = true; transport.ThreadReady = null;
        _chat.Page.Search.OpenThread(); _chat.Page.Search.MessageSearch.Text="Связанный"; await _chat.Page.Search.SearchMessagesAsync();
        await WaitForLikedLayoutAsync(() => _chat.Page.Search.ThreadSearchPopup.ActualHeight > 50 && _chat.Page.Search.CountLabel.ActualWidth > 0 && _chat.Page.Search.ThreadSearchResults.Children.OfType<Button>().FirstOrDefault() is { ActualWidth: > 100, ActualHeight: > 0 } && !_chat.Page.Search.ThreadSearchResults.IsMeasureDirty && !_chat.Page.Search.ThreadSearchResults.IsArrangeDirty && !_chat.Page.Search.ThreadSearchPopup.Animating && !_chat.Page.Search.SearchResultsTransition.Animating);
        await WaitForLoginFrameAsync();
        if(_chat.Page.Search.Hits.Length==0||!_chat.Page.Search.ThreadSearchOpen||_chat.Page.Columns.DetailsOpen)
            throw new InvalidOperationException("Thread search did not show local FTS results below the header.");
        var expandedSearchHeight = _chat.Page.Search.ThreadSearchPopup.ActualHeight;
        var searchHeights = new List<double>(); var searchContentVanished = false;
        void SampleSearchReveal()
        {
            searchHeights.Add(_chat.Page.Search.ThreadSearchPopup.ActualHeight);
            if (_chat.Page.Search.ThreadSearchPopup.ActualHeight > 50 && _chat.Page.Search.ThreadSearchResults.ActualHeight < 1)
                searchContentVanished = true;
        }
        Window.FrameRendered += SampleSearchReveal; _chat.Page.Search.ThreadSearchPopup.Expanded = false;
        await WaitForLikedLayoutAsync(() => !_chat.Page.Search.ThreadSearchPopup.Animating && _chat.Page.Search.ThreadSearchPopup.ActualHeight < 41);
        Window.FrameRendered -= SampleSearchReveal;
        if (!searchHeights.Any(h => h > 41 && h < expandedSearchHeight - 1))
            throw new InvalidOperationException($"Search results collapse without intermediate animation frames: start={expandedSearchHeight}, frames={string.Join(",",searchHeights)}.");
        if (searchContentVanished) throw new InvalidOperationException("Search contents disappear before the collapsing surface.");
        _chat.Page.Search.ThreadSearchPopup.Expanded = true;
        await WaitForLikedLayoutAsync(() => !_chat.Page.Search.ThreadSearchPopup.Animating && _chat.Page.Search.ThreadSearchPopup.ActualHeight > 50);
        CaptureUiPreview("chats-inline-search");
        await WaitForLikedLayoutAsync(() => transport.ThreadReady != null);
        transport.ThreadReady!.TrySetResult(); await WaitForLikedLayoutAsync(() => !_chat.Page.Search.HistoryLoading);
        _chat.Page.Search.MessageSearch.Text = "Старое"; await _chat.Page.Search.SearchMessagesAsync();
        if (_chat.Page.Search.Hits.Length != 5) throw new InvalidOperationException("Default search did not automatically index older server pages.");
        _chat.Page.Search.MessageSearch.Text = "Связанный"; await _chat.Page.Search.SearchMessagesAsync();
        await _chat.Page.Search.OpenHitAsync(0);
        if (!_chat.Page.Search.ThreadSearchOpen || _chat.Page.Search.ThreadSearchPopup.Expanded || !_chat.Page.Search.CountLabel.Text.Contains('/'))
            throw new InvalidOperationException("Search navigation lost its query or result counter.");
        await _chat.Page.Data.History!.SavePageAsync(42,90,new([],"https://api-v2.soundcloud.com/users/42/conversations/90/messages?older=2"));
        transport.DelayThread=true;transport.ThreadReady=null;
        _chat.Page.Search.MessageSearch.Text="Отменяемый";await _chat.Page.Search.SearchMessagesAsync();
        await WaitForLikedLayoutAsync(()=>transport.ThreadReady!=null);
        _chat.Page.Search.CancelScan();await WaitForLikedLayoutAsync(()=>!_chat.Page.Search.HistoryLoading);
        _chat.Page.Search.CloseThread();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Search.SidebarTransition.Animating);
        var sidebarOpacities = new List<double>();
        var backWidths = new List<double>();
        void SampleSidebarReveal()
        {
            sidebarOpacities.Add(_chat.Page.Search.SidebarSearch.Opacity);
            backWidths.Add(_chat.Page.Search.SidebarBackSlot.ActualWidth);
        }
        Window.FrameRendered += SampleSidebarReveal; RouteWaveformClick(SettingsCenter(_chat.Page.Search.Field));
        await WaitForLikedLayoutAsync(() => _chat.Page.Search.SidebarSearching && !_chat.Page.Search.SidebarTransition.Animating);
        Window.FrameRendered -= SampleSidebarReveal;
        if (!DesktopMotion.PrefersReducedMotion() && !backWidths.Any(w => w > 0 && w < 46))
            throw new InvalidOperationException("The search field snapped to its narrow width.");
        if (!sidebarOpacities.Any(o => o > .01 && o < .99) || _chat.Page.Search.SidebarBack.Bounds.Right >= _chat.Page.Search.Field.Bounds.X)
            throw new InvalidOperationException("Focusing sidebar search did not animate its content or keep the back button outside the field.");
        await WaitForLikedLayoutAsync(() => _chat.Page.Search.SearchLanding.IsVisible && _chat.Page.Search.SearchLanding.FindVisualChild<Image>() is Image { ActualHeight: > 0 });
        await WaitForLoginFrameAsync(); CaptureUiPreview("chats-search-recent");
        _chat.Page.Search.OpenGlobal(); _chat.Page.Search.Field.Text="Связанный"; await _chat.Page.Search.SearchSidebarAsync();
        if (!_chat.Page.Search.GlobalSearchFrame.IsVisible || !_chat.Page.Search.GlobalSearchResults.Children.OfType<Button>().Any() || _chat.Page.Columns.DetailsOpen)
            throw new InvalidOperationException("Global message search did not stay in the left sidebar.");
        await WaitForLikedLayoutAsync(() => _chat.Page.Search.GlobalSearchResults.Children.OfType<Button>().FirstOrDefault() is { ActualWidth: > 100, ActualHeight: > 0 } && !_chat.Page.Search.GlobalSearchResults.IsMeasureDirty && !_chat.Page.Search.GlobalSearchResults.IsArrangeDirty && !_chat.Page.Search.GlobalResultsTransition.Animating && !_chat.Page.Search.SidebarTransition.Animating);
        await WaitForLikedLayoutAsync(() => _chat.Page.Messages.Rows.Where(r=>r.Bound).All(r=>r.Root.Background.A==0));
        await WaitForLoginFrameAsync(); CaptureUiPreview("chats-global-search");
        RouteWaveformClick(SettingsCenter(_chat.Page.Search.GlobalSearchClear));
        await WaitForLikedLayoutAsync(() => _chat.Page.Search.Field.Text.Length==0 && _chat.Page.Search.SearchLanding.IsVisible);
        if (!_chat.Page.Search.SidebarSearching || _chat.Page.Search.GlobalSearchFrame.IsVisible) throw new InvalidOperationException("Clearing the query exited search instead of showing recent contacts.");
        _chat.Page.Search.CloseGlobal(); await _chat.Page.Search.SearchSidebarAsync();
        var avatarPixels = new byte[96 * 96 * 4];
        for (var y = 0; y < 96; y++)
        for (var x = 0; x < 96; x++)
        {
            var pixel = (y * 96 + x) * 4;
            avatarPixels[pixel] = (byte)(x < 48 ? 180 : 35);
            avatarPixels[pixel + 1] = (byte)(y < 48 ? 70 : 180);
            avatarPixels[pixel + 2] = (byte)(x < 48 ? 60 : 230);
            avatarPixels[pixel + 3] = 255;
        }
        var avatarSource = ImageSource.FromBgraPixels(96, 96, avatarPixels, hasAlpha: false);
        _chat.Page.Identity.Avatar.Source = avatarSource;
        _chat.Page.Composer.Input.Text = ""; _chat.Page.Composer.Refresh();
        var wideWidth = VerificationWindowWidth(1840);
        Window.WindowSize=WindowSize.Resizable(wideWidth,900,minWidth:760,minHeight:600);
        await WaitForLikedLayoutAsync(()=>Math.Abs(Window.ClientSize.Width-wideWidth)<1&&_chat.Page.Columns.ActualWidth>1300&&!_chat.Page.Columns.IsArrangeDirty&&!_chat.Page.Info.Card.IsVisible);
        if (_chat.Page.Columns.Children[1] is not ChatStage stage || stage.Children.Count != 1 || ChatBubbleRow.ChatOutgoingColor.B <= ChatBubbleRow.ChatOutgoingColor.R)
            throw new InvalidOperationException("The conversation still has a wallpaper or lost the blue outgoing-message palette.");
        CaptureUiPreview("chats-neutral-wide");
        VerifyChatScrollColumn();
        // Activation can legitimately refresh the selected peer from transport.
        // Keep the fixture's server identity consistent with its cached avatar.
        transport.Other = transport.Other with { AvatarUrl = cachedAvatarUrl };
        await _chat.Page.Data.RefreshAsync();
        _chat.Page.Data.Recipient = _chat.Page.Data.Recipient! with { AvatarUrl = cachedAvatarUrl };
        foreach(var requestedWidth in new[]{2560,1920,1480,1440,1000,780})
        {
            var width = VerificationWindowWidth(requestedWidth);
            Window.WindowSize=WindowSize.Resizable(width,900,minWidth:760,minHeight:600);
            await WaitForLikedLayoutAsync(() => Math.Abs(Window.ClientSize.Width-width)<1 && Math.Abs(_chat.Page.Columns.ActualWidth-(width-32))<1 && !_chat.Page.Columns.IsArrangeDirty && !_chat.Page.Columns.Animating);
            VerifyChatReferenceGeometry(detailsOpen: false);
            var beforeWidth = ((FrameworkElement)_chat.Page.Columns.Children[1]).ActualWidth;
            var beforeCenter = _chat.Page.Composer.Card.Bounds.X + _chat.Page.Composer.Card.ActualWidth / 2;
            var motionFrames = new List<double>();
            void SampleMotion() => motionFrames.Add(((FrameworkElement)_chat.Page.Columns.Children[1]).ActualWidth);
            Window.FrameRendered += SampleMotion;
            _chat.Page.Info.Open();
            await WaitForLikedLayoutAsync(()=>Math.Abs(Window.ClientSize.Width-width)<1&&Math.Abs(_chat.Page.Columns.ActualWidth-(width-32))<1&&!_chat.Page.Columns.IsMeasureDirty&&!_chat.Page.Columns.IsArrangeDirty&&!_chat.Page.Columns.Animating&&_chat.Page.Info.Card.Opacity>.99 && !_chat.Page.Search.HistoryLoading);
            Window.FrameRendered -= SampleMotion;
            VerifyChatScrollColumn();
            VerifyChatReferenceGeometry(detailsOpen: true);
            try { await WaitForLikedLayoutAsync(() => _chat.Page.Info.ProfileBackdrop.Target != new PlayerPalette(PopupAppearance.Surface,PopupAppearance.Surface,PopupAppearance.Surface) && !_chat.Page.Info.ProfileBackdrop.Animating); }
            catch (Exception error)
            {
                throw new InvalidOperationException($"Profile palette at {width}: target={_chat.Page.Info.ProfileBackdrop.Target}, animating={_chat.Page.Info.ProfileBackdrop.Animating}, details={_chat.Page.Columns.DetailsOpen}, samePeer={_chat.Page.Info.PeerId == _chat.Page.Data.Recipient?.Id}, fixtureAvatar={_chat.Page.Data.Recipient?.AvatarUrl == cachedAvatarUrl}, cached={ReferenceEquals(await _artwork.Loader.SharedArtworkAsync(cachedAvatarUrl), cachedAvatar)}, active={Window.IsActive}.", error);
            }
            if (_chat.Page.Columns.Children[0] is not GlassCard inboxCard || inboxCard.Background != _chat.Page.Identity.Card.Background || _chat.Page.Info.Card.Background != _chat.Page.Composer.Card.Background)
                throw new InvalidOperationException("Chat side panels do not share the header and composer glass surface.");
            if (Math.Abs(_chat.Page.Info.Card.Bounds.Bottom - _chat.Page.Composer.Card.Bounds.Bottom) > 1 / Window.DpiScale ||
                inboxCard.IsVisible && Math.Abs(inboxCard.Bounds.Bottom - _chat.Page.Composer.Card.Bounds.Bottom) > 1 / Window.DpiScale)
                throw new InvalidOperationException("Chat side panels lost the composer bottom inset.");
            var shouldDock=width>=1480;
            var afterWidth = ((FrameworkElement)_chat.Page.Columns.Children[1]).ActualWidth;
            var centerShift = beforeCenter - _chat.Page.Composer.Card.Bounds.X - _chat.Page.Composer.Card.ActualWidth / 2;
            if (Math.Abs(centerShift - (shouldDock ? 188 : 0)) > 2 / Window.DpiScale ||
                Math.Abs(beforeWidth - afterWidth - (shouldDock ? 360 : 0)) > 2 / Window.DpiScale)
                throw new InvalidOperationException($"Drawer changed the reference geometry at {width}: center shift={centerShift}, viewport shrink={beforeWidth-afterWidth}.");
            if (shouldDock && !motionFrames.Any(w => w > afterWidth + 2 && w < beforeWidth - 2))
                throw new InvalidOperationException("The conversation snapped to its final width instead of animating with the information panel.");
            if (!shouldDock && _chat.Page.Columns.Children[2] is Border outsideClickLayer &&
                (outsideClickLayer.Background != Color.Transparent || !outsideClickLayer.IsHitTestVisible ||
                 outsideClickLayer.Bounds.X < ((FrameworkElement)_chat.Page.Columns.Children[1]).Bounds.X - 1))
                throw new InvalidOperationException("The compact information panel must dismiss on an invisible layer confined to the conversation.");
            if(shouldDock&&(_chat.Page.Identity.Options.Bounds.Right>_chat.Page.Info.Card.Bounds.X-15||_chat.Page.Composer.Card.Bounds.Right>_chat.Page.Info.Card.Bounds.X-15))throw new InvalidOperationException("Docked details overlap conversation.");
            CaptureUiPreview("chats-workspace-"+width);
            if (requestedWidth == 1920)
            {
                await VerifyChatProfileGradientAsync();
                _chat.Page.Search.OpenThread(); _chat.Page.Search.MessageSearch.Text = "Связанный"; await _chat.Page.Search.SearchMessagesAsync();
                await WaitForLikedLayoutAsync(() => !_chat.Page.Search.ThreadSearchPopup.Animating && !_chat.Page.Search.SearchResultsTransition.Animating);
                if (!_chat.Page.Columns.DetailsOpen || !_chat.Page.Info.Card.IsVisible || _chat.Page.Search.Hits.Length == 0)
                    throw new InvalidOperationException("Opening thread search closed the information panel.");
                CaptureUiPreview("chats-search-with-info");
                await _chat.Page.Search.OpenHitAsync(0);
                if (!_chat.Page.Columns.DetailsOpen) throw new InvalidOperationException("Jumping to a thread search result closed the information panel.");
                _chat.Page.Search.CloseThread();
            }
            var close = _chat.Page.Info.Card.FindVisualChild<Button>() as Button ?? throw new InvalidOperationException("Details close button missing.");
            RouteWaveformPointer(SettingsCenter(close)); await Task.Delay(250);
            if (_chat.Page.Info.Card.HoverEnabled) throw new InvalidOperationException("The drawer animates a full-panel glass reflection when the pointer leaves its close button.");
            var viewer = (ScrollViewer)_chat.Page.Messages.Control.FindVisualChild<ScrollViewer>()!;
            var anchor = _chat.Page.Messages.Rows.Where(row => row.Bound && row.Message != null && row.Root.Bounds.Bottom > viewer.Bounds.Y+1 && row.Root.Bounds.Y < viewer.Bounds.Bottom)
                .OrderBy(row => row.Root.Bounds.Y).First();
            var anchorId = anchor.Message!.Id; var anchorY = anchor.Root.Bounds.Y-viewer.Bounds.Y;
            var closeSamples = new List<(double Reveal,int Passes)>();
            void SampleClose() => closeSamples.Add((_chat.Page.Columns.Reveal,_chat.Page.Scroll.State.RestorePasses));
            Window.FrameRendered += SampleClose;
            if (requestedWidth == 1920) RouteWaveformClick(SettingsCenter(close)); else RouteChatEscape();
            if(_chat.Page.Columns.DetailsOpen)throw new InvalidOperationException("Closing attachments did not start.");
            await WaitForLikedLayoutAsync(() => !_chat.Page.Columns.Animating && !_chat.Page.Info.Card.IsVisible && _chat.Page.Scroll.State.RestoreOffset == null);
            Window.FrameRendered -= SampleClose;
            VerifyChatReferenceGeometry(detailsOpen: false);
            if (!closeSamples.Any(sample => sample.Reveal > .01 && sample.Reveal < .99) || closeSamples.Zip(closeSamples.Skip(1)).Any(pair => pair.Second.Reveal > pair.First.Reveal+.001))
                throw new InvalidOperationException("Closing details snapped or reversed instead of sliding through intermediate frames.");
            // This fixture keeps the reading width unchanged. Ordinary window
            // and header-capture paints must not each run the full eight-pass
            // cold-restore loop just because a drawer is still animating.
            if (closeSamples.Zip(closeSamples.Skip(1)).Any(pair => pair.Second.Reveal is > .05 and < .95 && pair.Second.Passes-pair.First.Passes > 8))
                throw new InvalidOperationException("Closing details repeats the full history-restoration loop on every animation frame.");
            var closedAnchor = _chat.Page.Messages.Rows.FirstOrDefault(row => row.Bound && row.Message?.Id == anchorId);
            if (closedAnchor == null || Math.Abs(closedAnchor.Root.Bounds.Y-viewer.Bounds.Y-anchorY) > 2/Window.DpiScale)
                throw new InvalidOperationException("Closing details displaced the visible history anchor.");
        }
        // Returning to an ordinary page must restore its own content limit,
        // including when no native window resize accompanies navigation.
        wideWidth = VerificationWindowWidth(2560);
        Window.WindowSize=WindowSize.Resizable(wideWidth,900,minWidth:760,minHeight:600);
        await WaitForLikedLayoutAsync(() => Math.Abs(_chat.Page.Columns.ActualWidth-(wideWidth-32))<1);
        _navigation.PageCoordinator.Begin(new(Page.Home));
        await WaitForLikedLayoutAsync(() => Math.Abs(_shellControls.ContentFrame.ActualWidth-1440)<1 && _shellControls.ContentFrame.Padding.Left==36);
        _navigation.PageCoordinator.Begin(new(Page.Chats));
        await WaitForLikedLayoutAsync(() => Math.Abs(_chat.Page.Columns.ActualWidth-(wideWidth-32))<1 && !_chat.Page.Columns.IsArrangeDirty);
        VerifyChatReferenceGeometry(detailsOpen: false);
        Console.WriteLine("UI_CHAT_WIDE_LAYOUT_OK: full-width page, 360px sidebars, shared 696px column, 188px dock shift, overlay below 1480px, outer scrollbar and restored page limits");
        Window.WindowSize=WindowSize.Resizable(1280,900,minWidth:760,minHeight:600);
        var nativeDpi=Window.Dpi;
        try
        {
            foreach(var dpi in new uint[]{96,110,144,192})
            {
                typeof(Window).GetMethod("SetDpi",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(Window,[dpi]);
                Window.PerformLayout();await WaitForLoginFrameAsync();
                if(_chat.Page.Identity.Card.ActualWidth>696+1/Window.DpiScale||_chat.Page.Composer.Card.ActualWidth>696+1/Window.DpiScale||Math.Abs(_chat.Page.Identity.Card.ActualWidth-_chat.Page.Composer.Card.ActualWidth)>1/Window.DpiScale||Math.Abs(_chat.Page.Columns.Bounds.Bottom-_chat.Page.Composer.Card.Bounds.Bottom-16)>2/Window.DpiScale)
                    throw new InvalidOperationException("Chat column or composer inset failed at DPI "+dpi+$": header={_chat.Page.Identity.Card.ActualWidth}, composer={_chat.Page.Composer.Card.ActualWidth}, gap={_chat.Page.Columns.Bounds.Bottom-_chat.Page.Composer.Card.Bounds.Bottom}");
                if (_chat.Page.Composer.SendButton.Content is not FrameworkElement glyph || Math.Abs(glyph.Bounds.X + glyph.ActualWidth / 2 - _chat.Page.Composer.SendButton.Bounds.X - _chat.Page.Composer.SendButton.ActualWidth / 2) > 1 / Window.DpiScale ||
                    Math.Abs(glyph.Bounds.Y + glyph.ActualHeight / 2 - _chat.Page.Composer.SendButton.Bounds.Y - _chat.Page.Composer.SendButton.ActualHeight / 2) > 1 / Window.DpiScale)
                    throw new InvalidOperationException("Dynamic microphone glyph lost its button alignment at DPI " + dpi);
                CaptureUiPreview("chats-dpi-"+dpi);
            }
        }
        finally{typeof(Window).GetMethod("SetDpi",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(Window,[nativeDpi]);}
        const string mediaTrackUrl = "https://soundcloud.com/fixture/track", mediaPlaylistUrl = "https://soundcloud.com/fixture/sets/list";
        _chat.Page.Music.Remember(mediaTrackUrl, Pookie.SoundCloud.LibraryItem.FromTrack(new Pookie.SoundCloud.SoundCloudTrack { Id = 101, Title = "Трек из переписки", Duration = 120000 }));
        _chat.Page.Music.Remember(mediaPlaylistUrl, new("playlist:102", "Подборка из переписки", "", null,
            Playlist: new Pookie.SoundCloud.SoundCloudPlaylist { Id = 102, Title = "Подборка из переписки", TrackCount = 2 }));
        await _chat.Page.Data.History!.SavePageAsync(42, 90, new([
            new("media-library-track", 90, mediaTrackUrl, DateTimeOffset.UtcNow.AddHours(-2)),
            new("media-library-playlist", 90, mediaPlaylistUrl, DateTimeOffset.UtcNow.AddHours(-2))], null));
        _chat.Page.Info.Open(); await _chat.Page.Info.RenderAsync(ChatInfoTab.Music);
        var libraryTracks = _rowState.CompactTrackRows.Where(row => _chat.Page.Info.Library!.Children.Contains(row.Root)).ToArray();
        var playlistShown = false;
        VisualTree.Visit(_chat.Page.Info.Library!, element => { if (element is TextBlock { Text: "Плейлист" }) playlistShown = true; });
        if (libraryTracks.Length != 1 || libraryTracks[0].Track?.Id != 101 || !playlistShown)
            throw new InvalidOperationException("Media library rendered a playlist as an unknown zero-duration track.");
        await WaitForLikedLayoutAsync(() => _chat.Page.Info.Card.Opacity > .99);
        CaptureUiPreview("chats-media-library-types");
        await WaitForLikedLayoutAsync(() => !_chat.Page.Info.MediaTransition.Animating && _chat.Page.Info.MediaPill is { Animating: false });
        if (_chat.Page.Info.MediaPill!.Parent is not GlassCard) throw new InvalidOperationException("The media tabs lost their glass surface.");
        await VerifyTabHoverFadeAsync(_chat.Page.Info.MediaPill.Children.OfType<Button>().ElementAt(1));
        var startPill = _chat.Page.Info.MediaPill.SelectionBounds.X; var pillFrames = new List<double>();
        void SamplePill() => pillFrames.Add(_chat.Page.Info.MediaPill.SelectionBounds.X);
        Window.FrameRendered += SamplePill;
        RouteWaveformClick(SettingsCenter(_chat.Page.Info.MediaPill.Children.OfType<Button>().ElementAt(1)));
        await WaitForLikedLayoutAsync(() => _chat.Page.Info.ActiveTab == ChatInfoTab.Photos && !_chat.Page.Info.MediaPill.Animating && !_chat.Page.Info.MediaTransition.Animating);
        Window.FrameRendered -= SamplePill;
        var endPill = _chat.Page.Info.MediaPill.SelectionBounds.X;
        if (!pillFrames.Any(x => x > startPill + .5 && x < endPill - .5))
            throw new InvalidOperationException("The media-tab pill snapped instead of moving through intermediate positions.");
        var generationBeforeActiveClick = _chat.Page.Info.Generation;
        var selectedTab = _chat.Page.Info.MediaPill.Children.OfType<Button>().ElementAt(1);
        RouteWaveformClick(SettingsCenter(selectedTab));
        if (_chat.Page.Info.Generation != generationBeforeActiveClick || selectedTab.IsHitTestVisible || selectedTab.Background.A != 0)
            throw new InvalidOperationException("Active media pill accepts input or draws a hover surface.");
        CaptureUiPreview("chats-sidebar-photo-pill");
        await VerifyChatLibraryPreviewsAsync(); _chat.Page.Info.Close();
        _chat.Page.Voice.Factory=_=>throw new InvalidOperationException("Synthetic unavailable microphone");
        await _chat.Page.Voice.ContinueAsync();
        if(_chat.Page.Voice.Recorder!=null||_chat.Page.Voice.AudioActive||_chat.Page.Voice.Busy||!_chat.Page.ThreadStatus.Value.Contains("микрофон"))throw new InvalidOperationException("Capture failure left a microphone session or music suspension behind.");
        _chat.Page.ThreadStatus.Value="";
        _chat.Page.Voice.Factory=_=>new SyntheticChatRecorder();
        var voiceFrames = new List<(double Amount,double Text,double Voice)>();
        void SampleVoiceMode() => voiceFrames.Add((_chat.Page.Composer.Layout.VoiceAmount,_chat.Page.Composer.Input.Opacity,_chat.Page.Voice.Bar.Opacity));
        Window.FrameRendered += SampleVoiceMode;
        await _chat.Page.Voice.ContinueAsync();if(_chat.Page.Voice.Recorder is not {Recording:true}||!_chat.Page.Voice.Bar.IsVisible)throw new InvalidOperationException("Synthetic recorder did not start.");
        await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && !_chat.Page.Composer.Layout.IsChangingMode && _chat.Page.Composer.Layout.VoiceAmount>.99 && _chat.Page.Voice.Bar.ActualWidth > 100 && !_chat.Page.Columns.Animating);
        Window.FrameRendered -= SampleVoiceMode;
        if (!voiceFrames.Any(frame=>frame.Amount>.02 && frame.Amount<.98 && frame.Text>.02 && frame.Voice>.02))
            throw new InvalidOperationException("Starting voice capture snapped the editor instead of cross-fading both surfaces: " +
                string.Join("; ", voiceFrames.Select(frame => $"{frame.Amount:F3}/{frame.Text:F3}/{frame.Voice:F3}")));
        if (_chat.Page.Voice.Bar.Bounds.Y < _chat.Page.Composer.Card.Bounds.Y || _chat.Page.Voice.Bar.Bounds.Bottom > _chat.Page.Composer.Card.Bounds.Bottom || _chat.Page.Composer.Input.IsVisible)
            throw new InvalidOperationException("Voice recording is not integrated into the composer surface.");
        CaptureUiPreview("chats-synthetic-recording");
        var synthetic = (SyntheticChatRecorder)_chat.Page.Voice.Recorder;
        var beforePeak = _chat.Page.Voice.Wave.LastLiveFrame;
        var livePositions = new List<double>();
        void SampleLivePosition() => livePositions.Add(_chat.Page.Voice.Wave.LivePosition);
        Window.FrameRendered += SampleLivePosition;
        synthetic.AppendLevel(.005f,2);
        await WaitForLikedLayoutAsync(()=>_chat.Page.Voice.Wave.IsLive && _chat.Page.Voice.Wave.LastLiveFrame >= beforePeak+2);
        synthetic.AppendLevel(.7f,4);
        await WaitForLikedLayoutAsync(()=>_chat.Page.Voice.Wave.LastLiveFrame >= beforePeak+6);
        if (_chat.Page.Voice.Wave.LiveFrameCount<6) throw new InvalidOperationException("Live PCM did not reach the recording waveform.");
        await WaitForLikedLayoutAsync(()=>!_chat.Page.Voice.Wave.IsScrolling);
        Window.FrameRendered -= SampleLivePosition;
        if (livePositions.Count<3 || livePositions.Zip(livePositions.Skip(1)).Any(pair=>pair.Second<pair.First-.00001) || !livePositions.Any(p=>Math.Abs(p-Math.Round(p))>.05))
            throw new InvalidOperationException("Live voice bars moved backwards or advanced only in whole capture packets.");
        await WaitForLoginFrameAsync();
        if (_chat.Page.Voice.Wave.Bounds.Right > _chat.Page.Voice.Time.Bounds.X-4)
            throw new InvalidOperationException($"The live waveform overlaps its timer: wave={_chat.Page.Voice.Wave.Bounds}, timer={_chat.Page.Voice.Time.Bounds}.");
        CaptureUiPreview("chats-live-voice-wave");
        _chat.Page.Voice.Recorder.Pause(); var pausedFrame=_chat.Page.Voice.Wave.LastLiveFrame;
        synthetic.AppendLevel(1,3); await Task.Delay(100);
        if (_chat.Page.Voice.Wave.LastLiveFrame!=pausedFrame) throw new InvalidOperationException("Paused capture kept advancing its live waveform.");
        _chat.Page.Voice.Refresh();await _chat.Page.Voice.Recorder.ResumeAsync();
        synthetic.FinishReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishingVoice=_chat.Page.Voice.StopAsync();await Task.Delay(180);
        if (!_chat.Page.Voice.Bar.IsVisible || _chat.Page.Composer.Layout.VoiceAmount<.99 || _chat.Page.Composer.Input.IsVisible)
            throw new InvalidOperationException("Encoding a stopped recording flashed the text editor before its preview.");
        synthetic.FinishReady.TrySetResult();await finishingVoice;
        if(_chat.Page.Voice.Draft==null||!File.Exists(_chat.Page.Voice.Draft.Path))throw new InvalidOperationException("Voice draft was not saved.");
        await WaitForLikedLayoutAsync(()=>!_chat.Page.Voice.Wave.IsLive && _chat.Page.Voice.Wave.PeakCount>0 && _chat.Page.Voice.Wave.ActualWidth>100);
        await WaitForLoginFrameAsync();CaptureUiPreview("chats-paused-voice-wave");
        var progressFrames = new List<double>();
        void SampleVoiceProgress() => progressFrames.Add(_chat.Page.Voice.Wave.DisplayedProgress);
        Window.FrameRendered += SampleVoiceProgress;
        _chat.Page.Voice.Wave.Progress = .82;
        await WaitForLikedLayoutAsync(() => !_chat.Page.Voice.Wave.ProgressAnimating);
        Window.FrameRendered -= SampleVoiceProgress;
        if (!progressFrames.Any(p => p > .02 && p < .8) || Math.Abs(_chat.Page.Voice.Wave.DisplayedProgress-.82)>.001)
            throw new InvalidOperationException("Stopped voice preview jumped to its new waveform position.");
        progressFrames.Clear(); Window.FrameRendered += SampleVoiceProgress;
        _chat.Page.Voice.Wave.Progress = .2;
        await WaitForLikedLayoutAsync(() => !_chat.Page.Voice.Wave.ProgressAnimating);
        Window.FrameRendered -= SampleVoiceProgress;
        if (!progressFrames.Any(p => p > .22 && p < .8) || Math.Abs(_chat.Page.Voice.Wave.DisplayedProgress-.2)>.001)
            throw new InvalidOperationException("Backward voice seek did not animate to its paused position.");
        CaptureUiPreview("chats-paused-voice-progress");
        var draftPath=_chat.Page.Voice.Draft.Path;_chat.Page.Composer.SaveDraft();
        if(new ChatWorkspaceStore(_runtime.DataPaths,42).Load().Drafts?.GetValueOrDefault(90)?.Voice?.Path!=draftPath)throw new InvalidOperationException("Voice draft was not durable across a fresh store.");
        await _chat.Page.Data.SelectAsync(transport.Third);await _chat.Page.Data.SelectAsync(transport.Other);
        if(_chat.Page.Voice.Draft?.Path!=draftPath)throw new InvalidOperationException("Changing dialog lost voice draft.");
        await WaitForLikedLayoutAsync(()=>!_chat.Page.Composer.Layout.IsChangingMode);
        voiceFrames.Clear();Window.FrameRendered+=SampleVoiceMode;
        await _chat.Page.Voice.DeleteAsync();if(File.Exists(draftPath))throw new InvalidOperationException("Deleting recording left private draft file.");
        await WaitForLikedLayoutAsync(()=>!_chat.Page.Composer.Layout.IsChangingMode && !_chat.Page.Voice.Bar.IsVisible);
        Window.FrameRendered-=SampleVoiceMode;
        if (!voiceFrames.Any(frame=>frame.Amount>.02 && frame.Amount<.98 && frame.Text>.02 && frame.Voice>.02))
            throw new InvalidOperationException("Discarding voice capture did not fade back to the editor.");
        _chat.Page.Composer.ReplyTo(target);await _chat.Page.Voice.ContinueAsync();await _chat.Page.Voice.StopAsync();await _chat.Page.Composer.SendAsync();
        await WaitForLikedLayoutAsync(()=>_chat.Page.Messages.Rows.Any(r=>r.Bound&&r.Attachments.FindVisualChild<ChatVoiceCard>() is ChatVoiceCard {ActualHeight:>0}&&!r.Content.IsResizing&&r.Motion.Opacity>.99));
        var voiceMessage=_chat.Page.Data.Messages.Last(m=>ChatMediaReference.Parse(m.Body)!=null);
        var voiceRow = _chat.Page.Messages.Rows.Single(r=>r.Bound && r.Message?.Id == voiceMessage.Id);
        var voiceCard = (ChatVoiceCard)voiceRow.Attachments.FindVisualChild<ChatVoiceCard>()!;
        if (voiceCard.FindVisualChild<Button>() is not Button { StyleName: TrackButtons.Glass } ||
            voiceCard.DurationLabel.Foreground is not { R: 255, G: 255, B: 255, A: < 255 })
            throw new InvalidOperationException("Voice message lost its glass playback button or translucent white duration.");
        if (Math.Abs(voiceRow.Time.Bounds.Bottom-voiceCard.DurationLabel.Bounds.Bottom)>2/Window.DpiScale ||
            voiceCard.DurationLabel.Bounds.Right>voiceRow.Footer.Bounds.X-4)
            throw new InvalidOperationException("Voice duration and sent time do not share a row or overlap each other.");
        if(_chat.Page.Attachments.Cache.Find(voiceMessage)?.Reply?.MessageId!=target.Id)throw new InvalidOperationException("Voice attachment lost its linked reply.");
        CaptureUiPreview("chats-synthetic-voice-message");
        await _chat.Page.Data.History!.SaveDialogsAsync(_chat.Page.Data.Conversations);_chat.Page.Scroll.Remember();_chat.Page.Composer.SaveDraft();
        // A workspace saved by an older version can still have Favorites selected.
        _chat.Page.Data.Workspace = _chat.Page.Data.Workspace with
        {
            Favorites = [new(transport.Other.Id, target, DateTimeOffset.UtcNow)],
            Folders = [new("music", "Музыка", [transport.Third.Id])],
            SavedOpen = true
        };
        _chat.Page.Data.SaveWorkspace();
        var previousHistory=_chat.Page.Data.History;_chat.Page.Session.Reset();await previousHistory.DisposeAsync();
        _navigation.PageCoordinator.Begin(new(Page.Home));await WaitForLoginFrameAsync();
        transport.DelayThread=true;transport.ThreadReady=null;
        var restored=_chat.Page.Session.OpenAsync();
        await WaitForLikedLayoutAsync(()=>transport.ThreadReady!=null&&_chat.Page.Data.Recipient?.Id==90&&_chat.Page.Messages.Items.Count>0&&!_chat.Page.Messages.Loading.Skeleton.IsVisible);
        CaptureUiPreview("chats-cold-cache-before-network");
        transport.ThreadReady!.SetResult();await restored;_chat.Page.Session.PollTimer.Stop();
        var restoredIds=_chat.Page.Messages.Items.Select(m=>m.Id).ToArray();
        transport.FailReads=true;await _chat.Page.Data.RefreshAsync();
        if(!restoredIds.SequenceEqual(_chat.Page.Messages.Items.Select(m=>m.Id)))throw new InvalidOperationException("Offline refresh discarded restored history.");
        _chat.Page.Search.OpenGlobal(); _chat.Page.Search.Field.Text="Связанный"; await _chat.Page.Search.SearchSidebarAsync();
        _identity.User=new(){Id=7,Username="Другой аккаунт"};await _chat.Page.Data.EnsureAccountAsync();await _chat.Page.Data.RestoreHistoryAsync();
        if(_chat.Page.Messages.Items.Count!=0||_chat.Page.Data.Workspace.Favorites.Length!=0||_chat.Page.Data.Recipient!=null||_chat.Page.Search.GlobalSearchResults.Children.Count!=0||_chat.Page.Search.Field.Text.Length!=0||_chat.Page.Search.GlobalSearchFrame.IsVisible||_chat.Page.Columns.DetailsOpen)throw new InvalidOperationException("Account switch exposed previous chats.");
        _identity.User=new(){Id=42,Username="Ты"};await _chat.Page.Data.EnsureAccountAsync();await _chat.Page.Data.RestoreHistoryAsync();_chat.Page.Session.PollTimer.Stop();transport.FailReads=false;
        if(_chat.Page.Data.Recipient?.Id!=90||_chat.Page.Data.Workspace.Favorites.Length!=1||_chat.Page.Data.Workspace.Folders.Length!=1||_chat.Page.Inbox.Items.Count!=2)throw new InvalidOperationException("Account return lost durable favorites or last conversation.");
        Console.WriteLine("UI_CHAT_WORKSPACE_OK: hidden folders/favorites, legacy workspace restoration, pins, selection, replies, reactions, FTS, dock/overlay, Escape and synthetic voice drafts");
    }

    private void VerifyChatReferenceGeometry(bool detailsOpen)
    {
        var tolerance=2/Window.DpiScale;
        var viewport=Window.ClientSize.Width;
        var inbox=(FrameworkElement)_chat.Page.Columns.Children[0];
        var stage=(FrameworkElement)_chat.Page.Columns.Children[1];
        var docked=detailsOpen && viewport>=1480;
        if(Math.Abs(_chat.Page.Columns.ActualWidth-(viewport-32))>tolerance || Math.Abs(_chat.Page.Columns.Bounds.X-16)>tolerance ||
            inbox.IsVisible && Math.Abs(inbox.ActualWidth-360)>tolerance)
            throw new InvalidOperationException($"Chat outer/left geometry differs at {viewport}: columns={_chat.Page.Columns.Bounds}, inbox={inbox.Bounds}.");
        var start=_chat.Page.Columns.Bounds.X+(inbox.IsVisible ? 376 : 0);
        var end=_chat.Page.Columns.Bounds.Right-(docked ? 376 : 0);
        var expectedWidth=Math.Min(696,end-start);
        var expectedCenter=(start+end)/2;
        foreach(var chrome in new FrameworkElement[]{_chat.Page.Identity.Card,_chat.Page.Composer.Card})
            if(Math.Abs(chrome.ActualWidth-expectedWidth)>tolerance || Math.Abs(chrome.Bounds.X+chrome.ActualWidth/2-expectedCenter)>tolerance)
                throw new InvalidOperationException($"Chat chrome no longer shares the reference reading column at {viewport}: actual={chrome.Bounds}, expected center={expectedCenter}, width={expectedWidth}.");
        if(Math.Abs(stage.Bounds.X-start)>tolerance || detailsOpen &&
            (Math.Abs(_chat.Page.Info.Card.ActualWidth-360)>tolerance || Math.Abs(_chat.Page.Info.Card.Bounds.Right-_chat.Page.Columns.Bounds.Right)>tolerance))
            throw new InvalidOperationException("Chat panels do not follow the available workspace edges.");
    }

    private void VerifyChatScrollColumn()
    {
        var viewer = (ScrollViewer)_chat.Page.Messages.Control.FindVisualChild<ScrollViewer>()!;
        var stage = (FrameworkElement)_chat.Page.Columns.Children[1];
        if (Math.Abs(viewer.Bounds.Right-stage.Bounds.Right)>1/Window.DpiScale || Math.Abs(viewer.ActualWidth-stage.ActualWidth)>1/Window.DpiScale)
            throw new InvalidOperationException("The history scrollbar follows the reading column instead of the full conversation edge.");
        var bars = new List<ScrollBar>(); VisualTree.Visit(viewer,e=>{if(e is ScrollBar {Orientation:Orientation.Vertical,IsVisible:true} bar)bars.Add(bar);});
        if (bars.Count != 1 || Math.Abs(bars[0].Bounds.Right-stage.Bounds.Right)>1/Window.DpiScale)
            throw new InvalidOperationException("The history scrollbar did not move with the conversation's outer edge.");
        if (_chat.Page.Columns.ScrollGutter > 15)
        {
            if (Math.Abs(bars[0].Bounds.Right-_chat.Page.Info.Card.Bounds.X)>1/Window.DpiScale || bars[0].Bounds.X < _chat.Page.Composer.Card.Bounds.Right)
                throw new InvalidOperationException("Docked history scrollbar overlaps the reading column instead of using the gap next to details.");
            var point = new Point(bars[0].Bounds.X+bars[0].ActualWidth/2, bars[0].Bounds.Y+bars[0].ActualHeight/2);
            if (!ReferenceEquals(_chat.Page.Columns.HitTest(point),bars[0]))
                throw new InvalidOperationException("The scrollbar gutter is visible but does not accept pointer input.");
        }
        foreach (var row in _chat.Page.Messages.Rows.Where(r=>r.Bound&&r.Root.ActualWidth>0))
            if (row.Root.ActualWidth>696+1/Window.DpiScale || Math.Abs(row.Root.Bounds.X+row.Root.ActualWidth/2-_chat.Page.Composer.Card.Bounds.X-_chat.Page.Composer.Card.ActualWidth/2)>2/Window.DpiScale)
                throw new InvalidOperationException("Expanding the history viewport displaced the centered message column.");
    }

    private async Task VerifyChatProfileGradientAsync()
    {
        var library = _chat.Page.Info.Library!;
        for (var i = 0; i < 40; i++) library.Add(new TextBlock().Text("Вложение " + i).Height(36));
        var scroll = (ScrollViewer)_chat.Page.Info.Card.FindVisualChild<ScrollViewer>()!;
        await WaitForLikedLayoutAsync(() => SmoothScroll.Maximum(scroll) > 500 && !_chat.Page.Info.Card.IsArrangeDirty && !_chat.Page.Info.MediaTransition.Animating);
        await WaitForLoginFrameAsync();
        var beforeBounds = _chat.Page.Info.Card.Bounds; var before = ReadBackground();
        CaptureUiPreview("chats-profile-gradient-before-scroll");
        var offsets = new HashSet<double>();
        void SampleScroll() => offsets.Add(scroll.VerticalOffset);
        Window.FrameRendered += SampleScroll;
        RouteSearchTestWheel(SettingsCenter(scroll), -2);
        await WaitForLikedLayoutAsync(() => scroll.VerticalOffset > 0 && !_navigation.SmoothScrolls[scroll].IsRunning);
        Window.FrameRendered -= SampleScroll;
        if (offsets.Count < 3) throw new InvalidOperationException("The information sidebar did not scroll through intermediate positions.");
        scroll.SetScrollOffsets(0, 180);
        await WaitForLikedLayoutAsync(() => Math.Abs(scroll.VerticalOffset-180)<1 && !scroll.IsArrangeDirty);
        await WaitForLoginFrameAsync();
        var after = ReadBackground();
        if (_chat.Page.Info.Card.Bounds != beforeBounds || before.SequenceEqual(after) || Math.Abs(_chat.Page.Info.ProfileBackdrop.ScrollOffset-180)>1)
            throw new InvalidOperationException("The profile gradient stayed fixed instead of scrolling away with the avatar.");
        CaptureUiPreview("chats-profile-gradient-after-scroll");
        // The transition must meet the real glass without a one-pixel colour seam.
        var scale = Window.DpiScale;
        var boundary = (int)Math.Round((270-80)*scale);
        for (var row = boundary-3; row <= boundary+3; row++)
        for (var channel = 0; channel < 3; channel++)
            if (Math.Abs(before[row*3+channel]-before[(row-1)*3+channel])>2)
                throw new InvalidOperationException("The profile gradient ends in a different colour than its glass panel.");
        var shiftedBoundary = (int)Math.Round((270-180-80)*scale);
        for (var row = shiftedBoundary-3; row <= shiftedBoundary+3; row++)
        for (var channel = 0; channel < 3; channel++)
            if (Math.Abs(after[row*3+channel]-after[(row-1)*3+channel])>2)
                throw new InvalidOperationException("The scrolling profile gradient leaves a colour seam.");
        scroll.SetScrollOffsets(0,360);
        await WaitForLikedLayoutAsync(() => Math.Abs(scroll.VerticalOffset-360)<1 && !scroll.IsArrangeDirty);
        await WaitForLoginFrameAsync();
        var cleared = ReadBackground();
        var plainStart = (int)Math.Ceiling(14*scale)*3;
        if (_chat.Page.Info.ProfileBackdrop.ScrollOffset != 270 || !after.AsSpan(plainStart).SequenceEqual(cleared.AsSpan(plainStart)))
            throw new InvalidOperationException("The profile gradient remains behind attachments after its header has scrolled away.");
        CaptureUiPreview("chats-profile-gradient-scrolled-away");
        library.Clear(); scroll.SetScrollOffsets(0,0);
        await WaitForLikedLayoutAsync(() => scroll.VerticalOffset == 0 && !scroll.IsArrangeDirty);

        byte[] ReadBackground()
        {
            var dpi = Window.DpiScale;
            using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
            using var surface = Window.GraphicsFactory.CreateSurface(Aprillz.MewUI.Rendering.RenderSurfaceDescriptor.CpuPixels(
                (int)Math.Ceiling(Window.ClientSize.Width*dpi),(int)Math.Ceiling(Window.ClientSize.Height*dpi),dpi));
            using var context = Window.GraphicsFactory.CreateContext(surface);
            context.BeginFrame(surface); context.Clear(ShellAppearance.HeaderSurface); Window.Content!.Render(context); context.EndFrame();
            var cpu = (Aprillz.MewUI.Rendering.ICpuPixelSurface)surface;
            var pixels = cpu.GetReadOnlyPixelSpan();
            var x = (int)Math.Round((_chat.Page.Info.Card.Bounds.X+6)*dpi);
            var y = (int)Math.Round((_chat.Page.Info.Card.Bounds.Y+80)*dpi);
            var result = new byte[(int)Math.Round(320*dpi)*3];
            for (var row = 0; row < result.Length/3; row++) pixels.Slice((y+row)*cpu.StrideBytes+x*4,3).CopyTo(result.AsSpan(row*3,3));
            return result;
        }
    }
    private void RouteChatEscape()
    {
        var args=new KeyEventArgs(Key.Escape,0);
        typeof(Window).GetMethod("RaisePreviewKeyDown",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(Window,[args]);
        if(!args.Handled)RouteSettingsKey(Key.Escape);
    }
    private sealed class SyntheticChatRecorder:IChatVoiceRecorder
    {
        private readonly ChatVoicePcm pcm = new();
        internal SyntheticChatRecorder() => pcm.Append(Enumerable.Range(0,16000).Select(i => (float)(Math.Sin(i * Math.PI * 440 / 16000) * (.1 + .6 * Math.Pow(Math.Sin(i * Math.PI / 16000),2)))).ToArray());
        public bool Recording{get;private set;}
        public bool Paused{get;private set;}
        public double Duration=>pcm.Duration;
        public byte[] Peaks=>pcm.Peaks();
        public ChatVoiceMeter Meter=>pcm.Meter();
        internal void AppendLevel(float level, int windows=1)
        { if (Recording && !Paused) pcm.Append(Enumerable.Repeat(level,ChatVoicePcm.MeterSamples * windows).ToArray()); }
        public Task StartAsync(CancellationToken token=default){Recording=true;return Task.CompletedTask;}
        public Task ResumeAsync(CancellationToken token=default){Recording=true;Paused=false;return Task.CompletedTask;}
        public void Pause()=>Paused=true;
        internal TaskCompletionSource? FinishReady;
        public async Task<ChatVoiceRecording> FinishAsync(CancellationToken token=default)
        {
            Recording=false;
            if (FinishReady != null) await FinishReady.Task.WaitAsync(token);
            return ChatVoicePcm.Encode(pcm.Snapshot());
        }
        public Task CancelAsync(){Recording=false;return Task.CompletedTask;}
        public ValueTask DisposeAsync(){Recording=false;return ValueTask.CompletedTask;}
    }
}
