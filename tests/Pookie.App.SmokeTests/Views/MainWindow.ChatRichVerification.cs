using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatMusicPickerAsync()
    {
        artworkLoader.CollectionImages["https://i1.sndcdn.com/chat-music-fixture-t500x500.jpg"] = artworkLoader.LibraryCoverCache[101] = ImageSource.FromBytes(ArtworkFixtureBitmap(160));
        var draft = chats.Composer.Input.Text;
        chats.Composer.ShowAttachMenu();
        await WaitForLikedLayoutAsync(() => chats.Composer.AttachMenu.Reveal > .99);
        RouteWaveformClick(SettingsCenter(((StackPanel)chats.Composer.AttachMenuPanel.Content!).Children.OfType<Button>().First()));
        await WaitForLikedLayoutAsync(() => chats.Music.Dialog.IsOpen && !chats.Music.Dialog.Running && chats.Music.Search.IsFocused && !chats.Music.Loading.Skeleton.IsVisible);
        if (!chats.Music.Field.PlaceholderLabel.IsVisible || chats.Music.Field.PlaceholderLabel.Text != "Найти трек")
            throw new InvalidOperationException("The empty focused track search lost its placeholder.");
        chats.Music.Search.Text = "fixture";
        if (!chats.Music.Loading.Loading || !chats.Music.Loading.Skeleton.IsVisible)
            throw new InvalidOperationException("Typing a music query did not show the loading skeleton.");
        await WaitForLikedLayoutAsync(() => chats.Music.Loading.Loading && chats.Music.Loading.Skeleton.Opacity is > 0 and < 1 &&
            chats.Music.Field.Glyph.Progress is > 0 and < 1);
        await WaitForLikedLayoutAsync(() => chats.Music.Field.Glyph.SpinnerRunning);
        await WaitForLikedLayoutAsync(() => !chats.Music.Dialog.Running && chats.Music.Dialog.HasGlassBackdrop &&
            !chats.Music.Loading.Skeleton.IsVisible && chats.Music.Choices.Children.Count == 1 && chats.Music.Choices.ActualWidth > 100 &&
            VisualTree.Find(chats.Music.Choices, e => e is TextBlock { Text: "Fixture track" }) != null);
        await WaitForLikedLayoutAsync(() => !chats.Music.Field.Glyph.Animating && !chats.Music.Field.Glyph.SpinnerRunning);
        if (chats.Music.Field.PlaceholderLabel.IsVisible || !chats.Music.Field.ClearButton.IsVisible)
            throw new InvalidOperationException("The non-empty search retained its placeholder or lost its clear button.");
        CaptureUiPreview("chats-music-picker");
        var playlists = (Button)VisualTree.Find(chats.Music.Dialog, element => element is Button { StyleName: "section-button" } tab &&
            tab.FindVisualChild<TextBlock>() is TextBlock { Text: "Плейлисты" })!;
        RouteWaveformClick(SettingsCenter(playlists));
        await WaitForLikedLayoutAsync(() => chats.Music.Search.Text == "fixture" && !chats.Music.Loading.Skeleton.IsVisible &&
            chats.Music.Choices.Children.Count == 1 && VisualTree.Find(chats.Music.Choices, e => e is TextBlock { Text: "Fixture playlist" }) != null);
        CaptureUiPreview("chats-music-picker-playlists");
        RouteWaveformClick(SettingsCenter(chats.Music.Choices.Children.OfType<Button>().Single()));
        await WaitForLikedLayoutAsync(() => !chats.Music.Dialog.IsVisible && chats.Composer.Input.IsFocused);
        if (chats.Composer.Input.Text != string.Join('\n', new[] { draft.TrimEnd(), "https://soundcloud.com/fixture/sets/list" }.Where(part => part.Length > 0)))
            throw new InvalidOperationException("Selecting the playlist did not append its link to the draft.");
        chats.Composer.Input.Text = draft;
        await chats.Music.OpenPickerAsync();
        await WaitForLikedLayoutAsync(() => !chats.Music.Dialog.Running);
        var transport = (ChatFixtureTransport)api.BrowserTransport!;
        RouteWaveformClick(SettingsCenter(playlists));
        await WaitForLikedLayoutAsync(() => !chats.Music.Loading.Skeleton.IsVisible && chats.Music.Choices.Children.Count == 2);
        if (chats.Music.Field.PlaceholderLabel.Text != "Найти плейлист" || !chats.Music.Field.PlaceholderLabel.IsVisible)
            throw new InvalidOperationException("The playlist tab did not show its search placeholder.");
        chats.Music.Search.Text = "no-music-matches";
        await WaitForLikedLayoutAsync(() => chats.Music.EmptyArt.IsVisible && !chats.Music.Loading.Skeleton.IsVisible &&
            chats.Music.Choices.Children.Count == 0 && !chats.Music.Field.Glyph.SpinnerRunning);
        CaptureUiPreview("chats-music-picker-no-matches");
        RouteWaveformClick(SettingsCenter(chats.Music.Field.ClearButton));
        await WaitForLikedLayoutAsync(() => chats.Music.Search.IsFocused && chats.Music.Field.PlaceholderLabel.IsVisible &&
            !chats.Music.Field.ClearButton.IsVisible && !chats.Music.EmptyArt.IsVisible && !chats.Music.Loading.Skeleton.IsVisible &&
            chats.Music.Choices.Children.Count == 2);
        var privateRows = chats.Music.Choices.Children.OfType<Button>().ToArray();
        if (transport.PrivateLinkReads.Count != 0 || privateRows.Any(row => TooltipHints.TextFor(row) != "Приватный плейлист" ||
            VisualTree.Find(row, element => element is DockPanel panel && panel.Children.OfType<Image>().Any()) == null))
            throw new InvalidOperationException("Private rows must show locks without fetching any secret link.");
        CaptureUiPreview("chats-picker-private-locks");
        RouteWaveformClick(SettingsCenter(privateRows[0]));
        await WaitForLikedLayoutAsync(() => VisualTree.Find(privateRows[0], element => element is TextBlock text &&
            text.Text.StartsWith("Секретная ссылка недоступна")) != null);
        if (chats.Composer.Input.Text != draft || !chats.Music.Dialog.IsOpen || !transport.PrivateLinkReads.SequenceEqual(new long[] { 123 }))
            throw new InvalidOperationException("A missing secret changed the draft or fetched other playlists.");
        transport.ReturnPrivateLink = true;
        RouteWaveformClick(SettingsCenter(privateRows[0]));
        await WaitForLikedLayoutAsync(() => !chats.Music.Dialog.IsVisible && chats.Composer.Input.IsFocused);
        if (chats.Composer.Input.Text != string.Join('\n', new[] { draft.TrimEnd(), "https://soundcloud.com/fixture/sets/private-123/s-current" }.Where(part => part.Length > 0)) ||
            !transport.PrivateLinkReads.SequenceEqual(new long[] { 123, 123 }))
            throw new InvalidOperationException("Retry did not attach exactly the selected playlist's fresh secret link.");
        chats.Composer.Input.Text = draft;
        await chats.Music.OpenPickerAsync();
        await WaitForLikedLayoutAsync(() => !chats.Music.Dialog.Running);
        RouteChatEscape();
        await WaitForLikedLayoutAsync(() => !chats.Music.Dialog.IsVisible && chats.Composer.Input.IsFocused);
        await chats.Music.OpenPickerAsync();
        await WaitForLikedLayoutAsync(() => !chats.Music.Dialog.Running);
        RouteWaveformClick(new Point(10, 80));
        await WaitForLikedLayoutAsync(() => !chats.Music.Dialog.IsVisible && chats.Composer.Input.IsFocused);
        await chats.Music.OpenPickerAsync();
        await WaitForLikedLayoutAsync(() => !chats.Music.Dialog.Running);
        RouteWaveformClick(SettingsCenter(chats.Music.Dialog.Children.OfType<Button>().Single()));
        await WaitForLikedLayoutAsync(() => !chats.Music.Dialog.IsVisible && chats.Composer.Input.IsFocused);
        if (chats.Composer.Input.Text != draft) throw new InvalidOperationException("Dismissing the music picker changed the draft.");
        await chats.Music.OpenPickerAsync();
        chats.Music.Search.Text = "fixture"; await chats.Music.SearchAsync();
        await WaitForLikedLayoutAsync(() => !chats.Music.Dialog.Running && chats.Music.Choices.Children.Count == 1 && chats.Music.Choices.Children.OfType<Button>().All(b => b.ActualHeight > 0));
        RouteWaveformClick(SettingsCenter(chats.Music.Choices.Children.OfType<Button>().First()));
        await WaitForLikedLayoutAsync(() => !chats.Music.Dialog.IsVisible && chats.Composer.Input.IsFocused);
        var expected = string.Join('\n', new[] { draft.TrimEnd(), "https://soundcloud.com/fixture/track" }.Where(part => part.Length > 0));
        if (chats.Composer.Input.Text != expected)
            throw new InvalidOperationException("Selecting music did not insert a link in the composer.");
        chats.Composer.Input.Text = draft;
    }

    private async Task VerifyChatRichAttachmentsAsync(ChatFixtureTransport transport, ChatFixtureMediaHandler media, bool musicOnly = false)
    {
        var document = media.Add(new(42, 90, "", [new("ghosty-config.txt", "text/plain", new byte[87], true)]));
        transport.AddOwn(document); await chats.Data.RefreshAsync(); chats.RequestChatBottom();
        // Resolving metadata replaces the temporary card. Read the current
        // child only after that replacement and its layout have completed.
        await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Bound && r.Root.FindVisualRoot() == Window &&
            r.Message?.Body == document && r.MediaResolved && !r.Content.IsResizing &&
            r.Attachments.FindVisualChild<ChatFileCard>() is ChatFileCard { IsMeasureDirty: false, IsArrangeDirty: false, ActualHeight: > 0 }));
        var fileRow = chats.ChatRows.First(r => r.Bound && r.Root.FindVisualRoot() == Window && r.Message?.Body == document);
        var fileCard = (ChatFileCard)fileRow.Attachments.FindVisualChild<ChatFileCard>()!;
        if (fileCard.DetailLabel.Text != "87 Б" || fileRow.Bubble.ActualHeight > 72 + 1 / Window.DpiScale || Math.Abs(fileCard.DetailLabel.Bounds.Bottom - fileRow.Time.Bounds.Bottom) > 1)
            throw new InvalidOperationException($"Document bubble lost its compact file/size/time layout: detail={fileCard.DetailLabel.Text}, bubble={fileRow.Bubble.Bounds}, detailBounds={fileCard.DetailLabel.Bounds}, time={fileRow.Time.Bounds}, content={fileRow.Content.Bounds}, attachments={fileRow.Attachments.Bounds}, file={fileCard.Bounds}, dirty={fileCard.IsMeasureDirty}/{fileCard.IsArrangeDirty}, parent={fileCard.Parent?.GetType().Name}.");
        var photo = Fixture("chat-small.png");
        var asFile = media.Add(new(90, 42, "", [new("photo.png", "image/png", photo, true)]));
        transport.AddIncoming(asFile); await chats.Data.RefreshAsync(); chats.RequestChatBottom();
        try
        {
            await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Bound && r.Root.FindVisualRoot() == Window && r.Message?.Body == asFile && !r.Content.IsResizing && r.Motion.Opacity > .99 &&
                r.Attachments.FindVisualChild<ChatFileCard>() is ChatFileCard && r.Bubble.ActualHeight <= 72 + 1 / Window.DpiScale));
        }
        catch (Exception error)
        {
            var incoming = chats.ChatRows.FirstOrDefault(r => r.Message?.Body == asFile);
            var ancestors = new List<string>();
            for (Element? element = incoming?.Attachments.FindVisualChild<ChatFileCard>(); element != null; element = element.Parent)
                ancestors.Add($"{element.GetType().Name}:{element.IsMeasureDirty}/{element.IsArrangeDirty}:{element.Bounds}");
            Console.Error.WriteLine("DOCUMENT_LAYOUT_CHAIN: " + string.Join(" -> ", ancestors));
            throw new InvalidOperationException($"Incoming document: found={incoming != null}, bound={incoming?.Bound}, rooted={incoming?.Root.FindVisualRoot() == Window}, resolved={incoming?.MediaResolved}, resizing={incoming?.Content.IsResizing}, opacity={incoming?.Motion.Opacity}, bubble={incoming?.Bubble.Bounds}, content={incoming?.Content.Bounds}, file={incoming?.Attachments.FindVisualChild<ChatFileCard>()?.Bounds}, photo={incoming?.Content.PhotoMode}, scrolling={chats.chatScroll.ToBottom}, restore={chats.chatScroll.RestoreOffset}, follow={chats.chatScroll.Following}, queued={chats.MediaView.LayoutQueued}/{chats.MediaView.PendingLayout.Count}.", error);
        }
        if (chats.ChatRows.First(r => r.Message?.Body == asFile).Content.PhotoMode) throw new InvalidOperationException("An image sent as a document became a photo.");
        Console.WriteLine("CHAT_DOCUMENT_LAYOUT_OK: resolved replacement cards are measured and resize transitions finish");
        await WaitForLikedLayoutAsync(() => chats.inboxView.Visuals.Any(pair => pair.Value.Preview.Text == "photo.png" && pair.Value.PreviewGlyph == "file" && pair.Value.PreviewIcon.IsVisible));
        CaptureUiPreview("chats-documents");
        Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
        chats.Composer.ShowAttachMenu();
        if (!chats.Composer.AttachMenu.IsOpen) throw new InvalidOperationException("Attachment choices did not open.");
        var choices = ((StackPanel)chats.Composer.AttachMenuPanel.Content!).Children.OfType<Button>()
            .Select(b => ((TextBlock)b.FindVisualChild<TextBlock>()!).Text).ToArray();
        if (!choices.SequenceEqual(new[] { "Трек или плейлист", "Документ", "Фото или видео" })) throw new InvalidOperationException("Attachment choices are incomplete.");
        await WaitForLikedLayoutAsync(() => chats.Composer.AttachMenuPanel.ActualHeight > 100 && chats.Composer.AttachMenu.Reveal > .99);
        if (Math.Abs(chats.Composer.AttachMenuPanel.Bounds.X - chats.Composer.Card.Bounds.X) > 1 ||
            Math.Abs(chats.Composer.Card.Bounds.Y - chats.Composer.AttachMenuPanel.Bounds.Bottom - 11) > 1 ||
            chats.Composer.AttachMenuPanel.Background != chats.Composer.Card.Background)
            throw new InvalidOperationException("Attachment menu lost its composer alignment, gap or surface.");
        if (chats.Composer.AttachMenu.HitTest(new Point(chats.Composer.AttachButton.Bounds.X + 10, chats.Composer.AttachButton.Bounds.Y + 10)) != null)
            throw new InvalidOperationException("Attachment overlay intercepts the paperclip.");
        CaptureUiPreview("chats-attachment-menu"); chats.Composer.CloseAttachMenu();
        await WaitForLikedLayoutAsync(() => !chats.Composer.AttachMenu.IsVisible);
        chats.Composer.FilePickerOpen = true; chats.Composer.ShowAttachMenu();
        if (chats.Composer.AttachMenu.IsOpen) throw new InvalidOperationException("Attachment menu reopened over the file picker.");
        chats.Composer.FilePickerOpen = false;
        await VerifyChatMusicPickerAsync();
        waveformRequests["https://wave.sndcdn.com/chat-track-fixture.json"] = Task.FromResult<float[]?>(Enumerable.Range(0, 300)
            .Select(i => (float)(.2 + .7 * Math.Abs(Math.Sin(i * .41)) * (.3 + .7 * Math.Abs(Math.Sin(i * .027))))).ToArray());
        transport.AddOwn("Послушай\nhttps://soundcloud.com/fixture/track");
        transport.AddIncoming("https://soundcloud.com/fixture/sets/list"); await chats.Data.RefreshAsync();
        await WaitForLikedLayoutAsync(() => chats.Music.Cache.Count >= 2 && chats.ChatRows.Any(r => r.Body.Text == "Послушай" && r.Attachments.IsVisible));
        await WaitForLikedLayoutAsync(() => chats.inboxView.Visuals.Any(pair => pair.Value.PreviewGlyph == "music-notes" && pair.Value.PreviewIcon.IsVisible));
        await Task.Delay(250); CaptureUiPreview("chats-music-cards");
        await VerifyChatMusicCardsAsync();
        await VerifyChatMusicComposerAsync();
        await VerifyChatMusicAttachmentsAsync(transport);
        await VerifyChatMusicLoadingAsync(transport);
        if (musicOnly) return;
        foreach (var extension in new[] { "mp4", "webm", "mov", "mkv", "avi" })
            if (!ChatAttachmentDraft.MediaType("clip." + extension).StartsWith("video/", StringComparison.Ordinal)) throw new InvalidOperationException("Missing video MIME: " + extension);
        var videoPath = Path.Combine(Path.GetTempPath(), "pookie-video-preview-" + Guid.NewGuid().ToString("N") + ".mp4");
        try
        {
            await File.WriteAllBytesAsync(videoPath, Fixture("chat-video-portrait.mp4"));
            await chats.Composer.AddFilesAsync([videoPath]);
            try { await WaitForLikedLayoutAsync(() => chats.Composer.AttachmentPreview.Source != null && chats.Composer.AttachmentPreview.ActualWidth > 0); }
            catch (Exception error)
            {
                throw new InvalidOperationException($"Video composer poster: source={chats.Composer.AttachmentPreview.Source != null}, width={chats.Composer.AttachmentPreview.ActualWidth}, files={chats.Composer.AttachmentDraft.Files.Length}, sending={chats.Composer.Sending}, importing={chats.Composer.Importing}, size={chats.Composer.AttachmentDraft.ImageSize}, status={chats.ThreadStatus.Value}.", error);
            }
            if (Math.Abs(chats.Composer.AttachmentPreview.ActualWidth - 44) > 1 / Window.DpiScale || Math.Abs(chats.Composer.AttachmentPreview.ActualHeight - 44) > 1 / Window.DpiScale || chats.Composer.AttachmentDraft.ImageSize is not { Height: >= 470 })
                throw new InvalidOperationException("The video attachment is missing its square composer poster.");
            CaptureUiPreview("chats-video-composer");
        }
        finally { chats.Composer.ClearAttachments(); File.Delete(videoPath); }
        var video = media.Add(new(90, 42, "Посмотри", [new("clip.mp4", "video/mp4", Fixture("chat-video-portrait.mp4"))]));
        transport.AddIncoming(video); await chats.Data.RefreshAsync();
        await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Message?.Body == video && r.MediaResolved && r.Attachments.FindVisualChild<ChatVideoFrame>() is ChatVideoFrame));
        var videoRow = chats.ChatRows.First(r => r.Message?.Body == video);
        var videoFrame = (ChatVideoFrame)videoRow.Attachments.FindVisualChild<ChatVideoFrame>()!;
        Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
        await WaitForLikedLayoutAsync(() => videoFrame.Playing);
        await WaitForLikedLayoutAsync(() => !videoRow.Content.IsResizing && videoRow.Motion.Opacity > .99);
        if (!videoRow.Content.PhotoMode || videoFrame.ActualHeight < 470 || videoFrame.Picture.ToolTip != null || TooltipHints.TextFor(videoFrame.Picture) != null)
            throw new InvalidOperationException("Portrait video lost its media geometry or acquired a tooltip.");
        CaptureUiPreview("chats-video-inline");
        var focusProbe = new Window().Title("Pookie video focus test").Fixed(240, 120).Content(new Border());
        try
        {
            focusProbe.Show(Window); await WaitForLoginFrameAsync(); focusProbe.Activate();
            await WaitForLikedLayoutAsync(() => !Window.IsActive && !videoFrame.Playing);
            if (videoFrame.PlayPromptVisible) throw new InvalidOperationException("Temporarily stopped autoplay acquired a central play button.");
        }
        finally { focusProbe.Close(); Window.Activate(); }
        await WaitForLikedLayoutAsync(() => Window.IsActive && videoFrame.Playing);
        await WaitForLoginFrameAsync(); await Task.Delay(100); RememberNativeChatVideoBackdrop();
        var downloadsBeforeOpen = media.Downloads;
        var opening = ObserveChatVideoOpeningAsync(() => chats.Viewer.ActivateAsync(videoRow.Message!.Id, 0));
        if (chats.Viewer.Status.Text.Length != 0 || chats.Viewer.Image.Source == null)
            throw new InvalidOperationException("Opening a cached video showed loading instead of its existing poster.");
        await opening;
        await WaitForLikedLayoutAsync(() => chats.Viewer.Version > 0 && chats.Viewer.Surface.Reveal > .999);
        await WaitForLikedLayoutAsync(() => !videoFrame.Playing);
        if (videoFrame.PlayPromptVisible) throw new InvalidOperationException("Opening the viewer added a play button to the inline preview.");
        await WaitForLikedLayoutAsync(() => chats.Viewer.Controls.ActualWidth is >= 420 and <= 450);
        var gearGlyph = (Image)chats.Viewer.Gear.FindVisualChild<Image>()!;
        if (Math.Abs(chats.Viewer.MuteIcon.Bounds.X - chats.Viewer.Time.Bounds.X) > 1 || Math.Abs(gearGlyph.Bounds.Right - chats.Viewer.Remaining.Bounds.Right) > 1)
            throw new InvalidOperationException("Video icons do not share their outer insets with the time labels.");
        await Task.Delay(2200);
        if (!chats.Viewer.Controls.IsVisible || chats.Viewer.Controls.Opacity != 1) throw new InvalidOperationException("Video controls disappeared while idle.");
        CaptureUiPreview("chats-video-player"); VerifyNativeChatVideoBackdrop();
        chats.Viewer.Volume.Value = 37; chats.Viewer.SetRate(1.5);
        if (chats.Viewer.Session!.PlaybackSettings() is not { Volume: 37, Rate: > 1.49 and < 1.51 }) throw new InvalidOperationException("Video volume/rate controls did not reach the decoder.");
        chats.Viewer.SetMuted(true); chats.Viewer.SetMuted(false);
        chats.Viewer.SetSpeedMenu(true);
        await WaitForLikedLayoutAsync(() => chats.Viewer.SpeedMenu.Opacity > .99);
        if (chats.Viewer.RateChoices.Count != 6 || chats.Viewer.RateChoices[1.5].Check.Opacity != 1 || chats.Viewer.RateChoices.Values.Count(c => c.Check.Opacity == 1) != 1)
            throw new InvalidOperationException("Speed presets lost their descriptive rows or unique selection.");
        chats.Viewer.SpeedSlider.Value = 1.35;
        if (!chats.Viewer.SpeedOpen || chats.Viewer.RateChoices.Values.Any(c => c.Check.Opacity != 0) || Math.Abs(chats.Viewer.Session.PlaybackSettings().Rate - 1.35) > .01)
            throw new InvalidOperationException("Custom speed slider closed its menu or failed to reach the decoder.");
        chats.Viewer.SetRate(1.5, closeMenu: false);
        CaptureUiPreview("chats-video-speed"); chats.Viewer.SetSpeedMenu(false);
        var beforeExpand = chats.Viewer.Image.Bounds;
        chats.Viewer.SetExpanded(true);
        await WaitForLikedLayoutAsync(() => chats.Viewer.Expansion > .05 && chats.Viewer.Expansion < .95);
        if (chats.Viewer.Image.Bounds.Height <= beforeExpand.Height || chats.Viewer.Image.Bounds.Height >= chats.Viewer.Surface.Bounds.Height)
            throw new InvalidOperationException("Video enlargement did not pass through an intermediate geometry.");
        await WaitForLikedLayoutAsync(() => chats.Viewer.Expansion > .999);
        await WaitForLoginFrameAsync(); await Task.Delay(100); VerifyNativeChatVideoBackdrop(0);
        CaptureUiPreview("chats-video-expanded");
        chats.Viewer.Interaction = DateTimeOffset.UtcNow.AddSeconds(-5); chats.Viewer.RefreshControlVisibility();
        await WaitForLikedLayoutAsync(() => chats.Viewer.Controls.Opacity < .01 && chats.Viewer.Previous.Opacity < .01 && chats.Viewer.Next.Opacity < .01);
        chats.Viewer.RevealControls(); await WaitForLikedLayoutAsync(() => chats.Viewer.Controls.Opacity > .99 && chats.Viewer.Previous.Opacity > .99 && chats.Viewer.Next.Opacity > .99);
        chats.Viewer.SetExpanded(false); await WaitForLikedLayoutAsync(() => chats.Viewer.Expansion < .001);
        chats.Viewer.SetRate(1); chats.Viewer.Volume.Value = 100;
        chats.Viewer.Close();
        await WaitForLikedLayoutAsync(() => chats.Viewer.Surface.Reveal is > .05 and < .95);
        if (chats.Viewer.Image.Source == null) throw new InvalidOperationException("Closing fade discarded the video frame early.");
        await chats.Viewer.Closing;
        for (var reopen = 0; reopen < 3; reopen++)
        {
            await WaitForLoginFrameAsync();
            opening = ObserveChatVideoOpeningAsync(() => chats.Viewer.ActivateAsync(videoRow.Message!.Id, 0));
            if (chats.Viewer.Status.Text.Length != 0 || chats.Viewer.Image.Source == null) throw new InvalidOperationException("Reopening video discarded the cached poster.");
            await opening;
            await WaitForLikedLayoutAsync(() => chats.Viewer.Version > 0 && chats.Viewer.Controls.ActualWidth is >= 420 and <= 450 && chats.Viewer.Surface.Reveal > .999);
            await WaitForLoginFrameAsync(); await Task.Delay(100); VerifyNativeChatVideoBackdrop();
            CaptureUiPreview("chats-video-reopened-" + reopen); chats.Viewer.Close(); await chats.Viewer.Closing;
        }
        await ObserveChatVideoOpeningAsync(() => chats.Viewer.ActivateAsync(videoRow.Message!.Id, 0));
        chats.Viewer.SetExpanded(true); await WaitForLikedLayoutAsync(() => chats.Viewer.Expansion is > .1 and < .9);
        var replacingExpansion = chats.Viewer.Expansion;
        opening = chats.Viewer.ActivateAsync(videoRow.Message!.Id, 0);
        if (Math.Abs(chats.Viewer.Expansion - replacingExpansion) > .001)
            throw new InvalidOperationException("Replacing video reset an in-progress enlargement.");
        await opening; await WaitForLikedLayoutAsync(() => chats.Viewer.Expansion == 1 && !chats.Viewer.ExpansionClock.IsRunning);
        opening = chats.Viewer.ActivateAsync(videoRow.Message!.Id, 0);
        if (chats.Viewer.Surface.Reveal != 1 || chats.Viewer.Expansion != 1)
            throw new InvalidOperationException("Replacing an enlarged video reset its backdrop or replayed the opening fade.");
        await opening;
        chats.Viewer.SetExpanded(false); await WaitForLikedLayoutAsync(() => chats.Viewer.Expansion < .001);
        chats.Viewer.Close(); await WaitForLikedLayoutAsync(() => chats.Viewer.Surface.Reveal is > .1 and < .9);
        var closingReveal = chats.Viewer.Surface.Reveal;
        opening = ObserveChatVideoOpeningAsync(() => chats.Viewer.ActivateAsync(videoRow.Message!.Id, 0));
        if (Math.Abs(chats.Viewer.Surface.Reveal - closingReveal) > .001)
            throw new InvalidOperationException("Quick reopening reset the current backdrop fade.");
        await opening; chats.Viewer.Close(); await chats.Viewer.Closing;
        if (media.Downloads != downloadsBeforeOpen) throw new InvalidOperationException("Reopening cached video downloaded the media again.");
        if (chats.Viewer.Session != null || chats.Viewer.Image.Source != null || chats.Viewer.Bitmap != null) throw new InvalidOperationException("Closing video retained decoder/frame resources.");
        await VerifyChatVideoMusicAsync(videoRow.Message!.Id);
        await VerifyChatImagePreviewAsync(transport, media);
        VerifyChatVideoDirtyClip();
        if (Environment.GetEnvironmentVariable("POOKIE_CHAT_VIDEO_FIXTURE") is { Length: > 0 } playbackFixture)
            await VerifyChatVideoPlaybackBackdropAsync(playbackFixture);
        static byte[] Fixture(string name)
        {
            using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("Pookie.TestFixtures.Media." + name)!;
            using var output = new MemoryStream(); stream.CopyTo(output); return output.ToArray();
        }
    }
}
