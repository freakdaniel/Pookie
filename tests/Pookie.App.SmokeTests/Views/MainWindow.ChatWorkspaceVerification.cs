using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatWorkspaceAsync(ChatFixtureTransport transport)
    {
        chats.Composer.Input.Text="";chats.Composer.SaveDraft();
        chats.ToggleChatPin(transport.Third.Id);
        if(chats.chatInboxItems[0].Recipient.Id!=transport.Third.Id)throw new InvalidOperationException("Pinned dialog did not move to the front.");
        VisualTree.Visit((FrameworkElement)chats.Columns.Children[0], element =>
        {
            if (element is Button button && TooltipHints.TextFor(button) is "Избранное" or "Создать папку")
                throw new InvalidOperationException("Saved messages and folders must be hidden from the sidebar.");
        });
        var target = chats.Data.Messages.Last();
        chats.ToggleChatSelection(target);
        if(!chats.chatSelectionBar.IsVisible||chats.Selected.Count!=1)throw new InvalidOperationException("Multiple selection toolbar missing.");
        RouteChatEscape();if(chats.chatSelectionBar.IsVisible)throw new InvalidOperationException("Escape did not close selection.");
        await VerifyChatReplyUiAsync(target);chats.Composer.Input.Text="Связанный ответ";await chats.Composer.SendAsync();
        if(chats.Composer.Reply!=null||!chats.Data.Messages.Any(m=>ChatProtocol.Project(m,42,90).Reply?.MessageId==target.Id))throw new InvalidOperationException("Reply was not confirmed and projected through the outbox.");
        var shortReply=chats.Data.Messages.Last(m=>ChatProtocol.Project(m,42,90).Reply?.MessageId==target.Id);
        if(!ChatEnvelopeHosting.IsReference(shortReply.Body) || shortReply.Body.Length>36 || shortReply.ClientContent==null)
            throw new InvalidOperationException("Reply leaked its inline payload into the SoundCloud transport.");
        await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && chats.ChatRows.Any(row => row.Bound && row.Quote.IsVisible && row.Quote.Title.Length > 0));
        await WaitForLoginFrameAsync(); CaptureUiPreview("chats-reply-message");
        await VerifyChatFooterUiAsync(target);
        var visibleCount=chats.chatMessageItems.Count;await chats.Composer.ReactAsync(target,"🔥");
        if(chats.chatMessageItems.Count!=visibleCount||chats.Data.Reactions.GetValueOrDefault(target.Id)?.GetValueOrDefault(42)!="🔥")throw new InvalidOperationException("Reaction became a text bubble or was not projected.");
        await chats.Composer.ReactAsync(target,"🔥");if(chats.Data.Reactions.GetValueOrDefault(target.Id)?.ContainsKey(42)==true)throw new InvalidOperationException("Second reaction did not remove own emoji.");
        if(chats.Data.Messages.Where(m=>ChatProtocol.Project(m,42,90).IsReaction).Any(m=>!ChatEnvelopeHosting.IsReference(m.Body) || m.Body.Length>36))
            throw new InvalidOperationException("Reaction leaked its inline payload into the SoundCloud transport.");
        var avatarBeforeSearch = me!.AvatarUrl;
        const string cachedAvatarUrl = "https://i1.sndcdn.com/search-avatar-fixture.jpg";
        var cachedAvatar = ImageSource.FromBgraPixels(1,1,[220,140,80,255],hasAlpha:false);
        me = me with { AvatarUrl = cachedAvatarUrl }; artworkLoader.ArtworkRequests[cachedAvatarUrl] = Task.FromResult<ImageSource?>(cachedAvatar);
        // Same own-author path as a thread result, before the result enters a visual tree.
        chats.Search.OpenThread();
        var detachedResult = chats.Search.BuildResult(new(90,new("cached-avatar-test",42,"Аватар",DateTimeOffset.UtcNow)),()=>{});
        if (detachedResult.FindVisualChild<Image>() is not Image { Source: var avatar } || !ReferenceEquals(avatar,cachedAvatar))
            throw new InvalidOperationException("Synchronously cached search avatar was discarded before attachment.");
        me = me with { AvatarUrl = avatarBeforeSearch };
        // Automatic timeline paging may already have indexed the older page.
        // Establish the cold-search fixture explicitly, retaining current local
        // replies/reactions but requiring this page to be fetched and indexed.
        await chats.Data.History!.ClearAsync();
        await chats.Data.History.SaveDialogsAsync(chats.Data.Conversations);
        await chats.Data.History.SavePageAsync(42,90,new(chats.Data.Messages.Where(message=>!message.Body.StartsWith("Старое сообщение ",StringComparison.Ordinal)).ToArray(),
            "https://api-v2.soundcloud.com/users/42/conversations/90/messages?older=1"));
        transport.DelayThread = true; transport.ThreadReady = null;
        chats.Search.OpenThread(); chats.Search.MessageSearch.Text="Связанный"; await chats.Search.SearchMessagesAsync();
        await WaitForLikedLayoutAsync(() => chats.Search.ThreadSearchPopup.ActualHeight > 50 && chats.Search.CountLabel.ActualWidth > 0 && chats.Search.ThreadSearchResults.Children.OfType<Button>().FirstOrDefault() is { ActualWidth: > 100, ActualHeight: > 0 } && !chats.Search.ThreadSearchResults.IsMeasureDirty && !chats.Search.ThreadSearchResults.IsArrangeDirty && !chats.Search.ThreadSearchPopup.Animating && !chats.Search.SearchResultsTransition.Animating);
        await WaitForLoginFrameAsync();
        if(chats.Search.Hits.Length==0||!chats.Search.ThreadSearchOpen||chats.Columns.DetailsOpen)
            throw new InvalidOperationException("Thread search did not show local FTS results below the header.");
        var expandedSearchHeight = chats.Search.ThreadSearchPopup.ActualHeight;
        var searchHeights = new List<double>(); var searchContentVanished = false;
        void SampleSearchReveal()
        {
            searchHeights.Add(chats.Search.ThreadSearchPopup.ActualHeight);
            if (chats.Search.ThreadSearchPopup.ActualHeight > 50 && chats.Search.ThreadSearchResults.ActualHeight < 1)
                searchContentVanished = true;
        }
        Window.FrameRendered += SampleSearchReveal; chats.Search.ThreadSearchPopup.Expanded = false;
        await WaitForLikedLayoutAsync(() => !chats.Search.ThreadSearchPopup.Animating && chats.Search.ThreadSearchPopup.ActualHeight < 41);
        Window.FrameRendered -= SampleSearchReveal;
        if (!searchHeights.Any(h => h > 41 && h < expandedSearchHeight - 1))
            throw new InvalidOperationException($"Search results collapse without intermediate animation frames: start={expandedSearchHeight}, frames={string.Join(",",searchHeights)}.");
        if (searchContentVanished) throw new InvalidOperationException("Search contents disappear before the collapsing surface.");
        chats.Search.ThreadSearchPopup.Expanded = true;
        await WaitForLikedLayoutAsync(() => !chats.Search.ThreadSearchPopup.Animating && chats.Search.ThreadSearchPopup.ActualHeight > 50);
        CaptureUiPreview("chats-inline-search");
        await WaitForLikedLayoutAsync(() => transport.ThreadReady != null);
        transport.ThreadReady!.TrySetResult(); await WaitForLikedLayoutAsync(() => !chats.Search.HistoryLoading);
        chats.Search.MessageSearch.Text = "Старое"; await chats.Search.SearchMessagesAsync();
        if (chats.Search.Hits.Length != 5) throw new InvalidOperationException("Default search did not automatically index older server pages.");
        chats.Search.MessageSearch.Text = "Связанный"; await chats.Search.SearchMessagesAsync();
        await chats.Search.OpenHitAsync(0);
        if (!chats.Search.ThreadSearchOpen || chats.Search.ThreadSearchPopup.Expanded || !chats.Search.CountLabel.Text.Contains('/'))
            throw new InvalidOperationException("Search navigation lost its query or result counter.");
        await chats.Data.History!.SavePageAsync(42,90,new([],"https://api-v2.soundcloud.com/users/42/conversations/90/messages?older=2"));
        transport.DelayThread=true;transport.ThreadReady=null;
        chats.Search.MessageSearch.Text="Отменяемый";await chats.Search.SearchMessagesAsync();
        await WaitForLikedLayoutAsync(()=>transport.ThreadReady!=null);
        chats.Search.CancelScan();await WaitForLikedLayoutAsync(()=>!chats.Search.HistoryLoading);
        chats.Search.CloseThread();
        await WaitForLikedLayoutAsync(() => !chats.Search.SidebarTransition.Animating);
        var sidebarOpacities = new List<double>();
        var backWidths = new List<double>();
        void SampleSidebarReveal()
        {
            sidebarOpacities.Add(chats.Search.SidebarSearch.Opacity);
            backWidths.Add(chats.Search.SidebarBackSlot.ActualWidth);
        }
        Window.FrameRendered += SampleSidebarReveal; RouteWaveformClick(SettingsCenter(chats.Search.Field));
        await WaitForLikedLayoutAsync(() => chats.Search.SidebarSearching && !chats.Search.SidebarTransition.Animating);
        Window.FrameRendered -= SampleSidebarReveal;
        if (!DesktopMotion.PrefersReducedMotion() && !backWidths.Any(w => w > 0 && w < 46))
            throw new InvalidOperationException("The search field snapped to its narrow width.");
        if (!sidebarOpacities.Any(o => o > .01 && o < .99) || chats.Search.SidebarBack.Bounds.Right >= chats.Search.Field.Bounds.X)
            throw new InvalidOperationException("Focusing sidebar search did not animate its content or keep the back button outside the field.");
        await WaitForLikedLayoutAsync(() => chats.Search.SearchLanding.IsVisible && chats.Search.SearchLanding.FindVisualChild<Image>() is Image { ActualHeight: > 0 });
        await WaitForLoginFrameAsync(); CaptureUiPreview("chats-search-recent");
        chats.Search.OpenGlobal(); chats.Search.Field.Text="Связанный"; await chats.Search.SearchSidebarAsync();
        if (!chats.Search.GlobalSearchFrame.IsVisible || !chats.Search.GlobalSearchResults.Children.OfType<Button>().Any() || chats.Columns.DetailsOpen)
            throw new InvalidOperationException("Global message search did not stay in the left sidebar.");
        await WaitForLikedLayoutAsync(() => chats.Search.GlobalSearchResults.Children.OfType<Button>().FirstOrDefault() is { ActualWidth: > 100, ActualHeight: > 0 } && !chats.Search.GlobalSearchResults.IsMeasureDirty && !chats.Search.GlobalSearchResults.IsArrangeDirty && !chats.Search.GlobalResultsTransition.Animating && !chats.Search.SidebarTransition.Animating);
        await WaitForLikedLayoutAsync(() => chats.ChatRows.Where(r=>r.Bound).All(r=>r.Root.Background.A==0));
        await WaitForLoginFrameAsync(); CaptureUiPreview("chats-global-search");
        RouteWaveformClick(SettingsCenter(chats.Search.GlobalSearchClear));
        await WaitForLikedLayoutAsync(() => chats.Search.Field.Text.Length==0 && chats.Search.SearchLanding.IsVisible);
        if (!chats.Search.SidebarSearching || chats.Search.GlobalSearchFrame.IsVisible) throw new InvalidOperationException("Clearing the query exited search instead of showing recent contacts.");
        chats.Search.CloseGlobal(); await chats.Search.SearchSidebarAsync();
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
        chats.chatHeaderAvatar.Source = avatarSource;
        chats.Composer.Input.Text = ""; chats.Composer.Refresh();
        var wideWidth = VerificationWindowWidth(1840);
        Window.WindowSize=WindowSize.Resizable(wideWidth,900,minWidth:760,minHeight:600);
        await WaitForLikedLayoutAsync(()=>Math.Abs(Window.ClientSize.Width-wideWidth)<1&&chats.Columns.ActualWidth>1300&&!chats.Columns.IsArrangeDirty&&!chats.Info.Card.IsVisible);
        if (chats.Columns.Children[1] is not ChatStage stage || stage.Children.Count != 1 || ChatBubbleRow.ChatOutgoingColor.B <= ChatBubbleRow.ChatOutgoingColor.R)
            throw new InvalidOperationException("The conversation still has a wallpaper or lost the blue outgoing-message palette.");
        CaptureUiPreview("chats-neutral-wide");
        VerifyChatScrollColumn();
        // Activation can legitimately refresh the selected peer from transport.
        // Keep the fixture's server identity consistent with its cached avatar.
        transport.Other = transport.Other with { AvatarUrl = cachedAvatarUrl };
        await chats.Data.RefreshAsync();
        chats.Data.Recipient = chats.Data.Recipient! with { AvatarUrl = cachedAvatarUrl };
        foreach(var requestedWidth in new[]{2560,1920,1480,1440,1000,780})
        {
            var width = VerificationWindowWidth(requestedWidth);
            Window.WindowSize=WindowSize.Resizable(width,900,minWidth:760,minHeight:600);
            await WaitForLikedLayoutAsync(() => Math.Abs(Window.ClientSize.Width-width)<1 && Math.Abs(chats.Columns.ActualWidth-(width-32))<1 && !chats.Columns.IsArrangeDirty && !chats.Columns.Animating);
            VerifyChatReferenceGeometry(detailsOpen: false);
            var beforeWidth = ((FrameworkElement)chats.Columns.Children[1]).ActualWidth;
            var beforeCenter = chats.Composer.Card.Bounds.X + chats.Composer.Card.ActualWidth / 2;
            var motionFrames = new List<double>();
            void SampleMotion() => motionFrames.Add(((FrameworkElement)chats.Columns.Children[1]).ActualWidth);
            Window.FrameRendered += SampleMotion;
            chats.Info.Open();
            await WaitForLikedLayoutAsync(()=>Math.Abs(Window.ClientSize.Width-width)<1&&Math.Abs(chats.Columns.ActualWidth-(width-32))<1&&!chats.Columns.IsMeasureDirty&&!chats.Columns.IsArrangeDirty&&!chats.Columns.Animating&&chats.Info.Card.Opacity>.99 && !chats.Search.HistoryLoading);
            Window.FrameRendered -= SampleMotion;
            VerifyChatScrollColumn();
            VerifyChatReferenceGeometry(detailsOpen: true);
            try { await WaitForLikedLayoutAsync(() => chats.Info.ProfileBackdrop.Target != new PlayerPalette(ChatPageController.ChatGlassSurface,ChatPageController.ChatGlassSurface,ChatPageController.ChatGlassSurface) && !chats.Info.ProfileBackdrop.Animating); }
            catch (Exception error)
            {
                throw new InvalidOperationException($"Profile palette at {width}: target={chats.Info.ProfileBackdrop.Target}, animating={chats.Info.ProfileBackdrop.Animating}, details={chats.Columns.DetailsOpen}, samePeer={chats.Info.PeerId == chats.Data.Recipient?.Id}, fixtureAvatar={chats.Data.Recipient?.AvatarUrl == cachedAvatarUrl}, cached={ReferenceEquals(await artworkLoader.SharedArtworkAsync(cachedAvatarUrl), cachedAvatar)}, active={Window.IsActive}.", error);
            }
            if (chats.Columns.Children[0] is not GlassCard inboxCard || inboxCard.Background != chats.chatIdentityCard.Background || chats.Info.Card.Background != chats.Composer.Card.Background)
                throw new InvalidOperationException("Chat side panels do not share the header and composer glass surface.");
            if (Math.Abs(chats.Info.Card.Bounds.Bottom - chats.Composer.Card.Bounds.Bottom) > 1 / Window.DpiScale ||
                inboxCard.IsVisible && Math.Abs(inboxCard.Bounds.Bottom - chats.Composer.Card.Bounds.Bottom) > 1 / Window.DpiScale)
                throw new InvalidOperationException("Chat side panels lost the composer bottom inset.");
            var shouldDock=width>=1480;
            var afterWidth = ((FrameworkElement)chats.Columns.Children[1]).ActualWidth;
            var centerShift = beforeCenter - chats.Composer.Card.Bounds.X - chats.Composer.Card.ActualWidth / 2;
            if (Math.Abs(centerShift - (shouldDock ? 188 : 0)) > 2 / Window.DpiScale ||
                Math.Abs(beforeWidth - afterWidth - (shouldDock ? 360 : 0)) > 2 / Window.DpiScale)
                throw new InvalidOperationException($"Drawer changed the reference geometry at {width}: center shift={centerShift}, viewport shrink={beforeWidth-afterWidth}.");
            if (shouldDock && !motionFrames.Any(w => w > afterWidth + 2 && w < beforeWidth - 2))
                throw new InvalidOperationException("The conversation snapped to its final width instead of animating with the information panel.");
            if (!shouldDock && chats.Columns.Children[2] is Border outsideClickLayer &&
                (outsideClickLayer.Background != Color.Transparent || !outsideClickLayer.IsHitTestVisible ||
                 outsideClickLayer.Bounds.X < ((FrameworkElement)chats.Columns.Children[1]).Bounds.X - 1))
                throw new InvalidOperationException("The compact information panel must dismiss on an invisible layer confined to the conversation.");
            if(shouldDock&&(chats.chatOptions.Bounds.Right>chats.Info.Card.Bounds.X-15||chats.Composer.Card.Bounds.Right>chats.Info.Card.Bounds.X-15))throw new InvalidOperationException("Docked details overlap conversation.");
            CaptureUiPreview("chats-workspace-"+width);
            if (requestedWidth == 1920)
            {
                await VerifyChatProfileGradientAsync();
                chats.Search.OpenThread(); chats.Search.MessageSearch.Text = "Связанный"; await chats.Search.SearchMessagesAsync();
                await WaitForLikedLayoutAsync(() => !chats.Search.ThreadSearchPopup.Animating && !chats.Search.SearchResultsTransition.Animating);
                if (!chats.Columns.DetailsOpen || !chats.Info.Card.IsVisible || chats.Search.Hits.Length == 0)
                    throw new InvalidOperationException("Opening thread search closed the information panel.");
                CaptureUiPreview("chats-search-with-info");
                await chats.Search.OpenHitAsync(0);
                if (!chats.Columns.DetailsOpen) throw new InvalidOperationException("Jumping to a thread search result closed the information panel.");
                chats.Search.CloseThread();
            }
            var close = chats.Info.Card.FindVisualChild<Button>() as Button ?? throw new InvalidOperationException("Details close button missing.");
            RouteWaveformPointer(SettingsCenter(close)); await Task.Delay(250);
            if (chats.Info.Card.HoverEnabled) throw new InvalidOperationException("The drawer animates a full-panel glass reflection when the pointer leaves its close button.");
            var viewer = (ScrollViewer)chats.chatMessagesView.FindVisualChild<ScrollViewer>()!;
            var anchor = chats.ChatRows.Where(row => row.Bound && row.Message != null && row.Root.Bounds.Bottom > viewer.Bounds.Y+1 && row.Root.Bounds.Y < viewer.Bounds.Bottom)
                .OrderBy(row => row.Root.Bounds.Y).First();
            var anchorId = anchor.Message!.Id; var anchorY = anchor.Root.Bounds.Y-viewer.Bounds.Y;
            var closeSamples = new List<(double Reveal,int Passes)>();
            void SampleClose() => closeSamples.Add((chats.Columns.Reveal,chats.chatScroll.RestorePasses));
            Window.FrameRendered += SampleClose;
            if (requestedWidth == 1920) RouteWaveformClick(SettingsCenter(close)); else RouteChatEscape();
            if(chats.Columns.DetailsOpen)throw new InvalidOperationException("Closing attachments did not start.");
            await WaitForLikedLayoutAsync(() => !chats.Columns.Animating && !chats.Info.Card.IsVisible && chats.chatScroll.RestoreOffset == null);
            Window.FrameRendered -= SampleClose;
            VerifyChatReferenceGeometry(detailsOpen: false);
            if (!closeSamples.Any(sample => sample.Reveal > .01 && sample.Reveal < .99) || closeSamples.Zip(closeSamples.Skip(1)).Any(pair => pair.Second.Reveal > pair.First.Reveal+.001))
                throw new InvalidOperationException("Closing details snapped or reversed instead of sliding through intermediate frames.");
            // This fixture keeps the reading width unchanged. Ordinary window
            // and header-capture paints must not each run the full eight-pass
            // cold-restore loop just because a drawer is still animating.
            if (closeSamples.Zip(closeSamples.Skip(1)).Any(pair => pair.Second.Reveal is > .05 and < .95 && pair.Second.Passes-pair.First.Passes > 8))
                throw new InvalidOperationException("Closing details repeats the full history-restoration loop on every animation frame.");
            var closedAnchor = chats.ChatRows.FirstOrDefault(row => row.Bound && row.Message?.Id == anchorId);
            if (closedAnchor == null || Math.Abs(closedAnchor.Root.Bounds.Y-viewer.Bounds.Y-anchorY) > 2/Window.DpiScale)
                throw new InvalidOperationException("Closing details displaced the visible history anchor.");
        }
        // Returning to an ordinary page must restore its own content limit,
        // including when no native window resize accompanies navigation.
        wideWidth = VerificationWindowWidth(2560);
        Window.WindowSize=WindowSize.Resizable(wideWidth,900,minWidth:760,minHeight:600);
        await WaitForLikedLayoutAsync(() => Math.Abs(chats.Columns.ActualWidth-(wideWidth-32))<1);
        pageCoordinator.Begin(new(Page.Home));
        await WaitForLikedLayoutAsync(() => Math.Abs(contentFrame.ActualWidth-1440)<1 && contentFrame.Padding.Left==36);
        pageCoordinator.Begin(new(Page.Chats));
        await WaitForLikedLayoutAsync(() => Math.Abs(chats.Columns.ActualWidth-(wideWidth-32))<1 && !chats.Columns.IsArrangeDirty);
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
                if(chats.chatIdentityCard.ActualWidth>696+1/Window.DpiScale||chats.Composer.Card.ActualWidth>696+1/Window.DpiScale||Math.Abs(chats.chatIdentityCard.ActualWidth-chats.Composer.Card.ActualWidth)>1/Window.DpiScale||Math.Abs(chats.Columns.Bounds.Bottom-chats.Composer.Card.Bounds.Bottom-16)>2/Window.DpiScale)
                    throw new InvalidOperationException("Chat column or composer inset failed at DPI "+dpi+$": header={chats.chatIdentityCard.ActualWidth}, composer={chats.Composer.Card.ActualWidth}, gap={chats.Columns.Bounds.Bottom-chats.Composer.Card.Bounds.Bottom}");
                if (chats.Composer.SendButton.Content is not FrameworkElement glyph || Math.Abs(glyph.Bounds.X + glyph.ActualWidth / 2 - chats.Composer.SendButton.Bounds.X - chats.Composer.SendButton.ActualWidth / 2) > 1 / Window.DpiScale ||
                    Math.Abs(glyph.Bounds.Y + glyph.ActualHeight / 2 - chats.Composer.SendButton.Bounds.Y - chats.Composer.SendButton.ActualHeight / 2) > 1 / Window.DpiScale)
                    throw new InvalidOperationException("Dynamic microphone glyph lost its button alignment at DPI " + dpi);
                CaptureUiPreview("chats-dpi-"+dpi);
            }
        }
        finally{typeof(Window).GetMethod("SetDpi",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(Window,[nativeDpi]);}
        const string mediaTrackUrl = "https://soundcloud.com/fixture/track", mediaPlaylistUrl = "https://soundcloud.com/fixture/sets/list";
        chats.Music.Remember(mediaTrackUrl, Pookie.SoundCloud.LibraryItem.FromTrack(new Pookie.SoundCloud.SoundCloudTrack { Id = 101, Title = "Трек из переписки", Duration = 120000 }));
        chats.Music.Remember(mediaPlaylistUrl, new("playlist:102", "Подборка из переписки", "", null,
            Playlist: new Pookie.SoundCloud.SoundCloudPlaylist { Id = 102, Title = "Подборка из переписки", TrackCount = 2 }));
        await chats.Data.History!.SavePageAsync(42, 90, new([
            new("media-library-track", 90, mediaTrackUrl, DateTimeOffset.UtcNow.AddHours(-2)),
            new("media-library-playlist", 90, mediaPlaylistUrl, DateTimeOffset.UtcNow.AddHours(-2))], null));
        chats.Info.Open(); await chats.Info.RenderAsync(ChatInfoTab.Music);
        var libraryTracks = compactTrackRows.Where(row => chats.Info.Library!.Children.Contains(row.Root)).ToArray();
        var playlistShown = false;
        VisualTree.Visit(chats.Info.Library!, element => { if (element is TextBlock { Text: "Плейлист" }) playlistShown = true; });
        if (libraryTracks.Length != 1 || libraryTracks[0].Track?.Id != 101 || !playlistShown)
            throw new InvalidOperationException("Media library rendered a playlist as an unknown zero-duration track.");
        await WaitForLikedLayoutAsync(() => chats.Info.Card.Opacity > .99);
        CaptureUiPreview("chats-media-library-types");
        await WaitForLikedLayoutAsync(() => !chats.Info.MediaTransition.Animating && chats.Info.MediaPill is { Animating: false });
        if (chats.Info.MediaPill!.Parent is not GlassCard) throw new InvalidOperationException("The media tabs lost their glass surface.");
        await VerifyTabHoverFadeAsync(chats.Info.MediaPill.Children.OfType<Button>().ElementAt(1));
        var startPill = chats.Info.MediaPill.SelectionBounds.X; var pillFrames = new List<double>();
        void SamplePill() => pillFrames.Add(chats.Info.MediaPill.SelectionBounds.X);
        Window.FrameRendered += SamplePill;
        RouteWaveformClick(SettingsCenter(chats.Info.MediaPill.Children.OfType<Button>().ElementAt(1)));
        await WaitForLikedLayoutAsync(() => chats.Info.ActiveTab == ChatInfoTab.Photos && !chats.Info.MediaPill.Animating && !chats.Info.MediaTransition.Animating);
        Window.FrameRendered -= SamplePill;
        var endPill = chats.Info.MediaPill.SelectionBounds.X;
        if (!pillFrames.Any(x => x > startPill + .5 && x < endPill - .5))
            throw new InvalidOperationException("The media-tab pill snapped instead of moving through intermediate positions.");
        var generationBeforeActiveClick = chats.Info.Generation;
        var selectedTab = chats.Info.MediaPill.Children.OfType<Button>().ElementAt(1);
        RouteWaveformClick(SettingsCenter(selectedTab));
        if (chats.Info.Generation != generationBeforeActiveClick || selectedTab.IsHitTestVisible || selectedTab.Background.A != 0)
            throw new InvalidOperationException("Active media pill accepts input or draws a hover surface.");
        CaptureUiPreview("chats-sidebar-photo-pill");
        await VerifyChatLibraryPreviewsAsync(); chats.Info.Close();
        chats.Voice.Factory=_=>throw new InvalidOperationException("Synthetic unavailable microphone");
        await chats.Voice.ContinueAsync();
        if(chats.Voice.Recorder!=null||chats.Voice.AudioActive||chats.Voice.Busy||!chats.ThreadStatus.Value.Contains("микрофон"))throw new InvalidOperationException("Capture failure left a microphone session or music suspension behind.");
        chats.ThreadStatus.Value="";
        chats.Voice.Factory=_=>new SyntheticChatRecorder();
        var voiceFrames = new List<(double Amount,double Text,double Voice)>();
        void SampleVoiceMode() => voiceFrames.Add((chats.Composer.Layout.VoiceAmount,chats.Composer.Input.Opacity,chats.Voice.Bar.Opacity));
        Window.FrameRendered += SampleVoiceMode;
        await chats.Voice.ContinueAsync();if(chats.Voice.Recorder is not {Recording:true}||!chats.Voice.Bar.IsVisible)throw new InvalidOperationException("Synthetic recorder did not start.");
        await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && !chats.Composer.Layout.IsChangingMode && chats.Composer.Layout.VoiceAmount>.99 && chats.Voice.Bar.ActualWidth > 100 && !chats.Columns.Animating);
        Window.FrameRendered -= SampleVoiceMode;
        if (!voiceFrames.Any(frame=>frame.Amount>.02 && frame.Amount<.98 && frame.Text>.02 && frame.Voice>.02))
            throw new InvalidOperationException("Starting voice capture snapped the editor instead of cross-fading both surfaces: " +
                string.Join("; ", voiceFrames.Select(frame => $"{frame.Amount:F3}/{frame.Text:F3}/{frame.Voice:F3}")));
        if (chats.Voice.Bar.Bounds.Y < chats.Composer.Card.Bounds.Y || chats.Voice.Bar.Bounds.Bottom > chats.Composer.Card.Bounds.Bottom || chats.Composer.Input.IsVisible)
            throw new InvalidOperationException("Voice recording is not integrated into the composer surface.");
        CaptureUiPreview("chats-synthetic-recording");
        var synthetic = (SyntheticChatRecorder)chats.Voice.Recorder;
        var beforePeak = chats.Voice.Wave.LastLiveFrame;
        var livePositions = new List<double>();
        void SampleLivePosition() => livePositions.Add(chats.Voice.Wave.LivePosition);
        Window.FrameRendered += SampleLivePosition;
        synthetic.AppendLevel(.005f,2);
        await WaitForLikedLayoutAsync(()=>chats.Voice.Wave.IsLive && chats.Voice.Wave.LastLiveFrame >= beforePeak+2);
        synthetic.AppendLevel(.7f,4);
        await WaitForLikedLayoutAsync(()=>chats.Voice.Wave.LastLiveFrame >= beforePeak+6);
        if (chats.Voice.Wave.LiveFrameCount<6) throw new InvalidOperationException("Live PCM did not reach the recording waveform.");
        await WaitForLikedLayoutAsync(()=>!chats.Voice.Wave.IsScrolling);
        Window.FrameRendered -= SampleLivePosition;
        if (livePositions.Count<3 || livePositions.Zip(livePositions.Skip(1)).Any(pair=>pair.Second<pair.First-.00001) || !livePositions.Any(p=>Math.Abs(p-Math.Round(p))>.05))
            throw new InvalidOperationException("Live voice bars moved backwards or advanced only in whole capture packets.");
        await WaitForLoginFrameAsync();
        if (chats.Voice.Wave.Bounds.Right > chats.Voice.Time.Bounds.X-4)
            throw new InvalidOperationException($"The live waveform overlaps its timer: wave={chats.Voice.Wave.Bounds}, timer={chats.Voice.Time.Bounds}.");
        CaptureUiPreview("chats-live-voice-wave");
        chats.Voice.Recorder.Pause(); var pausedFrame=chats.Voice.Wave.LastLiveFrame;
        synthetic.AppendLevel(1,3); await Task.Delay(100);
        if (chats.Voice.Wave.LastLiveFrame!=pausedFrame) throw new InvalidOperationException("Paused capture kept advancing its live waveform.");
        chats.Voice.Refresh();await chats.Voice.Recorder.ResumeAsync();
        synthetic.FinishReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishingVoice=chats.Voice.StopAsync();await Task.Delay(180);
        if (!chats.Voice.Bar.IsVisible || chats.Composer.Layout.VoiceAmount<.99 || chats.Composer.Input.IsVisible)
            throw new InvalidOperationException("Encoding a stopped recording flashed the text editor before its preview.");
        synthetic.FinishReady.TrySetResult();await finishingVoice;
        if(chats.Voice.Draft==null||!File.Exists(chats.Voice.Draft.Path))throw new InvalidOperationException("Voice draft was not saved.");
        await WaitForLikedLayoutAsync(()=>!chats.Voice.Wave.IsLive && chats.Voice.Wave.PeakCount>0 && chats.Voice.Wave.ActualWidth>100);
        await WaitForLoginFrameAsync();CaptureUiPreview("chats-paused-voice-wave");
        var progressFrames = new List<double>();
        void SampleVoiceProgress() => progressFrames.Add(chats.Voice.Wave.DisplayedProgress);
        Window.FrameRendered += SampleVoiceProgress;
        chats.Voice.Wave.Progress = .82;
        await WaitForLikedLayoutAsync(() => !chats.Voice.Wave.ProgressAnimating);
        Window.FrameRendered -= SampleVoiceProgress;
        if (!progressFrames.Any(p => p > .02 && p < .8) || Math.Abs(chats.Voice.Wave.DisplayedProgress-.82)>.001)
            throw new InvalidOperationException("Stopped voice preview jumped to its new waveform position.");
        progressFrames.Clear(); Window.FrameRendered += SampleVoiceProgress;
        chats.Voice.Wave.Progress = .2;
        await WaitForLikedLayoutAsync(() => !chats.Voice.Wave.ProgressAnimating);
        Window.FrameRendered -= SampleVoiceProgress;
        if (!progressFrames.Any(p => p > .22 && p < .8) || Math.Abs(chats.Voice.Wave.DisplayedProgress-.2)>.001)
            throw new InvalidOperationException("Backward voice seek did not animate to its paused position.");
        CaptureUiPreview("chats-paused-voice-progress");
        var draftPath=chats.Voice.Draft.Path;chats.Composer.SaveDraft();
        if(new ChatWorkspaceStore(dataPaths,42).Load().Drafts?.GetValueOrDefault(90)?.Voice?.Path!=draftPath)throw new InvalidOperationException("Voice draft was not durable across a fresh store.");
        await chats.Data.SelectAsync(transport.Third);await chats.Data.SelectAsync(transport.Other);
        if(chats.Voice.Draft?.Path!=draftPath)throw new InvalidOperationException("Changing dialog lost voice draft.");
        await WaitForLikedLayoutAsync(()=>!chats.Composer.Layout.IsChangingMode);
        voiceFrames.Clear();Window.FrameRendered+=SampleVoiceMode;
        await chats.Voice.DeleteAsync();if(File.Exists(draftPath))throw new InvalidOperationException("Deleting recording left private draft file.");
        await WaitForLikedLayoutAsync(()=>!chats.Composer.Layout.IsChangingMode && !chats.Voice.Bar.IsVisible);
        Window.FrameRendered-=SampleVoiceMode;
        if (!voiceFrames.Any(frame=>frame.Amount>.02 && frame.Amount<.98 && frame.Text>.02 && frame.Voice>.02))
            throw new InvalidOperationException("Discarding voice capture did not fade back to the editor.");
        chats.Composer.ReplyTo(target);await chats.Voice.ContinueAsync();await chats.Voice.StopAsync();await chats.Composer.SendAsync();
        await WaitForLikedLayoutAsync(()=>chats.ChatRows.Any(r=>r.Bound&&r.Attachments.FindVisualChild<ChatVoiceCard>() is ChatVoiceCard {ActualHeight:>0}&&!r.Content.IsResizing&&r.Motion.Opacity>.99));
        var voiceMessage=chats.Data.Messages.Last(m=>ChatMediaReference.Parse(m.Body)!=null);
        var voiceRow = chats.ChatRows.Single(r=>r.Bound && r.Message?.Id == voiceMessage.Id);
        var voiceCard = (ChatVoiceCard)voiceRow.Attachments.FindVisualChild<ChatVoiceCard>()!;
        if (voiceCard.FindVisualChild<Button>() is not Button { StyleName: TrackButtons.Glass } ||
            voiceCard.DurationLabel.Foreground is not { R: 255, G: 255, B: 255, A: < 255 })
            throw new InvalidOperationException("Voice message lost its glass playback button or translucent white duration.");
        if (Math.Abs(voiceRow.Time.Bounds.Bottom-voiceCard.DurationLabel.Bounds.Bottom)>2/Window.DpiScale ||
            voiceCard.DurationLabel.Bounds.Right>voiceRow.Footer.Bounds.X-4)
            throw new InvalidOperationException("Voice duration and sent time do not share a row or overlap each other.");
        if(chats.Attachments.Cache.Find(voiceMessage)?.Reply?.MessageId!=target.Id)throw new InvalidOperationException("Voice attachment lost its linked reply.");
        CaptureUiPreview("chats-synthetic-voice-message");
        await chats.Data.History!.SaveDialogsAsync(chats.Data.Conversations);chats.RememberChatThread();chats.Composer.SaveDraft();
        // A workspace saved by an older version can still have Favorites selected.
        chats.Data.Workspace = chats.Data.Workspace with
        {
            Favorites = [new(transport.Other.Id, target, DateTimeOffset.UtcNow)],
            Folders = [new("music", "Музыка", [transport.Third.Id])],
            SavedOpen = true
        };
        chats.Data.SaveWorkspace();
        var previousHistory=chats.Data.History;chats.ResetChats();await previousHistory.DisposeAsync();
        pageCoordinator.Begin(new(Page.Home));await WaitForLoginFrameAsync();
        transport.DelayThread=true;transport.ThreadReady=null;
        var restored=chats.OpenAsync();
        await WaitForLikedLayoutAsync(()=>transport.ThreadReady!=null&&chats.Data.Recipient?.Id==90&&chats.chatMessageItems.Count>0&&!chats.chatThreadLoading.Skeleton.IsVisible);
        CaptureUiPreview("chats-cold-cache-before-network");
        transport.ThreadReady!.SetResult();await restored;chats.PollTimer.Stop();
        var restoredIds=chats.chatMessageItems.Select(m=>m.Id).ToArray();
        transport.FailReads=true;await chats.Data.RefreshAsync();
        if(!restoredIds.SequenceEqual(chats.chatMessageItems.Select(m=>m.Id)))throw new InvalidOperationException("Offline refresh discarded restored history.");
        chats.Search.OpenGlobal(); chats.Search.Field.Text="Связанный"; await chats.Search.SearchSidebarAsync();
        me=new(){Id=7,Username="Другой аккаунт"};await chats.Data.EnsureAccountAsync();await chats.Data.RestoreHistoryAsync();
        if(chats.chatMessageItems.Count!=0||chats.Data.Workspace.Favorites.Length!=0||chats.Data.Recipient!=null||chats.Search.GlobalSearchResults.Children.Count!=0||chats.Search.Field.Text.Length!=0||chats.Search.GlobalSearchFrame.IsVisible||chats.Columns.DetailsOpen)throw new InvalidOperationException("Account switch exposed previous chats.");
        me=new(){Id=42,Username="Ты"};await chats.Data.EnsureAccountAsync();await chats.Data.RestoreHistoryAsync();chats.PollTimer.Stop();transport.FailReads=false;
        if(chats.Data.Recipient?.Id!=90||chats.Data.Workspace.Favorites.Length!=1||chats.Data.Workspace.Folders.Length!=1||chats.chatInboxItems.Count!=2)throw new InvalidOperationException("Account return lost durable favorites or last conversation.");
        Console.WriteLine("UI_CHAT_WORKSPACE_OK: hidden folders/favorites, legacy workspace restoration, pins, selection, replies, reactions, FTS, dock/overlay, Escape and synthetic voice drafts");
    }

    private void VerifyChatReferenceGeometry(bool detailsOpen)
    {
        var tolerance=2/Window.DpiScale;
        var viewport=Window.ClientSize.Width;
        var inbox=(FrameworkElement)chats.Columns.Children[0];
        var stage=(FrameworkElement)chats.Columns.Children[1];
        var docked=detailsOpen && viewport>=1480;
        if(Math.Abs(chats.Columns.ActualWidth-(viewport-32))>tolerance || Math.Abs(chats.Columns.Bounds.X-16)>tolerance ||
            inbox.IsVisible && Math.Abs(inbox.ActualWidth-360)>tolerance)
            throw new InvalidOperationException($"Chat outer/left geometry differs at {viewport}: columns={chats.Columns.Bounds}, inbox={inbox.Bounds}.");
        var start=chats.Columns.Bounds.X+(inbox.IsVisible ? 376 : 0);
        var end=chats.Columns.Bounds.Right-(docked ? 376 : 0);
        var expectedWidth=Math.Min(696,end-start);
        var expectedCenter=(start+end)/2;
        foreach(var chrome in new FrameworkElement[]{chats.chatIdentityCard,chats.Composer.Card})
            if(Math.Abs(chrome.ActualWidth-expectedWidth)>tolerance || Math.Abs(chrome.Bounds.X+chrome.ActualWidth/2-expectedCenter)>tolerance)
                throw new InvalidOperationException($"Chat chrome no longer shares the reference reading column at {viewport}: actual={chrome.Bounds}, expected center={expectedCenter}, width={expectedWidth}.");
        if(Math.Abs(stage.Bounds.X-start)>tolerance || detailsOpen &&
            (Math.Abs(chats.Info.Card.ActualWidth-360)>tolerance || Math.Abs(chats.Info.Card.Bounds.Right-chats.Columns.Bounds.Right)>tolerance))
            throw new InvalidOperationException("Chat panels do not follow the available workspace edges.");
    }

    private void VerifyChatScrollColumn()
    {
        var viewer = (ScrollViewer)chats.chatMessagesView.FindVisualChild<ScrollViewer>()!;
        var stage = (FrameworkElement)chats.Columns.Children[1];
        if (Math.Abs(viewer.Bounds.Right-stage.Bounds.Right)>1/Window.DpiScale || Math.Abs(viewer.ActualWidth-stage.ActualWidth)>1/Window.DpiScale)
            throw new InvalidOperationException("The history scrollbar follows the reading column instead of the full conversation edge.");
        var bars = new List<ScrollBar>(); VisualTree.Visit(viewer,e=>{if(e is ScrollBar {Orientation:Orientation.Vertical,IsVisible:true} bar)bars.Add(bar);});
        if (bars.Count != 1 || Math.Abs(bars[0].Bounds.Right-stage.Bounds.Right)>1/Window.DpiScale)
            throw new InvalidOperationException("The history scrollbar did not move with the conversation's outer edge.");
        if (chats.Columns.ScrollGutter > 15)
        {
            if (Math.Abs(bars[0].Bounds.Right-chats.Info.Card.Bounds.X)>1/Window.DpiScale || bars[0].Bounds.X < chats.Composer.Card.Bounds.Right)
                throw new InvalidOperationException("Docked history scrollbar overlaps the reading column instead of using the gap next to details.");
            var point = new Point(bars[0].Bounds.X+bars[0].ActualWidth/2, bars[0].Bounds.Y+bars[0].ActualHeight/2);
            if (!ReferenceEquals(chats.Columns.HitTest(point),bars[0]))
                throw new InvalidOperationException("The scrollbar gutter is visible but does not accept pointer input.");
        }
        foreach (var row in chats.ChatRows.Where(r=>r.Bound&&r.Root.ActualWidth>0))
            if (row.Root.ActualWidth>696+1/Window.DpiScale || Math.Abs(row.Root.Bounds.X+row.Root.ActualWidth/2-chats.Composer.Card.Bounds.X-chats.Composer.Card.ActualWidth/2)>2/Window.DpiScale)
                throw new InvalidOperationException("Expanding the history viewport displaced the centered message column.");
    }

    private async Task VerifyChatProfileGradientAsync()
    {
        var library = chats.Info.Library!;
        for (var i = 0; i < 40; i++) library.Add(new TextBlock().Text("Вложение " + i).Height(36));
        var scroll = (ScrollViewer)chats.Info.Card.FindVisualChild<ScrollViewer>()!;
        await WaitForLikedLayoutAsync(() => SmoothScroll.Maximum(scroll) > 500 && !chats.Info.Card.IsArrangeDirty && !chats.Info.MediaTransition.Animating);
        await WaitForLoginFrameAsync();
        var beforeBounds = chats.Info.Card.Bounds; var before = ReadBackground();
        CaptureUiPreview("chats-profile-gradient-before-scroll");
        var offsets = new HashSet<double>();
        void SampleScroll() => offsets.Add(scroll.VerticalOffset);
        Window.FrameRendered += SampleScroll;
        RouteSearchTestWheel(SettingsCenter(scroll), -2);
        await WaitForLikedLayoutAsync(() => scroll.VerticalOffset > 0 && !smoothScrolls[scroll].IsRunning);
        Window.FrameRendered -= SampleScroll;
        if (offsets.Count < 3) throw new InvalidOperationException("The information sidebar did not scroll through intermediate positions.");
        scroll.SetScrollOffsets(0, 180);
        await WaitForLikedLayoutAsync(() => Math.Abs(scroll.VerticalOffset-180)<1 && !scroll.IsArrangeDirty);
        await WaitForLoginFrameAsync();
        var after = ReadBackground();
        if (chats.Info.Card.Bounds != beforeBounds || before.SequenceEqual(after) || Math.Abs(chats.Info.ProfileBackdrop.ScrollOffset-180)>1)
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
        if (chats.Info.ProfileBackdrop.ScrollOffset != 270 || !after.AsSpan(plainStart).SequenceEqual(cleared.AsSpan(plainStart)))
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
            context.BeginFrame(surface); context.Clear(HeaderSurface); Window.Content!.Render(context); context.EndFrame();
            var cpu = (Aprillz.MewUI.Rendering.ICpuPixelSurface)surface;
            var pixels = cpu.GetReadOnlyPixelSpan();
            var x = (int)Math.Round((chats.Info.Card.Bounds.X+6)*dpi);
            var y = (int)Math.Round((chats.Info.Card.Bounds.Y+80)*dpi);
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
