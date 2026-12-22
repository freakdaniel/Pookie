using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatMusicPickerAsync()
    {
        _artwork.Loader.CollectionImages["https://i1.sndcdn.com/chat-music-fixture-t500x500.jpg"] = _artwork.Loader.LibraryCoverCache[101] = ImageSource.FromBytes(ArtworkFixtureBitmap(160));
        var draft = _chat.Page.Composer.Input.Text;
        _chat.Page.Composer.ShowAttachMenu();
        await WaitForLikedLayoutAsync(() => _chat.Page.Composer.AttachMenu.Reveal > .99);
        RouteWaveformClick(SettingsCenter(((StackPanel)_chat.Page.Composer.AttachMenuPanel.Content!).Children.OfType<Button>().First()));
        await WaitForLikedLayoutAsync(() => _chat.Page.Music.Dialog.IsOpen && !_chat.Page.Music.Dialog.Running && _chat.Page.Music.Search.IsFocused && !_chat.Page.Music.Loading.Skeleton.IsVisible);
        if (!_chat.Page.Music.Field.PlaceholderLabel.IsVisible || _chat.Page.Music.Field.PlaceholderLabel.Text != "Найти трек")
            throw new InvalidOperationException("The empty focused track search lost its placeholder.");
        _chat.Page.Music.Search.Text = "fixture";
        if (!_chat.Page.Music.Loading.Loading || !_chat.Page.Music.Loading.Skeleton.IsVisible)
            throw new InvalidOperationException("Typing a music query did not show the loading skeleton.");
        await WaitForLikedLayoutAsync(() => _chat.Page.Music.Loading.Loading && _chat.Page.Music.Loading.Skeleton.Opacity is > 0 and < 1 &&
            _chat.Page.Music.Field.Glyph.Progress is > 0 and < 1);
        await WaitForLikedLayoutAsync(() => _chat.Page.Music.Field.Glyph.SpinnerRunning);
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Dialog.Running && _chat.Page.Music.Dialog.HasGlassBackdrop &&
            !_chat.Page.Music.Loading.Skeleton.IsVisible && _chat.Page.Music.Choices.Children.Count == 1 && _chat.Page.Music.Choices.ActualWidth > 100 &&
            VisualTree.Find(_chat.Page.Music.Choices, e => e is TextBlock { Text: "Fixture track" }) != null);
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Field.Glyph.Animating && !_chat.Page.Music.Field.Glyph.SpinnerRunning);
        if (_chat.Page.Music.Field.PlaceholderLabel.IsVisible || !_chat.Page.Music.Field.ClearButton.IsVisible)
            throw new InvalidOperationException("The non-empty search retained its placeholder or lost its clear button.");
        CaptureUiPreview("chats-music-picker");
        var playlists = (Button)VisualTree.Find(_chat.Page.Music.Dialog, element => element is Button { StyleName: "section-button" } tab &&
            tab.FindVisualChild<TextBlock>() is TextBlock { Text: "Плейлисты" })!;
        RouteWaveformClick(SettingsCenter(playlists));
        await WaitForLikedLayoutAsync(() => _chat.Page.Music.Search.Text == "fixture" && !_chat.Page.Music.Loading.Skeleton.IsVisible &&
            _chat.Page.Music.Choices.Children.Count == 1 && VisualTree.Find(_chat.Page.Music.Choices, e => e is TextBlock { Text: "Fixture playlist" }) != null);
        CaptureUiPreview("chats-music-picker-playlists");
        RouteWaveformClick(SettingsCenter(_chat.Page.Music.Choices.Children.OfType<Button>().Single()));
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Dialog.IsVisible && _chat.Page.Composer.Input.IsFocused);
        if (_chat.Page.Composer.Input.Text != string.Join('\n', new[] { draft.TrimEnd(), "https://soundcloud.com/fixture/sets/list" }.Where(part => part.Length > 0)))
            throw new InvalidOperationException("Selecting the playlist did not append its link to the draft.");
        _chat.Page.Composer.Input.Text = draft;
        await _chat.Page.Music.OpenPickerAsync();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Dialog.Running);
        var transport = (ChatFixtureTransport)_runtime.Api.BrowserTransport!;
        RouteWaveformClick(SettingsCenter(playlists));
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Loading.Skeleton.IsVisible && _chat.Page.Music.Choices.Children.Count == 2);
        if (_chat.Page.Music.Field.PlaceholderLabel.Text != "Найти плейлист" || !_chat.Page.Music.Field.PlaceholderLabel.IsVisible)
            throw new InvalidOperationException("The playlist tab did not show its search placeholder.");
        _chat.Page.Music.Search.Text = "no-music-matches";
        await WaitForLikedLayoutAsync(() => _chat.Page.Music.EmptyArt.IsVisible && !_chat.Page.Music.Loading.Skeleton.IsVisible &&
            _chat.Page.Music.Choices.Children.Count == 0 && !_chat.Page.Music.Field.Glyph.SpinnerRunning);
        CaptureUiPreview("chats-music-picker-no-matches");
        RouteWaveformClick(SettingsCenter(_chat.Page.Music.Field.ClearButton));
        await WaitForLikedLayoutAsync(() => _chat.Page.Music.Search.IsFocused && _chat.Page.Music.Field.PlaceholderLabel.IsVisible &&
            !_chat.Page.Music.Field.ClearButton.IsVisible && !_chat.Page.Music.EmptyArt.IsVisible && !_chat.Page.Music.Loading.Skeleton.IsVisible &&
            _chat.Page.Music.Choices.Children.Count == 2);
        var privateRows = _chat.Page.Music.Choices.Children.OfType<Button>().ToArray();
        if (transport.PrivateLinkReads.Count != 0 || privateRows.Any(row => TooltipHints.TextFor(row) != "Приватный плейлист" ||
            VisualTree.Find(row, element => element is DockPanel panel && panel.Children.OfType<Image>().Any()) == null))
            throw new InvalidOperationException("Private rows must show locks without fetching any secret link.");
        CaptureUiPreview("chats-picker-private-locks");
        RouteWaveformClick(SettingsCenter(privateRows[0]));
        await WaitForLikedLayoutAsync(() => VisualTree.Find(privateRows[0], element => element is TextBlock text &&
            text.Text.StartsWith("Секретная ссылка недоступна")) != null);
        if (_chat.Page.Composer.Input.Text != draft || !_chat.Page.Music.Dialog.IsOpen || !transport.PrivateLinkReads.SequenceEqual(new long[] { 123 }))
            throw new InvalidOperationException("A missing secret changed the draft or fetched other playlists.");
        transport.ReturnPrivateLink = true;
        RouteWaveformClick(SettingsCenter(privateRows[0]));
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Dialog.IsVisible && _chat.Page.Composer.Input.IsFocused);
        if (_chat.Page.Composer.Input.Text != string.Join('\n', new[] { draft.TrimEnd(), "https://soundcloud.com/fixture/sets/private-123/s-current" }.Where(part => part.Length > 0)) ||
            !transport.PrivateLinkReads.SequenceEqual(new long[] { 123, 123 }))
            throw new InvalidOperationException("Retry did not attach exactly the selected playlist's fresh secret link.");
        _chat.Page.Composer.Input.Text = draft;
        await _chat.Page.Music.OpenPickerAsync();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Dialog.Running);
        RouteChatEscape();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Dialog.IsVisible && _chat.Page.Composer.Input.IsFocused);
        await _chat.Page.Music.OpenPickerAsync();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Dialog.Running);
        RouteWaveformClick(new Point(10, 80));
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Dialog.IsVisible && _chat.Page.Composer.Input.IsFocused);
        await _chat.Page.Music.OpenPickerAsync();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Dialog.Running);
        RouteWaveformClick(SettingsCenter(_chat.Page.Music.Dialog.Children.OfType<Button>().Single()));
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Dialog.IsVisible && _chat.Page.Composer.Input.IsFocused);
        if (_chat.Page.Composer.Input.Text != draft) throw new InvalidOperationException("Dismissing the music picker changed the draft.");
        await _chat.Page.Music.OpenPickerAsync();
        _chat.Page.Music.Search.Text = "fixture"; await _chat.Page.Music.SearchAsync();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Dialog.Running && _chat.Page.Music.Choices.Children.Count == 1 && _chat.Page.Music.Choices.Children.OfType<Button>().All(b => b.ActualHeight > 0));
        RouteWaveformClick(SettingsCenter(_chat.Page.Music.Choices.Children.OfType<Button>().First()));
        await WaitForLikedLayoutAsync(() => !_chat.Page.Music.Dialog.IsVisible && _chat.Page.Composer.Input.IsFocused);
        var expected = string.Join('\n', new[] { draft.TrimEnd(), "https://soundcloud.com/fixture/track" }.Where(part => part.Length > 0));
        if (_chat.Page.Composer.Input.Text != expected)
            throw new InvalidOperationException("Selecting music did not insert a link in the composer.");
        _chat.Page.Composer.Input.Text = draft;
    }

    private async Task VerifyChatRichAttachmentsAsync(ChatFixtureTransport transport, ChatFixtureMediaHandler media, bool musicOnly = false)
    {
        var document = media.Add(new(42, 90, "", [new("ghosty-config.txt", "text/plain", new byte[87], true)]));
        transport.AddOwn(document); await _chat.Page.Data.RefreshAsync(); _chat.Page.Scroll.RequestBottom();
        // Resolving metadata replaces the temporary card. Read the current
        // child only after that replacement and its layout have completed.
        await WaitForLikedLayoutAsync(() => _chat.Page.Messages.Rows.Any(r => r.Bound && r.Root.FindVisualRoot() == Window &&
            r.Message?.Body == document && r.MediaResolved && !r.Content.IsResizing &&
            r.Attachments.FindVisualChild<ChatFileCard>() is ChatFileCard { IsMeasureDirty: false, IsArrangeDirty: false, ActualHeight: > 0 }));
        var fileRow = _chat.Page.Messages.Rows.First(r => r.Bound && r.Root.FindVisualRoot() == Window && r.Message?.Body == document);
        var fileCard = (ChatFileCard)fileRow.Attachments.FindVisualChild<ChatFileCard>()!;
        if (fileCard.DetailLabel.Text != "87 Б" || fileRow.Bubble.ActualHeight > 72 + 1 / Window.DpiScale || Math.Abs(fileCard.DetailLabel.Bounds.Bottom - fileRow.Time.Bounds.Bottom) > 1)
            throw new InvalidOperationException($"Document bubble lost its compact file/size/time layout: detail={fileCard.DetailLabel.Text}, bubble={fileRow.Bubble.Bounds}, detailBounds={fileCard.DetailLabel.Bounds}, time={fileRow.Time.Bounds}, content={fileRow.Content.Bounds}, attachments={fileRow.Attachments.Bounds}, file={fileCard.Bounds}, dirty={fileCard.IsMeasureDirty}/{fileCard.IsArrangeDirty}, parent={fileCard.Parent?.GetType().Name}.");
        var photo = Fixture("chat-small.png");
        var asFile = media.Add(new(90, 42, "", [new("photo.png", "image/png", photo, true)]));
        transport.AddIncoming(asFile); await _chat.Page.Data.RefreshAsync(); _chat.Page.Scroll.RequestBottom();
        try
        {
            await WaitForLikedLayoutAsync(() => _chat.Page.Messages.Rows.Any(r => r.Bound && r.Root.FindVisualRoot() == Window && r.Message?.Body == asFile && !r.Content.IsResizing && r.Motion.Opacity > .99 &&
                r.Attachments.FindVisualChild<ChatFileCard>() is ChatFileCard && r.Bubble.ActualHeight <= 72 + 1 / Window.DpiScale));
        }
        catch (Exception error)
        {
            var incoming = _chat.Page.Messages.Rows.FirstOrDefault(r => r.Message?.Body == asFile);
            var ancestors = new List<string>();
            for (Element? element = incoming?.Attachments.FindVisualChild<ChatFileCard>(); element != null; element = element.Parent)
                ancestors.Add($"{element.GetType().Name}:{element.IsMeasureDirty}/{element.IsArrangeDirty}:{element.Bounds}");
            Console.Error.WriteLine("DOCUMENT_LAYOUT_CHAIN: " + string.Join(" -> ", ancestors));
            throw new InvalidOperationException($"Incoming document: found={incoming != null}, bound={incoming?.Bound}, rooted={incoming?.Root.FindVisualRoot() == Window}, resolved={incoming?.MediaResolved}, resizing={incoming?.Content.IsResizing}, opacity={incoming?.Motion.Opacity}, bubble={incoming?.Bubble.Bounds}, content={incoming?.Content.Bounds}, file={incoming?.Attachments.FindVisualChild<ChatFileCard>()?.Bounds}, photo={incoming?.Content.PhotoMode}, scrolling={_chat.Page.Scroll.State.ToBottom}, restore={_chat.Page.Scroll.State.RestoreOffset}, follow={_chat.Page.Scroll.State.Following}, queued={_chat.Page.MediaView.LayoutQueued}/{_chat.Page.MediaView.PendingLayout.Count}.", error);
        }
        if (_chat.Page.Messages.Rows.First(r => r.Message?.Body == asFile).Content.PhotoMode) throw new InvalidOperationException("An image sent as a document became a photo.");
        Console.WriteLine("CHAT_DOCUMENT_LAYOUT_OK: resolved replacement cards are measured and resize transitions finish");
        await WaitForLikedLayoutAsync(() => _chat.Page.Inbox.View.Visuals.Any(pair => pair.Value.Preview.Text == "photo.png" && pair.Value.PreviewGlyph == "file" && pair.Value.PreviewIcon.IsVisible));
        CaptureUiPreview("chats-documents");
        Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
        _chat.Page.Composer.ShowAttachMenu();
        if (!_chat.Page.Composer.AttachMenu.IsOpen) throw new InvalidOperationException("Attachment choices did not open.");
        var choices = ((StackPanel)_chat.Page.Composer.AttachMenuPanel.Content!).Children.OfType<Button>()
            .Select(b => ((TextBlock)b.FindVisualChild<TextBlock>()!).Text).ToArray();
        if (!choices.SequenceEqual(new[] { "Трек или плейлист", "Документ", "Фото или видео" })) throw new InvalidOperationException("Attachment choices are incomplete.");
        await WaitForLikedLayoutAsync(() => _chat.Page.Composer.AttachMenuPanel.ActualHeight > 100 && _chat.Page.Composer.AttachMenu.Reveal > .99);
        if (Math.Abs(_chat.Page.Composer.AttachMenuPanel.Bounds.X - _chat.Page.Composer.Card.Bounds.X) > 1 ||
            Math.Abs(_chat.Page.Composer.Card.Bounds.Y - _chat.Page.Composer.AttachMenuPanel.Bounds.Bottom - 11) > 1 ||
            _chat.Page.Composer.AttachMenuPanel.Background != _chat.Page.Composer.Card.Background)
            throw new InvalidOperationException("Attachment menu lost its composer alignment, gap or surface.");
        if (_chat.Page.Composer.AttachMenu.HitTest(new Point(_chat.Page.Composer.AttachButton.Bounds.X + 10, _chat.Page.Composer.AttachButton.Bounds.Y + 10)) != null)
            throw new InvalidOperationException("Attachment overlay intercepts the paperclip.");
        CaptureUiPreview("chats-attachment-menu"); _chat.Page.Composer.CloseAttachMenu();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.AttachMenu.IsVisible);
        _chat.Page.Composer.FilePickerOpen = true; _chat.Page.Composer.ShowAttachMenu();
        if (_chat.Page.Composer.AttachMenu.IsOpen) throw new InvalidOperationException("Attachment menu reopened over the file picker.");
        _chat.Page.Composer.FilePickerOpen = false;
        await VerifyChatMusicPickerAsync();
        _rows.WaveformRequests["https://wave.sndcdn.com/chat-track-fixture.json"] = Task.FromResult<float[]?>(Enumerable.Range(0, 300)
            .Select(i => (float)(.2 + .7 * Math.Abs(Math.Sin(i * .41)) * (.3 + .7 * Math.Abs(Math.Sin(i * .027))))).ToArray());
        transport.AddOwn("Послушай\nhttps://soundcloud.com/fixture/track");
        transport.AddIncoming("https://soundcloud.com/fixture/sets/list"); await _chat.Page.Data.RefreshAsync();
        await WaitForLikedLayoutAsync(() => _chat.Page.Music.Cache.Count >= 2 && _chat.Page.Messages.Rows.Any(r => r.Body.Text == "Послушай" && r.Attachments.IsVisible));
        await WaitForLikedLayoutAsync(() => _chat.Page.Inbox.View.Visuals.Any(pair => pair.Value.PreviewGlyph == "music-notes" && pair.Value.PreviewIcon.IsVisible));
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
            await _chat.Page.Composer.AddFilesAsync([videoPath]);
            try { await WaitForLikedLayoutAsync(() => _chat.Page.Composer.AttachmentPreview.Source != null && _chat.Page.Composer.AttachmentPreview.ActualWidth > 0); }
            catch (Exception error)
            {
                throw new InvalidOperationException($"Video composer poster: source={_chat.Page.Composer.AttachmentPreview.Source != null}, width={_chat.Page.Composer.AttachmentPreview.ActualWidth}, files={_chat.Page.Composer.AttachmentDraft.Files.Length}, sending={_chat.Page.Composer.Sending}, importing={_chat.Page.Composer.Importing}, size={_chat.Page.Composer.AttachmentDraft.ImageSize}, status={_chat.Page.ThreadStatus.Value}.", error);
            }
            if (Math.Abs(_chat.Page.Composer.AttachmentPreview.ActualWidth - 44) > 1 / Window.DpiScale || Math.Abs(_chat.Page.Composer.AttachmentPreview.ActualHeight - 44) > 1 / Window.DpiScale || _chat.Page.Composer.AttachmentDraft.ImageSize is not { Height: >= 470 })
                throw new InvalidOperationException("The video attachment is missing its square composer poster.");
            CaptureUiPreview("chats-video-composer");
        }
        finally { _chat.Page.Composer.ClearAttachments(); File.Delete(videoPath); }
        var video = media.Add(new(90, 42, "Посмотри", [new("clip.mp4", "video/mp4", Fixture("chat-video-portrait.mp4"))]));
        transport.AddIncoming(video); await _chat.Page.Data.RefreshAsync();
        await WaitForLikedLayoutAsync(() => _chat.Page.Messages.Rows.Any(r => r.Message?.Body == video && r.MediaResolved && r.Attachments.FindVisualChild<ChatVideoFrame>() is ChatVideoFrame));
        var videoRow = _chat.Page.Messages.Rows.First(r => r.Message?.Body == video);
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
        var opening = ObserveChatVideoOpeningAsync(() => _chat.Page.Viewer.ActivateAsync(videoRow.Message!.Id, 0));
        if (_chat.Page.Viewer.Status.Text.Length != 0 || _chat.Page.Viewer.Image.Source == null)
            throw new InvalidOperationException("Opening a cached video showed loading instead of its existing poster.");
        await opening;
        await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Version > 0 && _chat.Page.Viewer.Surface.Reveal > .999);
        await WaitForLikedLayoutAsync(() => !videoFrame.Playing);
        if (videoFrame.PlayPromptVisible) throw new InvalidOperationException("Opening the viewer added a play button to the inline preview.");
        await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Controls.ActualWidth is >= 420 and <= 450);
        var gearGlyph = (Image)_chat.Page.Viewer.Gear.FindVisualChild<Image>()!;
        if (Math.Abs(_chat.Page.Viewer.MuteIcon.Bounds.X - _chat.Page.Viewer.Time.Bounds.X) > 1 || Math.Abs(gearGlyph.Bounds.Right - _chat.Page.Viewer.Remaining.Bounds.Right) > 1)
            throw new InvalidOperationException("Video icons do not share their outer insets with the time labels.");
        await Task.Delay(2200);
        if (!_chat.Page.Viewer.Controls.IsVisible || _chat.Page.Viewer.Controls.Opacity != 1) throw new InvalidOperationException("Video controls disappeared while idle.");
        CaptureUiPreview("chats-video-player"); VerifyNativeChatVideoBackdrop();
        _chat.Page.Viewer.Volume.Value = 37; _chat.Page.Viewer.SetRate(1.5);
        if (_chat.Page.Viewer.Session!.PlaybackSettings() is not { Volume: 37, Rate: > 1.49 and < 1.51 }) throw new InvalidOperationException("Video volume/rate controls did not reach the decoder.");
        _chat.Page.Viewer.SetMuted(true); _chat.Page.Viewer.SetMuted(false);
        _chat.Page.Viewer.SetSpeedMenu(true);
        await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.SpeedMenu.Opacity > .99);
        if (_chat.Page.Viewer.RateChoices.Count != 6 || _chat.Page.Viewer.RateChoices[1.5].Check.Opacity != 1 || _chat.Page.Viewer.RateChoices.Values.Count(c => c.Check.Opacity == 1) != 1)
            throw new InvalidOperationException("Speed presets lost their descriptive rows or unique selection.");
        _chat.Page.Viewer.SpeedSlider.Value = 1.35;
        if (!_chat.Page.Viewer.SpeedOpen || _chat.Page.Viewer.RateChoices.Values.Any(c => c.Check.Opacity != 0) || Math.Abs(_chat.Page.Viewer.Session.PlaybackSettings().Rate - 1.35) > .01)
            throw new InvalidOperationException("Custom speed slider closed its menu or failed to reach the decoder.");
        _chat.Page.Viewer.SetRate(1.5, closeMenu: false);
        CaptureUiPreview("chats-video-speed"); _chat.Page.Viewer.SetSpeedMenu(false);
        var beforeExpand = _chat.Page.Viewer.Image.Bounds;
        _chat.Page.Viewer.SetExpanded(true);
        await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Expansion > .05 && _chat.Page.Viewer.Expansion < .95);
        if (_chat.Page.Viewer.Image.Bounds.Height <= beforeExpand.Height || _chat.Page.Viewer.Image.Bounds.Height >= _chat.Page.Viewer.Surface.Bounds.Height)
            throw new InvalidOperationException("Video enlargement did not pass through an intermediate geometry.");
        await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Expansion > .999);
        await WaitForLoginFrameAsync(); await Task.Delay(100); VerifyNativeChatVideoBackdrop(0);
        CaptureUiPreview("chats-video-expanded");
        _chat.Page.Viewer.Interaction = DateTimeOffset.UtcNow.AddSeconds(-5); _chat.Page.Viewer.RefreshControlVisibility();
        await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Controls.Opacity < .01 && _chat.Page.Viewer.Previous.Opacity < .01 && _chat.Page.Viewer.Next.Opacity < .01);
        _chat.Page.Viewer.RevealControls(); await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Controls.Opacity > .99 && _chat.Page.Viewer.Previous.Opacity > .99 && _chat.Page.Viewer.Next.Opacity > .99);
        _chat.Page.Viewer.SetExpanded(false); await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Expansion < .001);
        _chat.Page.Viewer.SetRate(1); _chat.Page.Viewer.Volume.Value = 100;
        _chat.Page.Viewer.Close();
        await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Surface.Reveal is > .05 and < .95);
        if (_chat.Page.Viewer.Image.Source == null) throw new InvalidOperationException("Closing fade discarded the video frame early.");
        await _chat.Page.Viewer.Closing;
        for (var reopen = 0; reopen < 3; reopen++)
        {
            await WaitForLoginFrameAsync();
            opening = ObserveChatVideoOpeningAsync(() => _chat.Page.Viewer.ActivateAsync(videoRow.Message!.Id, 0));
            if (_chat.Page.Viewer.Status.Text.Length != 0 || _chat.Page.Viewer.Image.Source == null) throw new InvalidOperationException("Reopening video discarded the cached poster.");
            await opening;
            await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Version > 0 && _chat.Page.Viewer.Controls.ActualWidth is >= 420 and <= 450 && _chat.Page.Viewer.Surface.Reveal > .999);
            await WaitForLoginFrameAsync(); await Task.Delay(100); VerifyNativeChatVideoBackdrop();
            CaptureUiPreview("chats-video-reopened-" + reopen); _chat.Page.Viewer.Close(); await _chat.Page.Viewer.Closing;
        }
        await ObserveChatVideoOpeningAsync(() => _chat.Page.Viewer.ActivateAsync(videoRow.Message!.Id, 0));
        _chat.Page.Viewer.SetExpanded(true); await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Expansion is > .1 and < .9);
        var replacingExpansion = _chat.Page.Viewer.Expansion;
        opening = _chat.Page.Viewer.ActivateAsync(videoRow.Message!.Id, 0);
        if (Math.Abs(_chat.Page.Viewer.Expansion - replacingExpansion) > .001)
            throw new InvalidOperationException("Replacing video reset an in-progress enlargement.");
        await opening; await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Expansion == 1 && !_chat.Page.Viewer.ExpansionClock.IsRunning);
        opening = _chat.Page.Viewer.ActivateAsync(videoRow.Message!.Id, 0);
        if (_chat.Page.Viewer.Surface.Reveal != 1 || _chat.Page.Viewer.Expansion != 1)
            throw new InvalidOperationException("Replacing an enlarged video reset its backdrop or replayed the opening fade.");
        await opening;
        _chat.Page.Viewer.SetExpanded(false); await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Expansion < .001);
        _chat.Page.Viewer.Close(); await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Surface.Reveal is > .1 and < .9);
        var closingReveal = _chat.Page.Viewer.Surface.Reveal;
        opening = ObserveChatVideoOpeningAsync(() => _chat.Page.Viewer.ActivateAsync(videoRow.Message!.Id, 0));
        if (Math.Abs(_chat.Page.Viewer.Surface.Reveal - closingReveal) > .001)
            throw new InvalidOperationException("Quick reopening reset the current backdrop fade.");
        await opening; _chat.Page.Viewer.Close(); await _chat.Page.Viewer.Closing;
        if (media.Downloads != downloadsBeforeOpen) throw new InvalidOperationException("Reopening cached video downloaded the media again.");
        if (_chat.Page.Viewer.Session != null || _chat.Page.Viewer.Image.Source != null || _chat.Page.Viewer.Bitmap != null) throw new InvalidOperationException("Closing video retained decoder/frame resources.");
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
