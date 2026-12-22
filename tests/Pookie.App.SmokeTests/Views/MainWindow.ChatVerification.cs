using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatsUiAsync()
    {
        try
        {
            // Install the first-load gate before window activation/background
            // polling can populate the inbox and turn this into a refresh.
            var transport = new ChatFixtureTransport { DelayList = true };
            var mediaTransport = new ChatFixtureMediaHandler();
            chats.chatMedia.Dispose(); chats.chatMedia = new ChatMediaHosting(mediaTransport);
            api.Session = new("chatfixture", "fixture-token", "Test"); api.BrowserTransport = transport;
            me = new() { Id = 42, Username = "Ты" }; signedIn.Value = true;
            await VerifyChatRefreshAdmissionAsync(transport);
            await ShowWorkspaceAsync();
            Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            var opening = pageCoordinator.OpenAsync(Page.Chats);
            await WaitForLikedLayoutAsync(() => transport.ListReady != null && chats.chatInboxLoading.Skeleton.Running && chats.chatInboxLoading.Skeleton.ActualHeight > 100 && startupContent.Opacity > .95);
            CaptureUiPreview("chats-loading");
            transport.ListReady!.SetResult(); await opening;
            // This scenario drives each poll explicitly; timer ticks would race hover/scroll assertions.
            chats.PollTimer.Stop();
            await WaitForLikedLayoutAsync(() => chats.inboxView.Bindings.Count >= 2 && chats.Columns.ActualWidth > 760);
            foreach (var button in chats.inboxView.Bindings.Keys)
            {
                var avatar = (Image)button.FindVisualChild<Image>()!;
                if (avatar.Parent is not Border { ClipToBounds: true, CornerRadius: 23 } frame ||
                    Math.Abs(frame.ActualWidth - 46) > 1 / Window.DpiScale || Math.Abs(frame.ActualHeight - 46) > 1 / Window.DpiScale)
                    throw new InvalidOperationException("Inbox avatar does not have a square circular clipping frame.");
            }
            foreach (var button in chats.inboxView.Bindings.Keys.Where(chats.chatInbox.IsAncestorOf))
                if (Math.Abs(button.Bounds.X - chats.chatInbox.Bounds.X - (chats.chatInbox.Bounds.Right - button.Bounds.Right)) > 1 / Window.DpiScale)
                    throw new InvalidOperationException("Inbox selection does not have equal left/right insets.");
            if (chats.Composer.Input.IsEnabled || chats.Data.Recipient != null) throw new InvalidOperationException("Unselected chat enables sending.");
            if (IsLibrary(Page.Chats)) throw new InvalidOperationException("Chats accidentally belongs to the library navigation.");
            var nav = topNavigation.Children.OfType<Button>().Select(b => (b.FindVisualChild<TextBlock>() as TextBlock)?.Text).ToArray();
            if (nav.Contains("Чаты") || !ReferenceEquals(chats.Header.Button.Parent, settingsButton.Parent) ||
                chats.Header.Button.Bounds.Right > settingsButton.Bounds.X)
                throw new InvalidOperationException("Chats is not an icon beside settings and profile.");
            var unreadSnapshot = chats.Data.Unread.States.ToArray();
            try
            {
                chats.Data.Unread.States.Clear();
                chats.Data.Unread.States[90] = new("badge-a", DateTimeOffset.UtcNow, 2);
                chats.Data.Unread.States[91] = new("badge-b", DateTimeOffset.UtcNow, 3);
                chats.RefreshChatHeaderBadge();
                await WaitForLoginFrameAsync();
                if (!chats.Header.Badge.IsVisible || chats.Header.Count.Text != "5" || chats.Header.Badge.ActualWidth < 18)
                    throw new InvalidOperationException("Header does not show the total unread message count.");
                CaptureUiPreview("chats-header-unread");
                chats.Data.Unread.Clear(90); chats.RefreshChatHeaderBadge();
                if (chats.Header.Count.Text != "3") throw new InvalidOperationException("Header unread count did not follow reading a conversation.");
                chats.Data.Unread.Clear(91); chats.RefreshChatHeaderBadge();
                if (chats.Header.Badge.IsVisible) throw new InvalidOperationException("Empty unread badge remained visible.");
            }
            finally
            {
                chats.Data.Unread.States.Clear();
                foreach (var pair in unreadSnapshot) chats.Data.Unread.States[pair.Key] = pair.Value;
                chats.RefreshChatHeaderBadge();
            }
            transport.DelayThread = true;
            var selecting = chats.Data.SelectAsync(transport.Other);
            await WaitForLikedLayoutAsync(() => transport.ThreadReady != null && chats.chatThreadLoading.Skeleton.Running && chats.chatThreadLoading.Skeleton.ActualHeight > 100);
            CaptureUiPreview("chats-thread-loading");
            transport.ThreadReady!.SetResult(); await selecting;
            await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Message != null && r.Root.ActualHeight > 40) && chats.Composer.Input.IsEnabled);
            await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && chats.chatIdentityCard.ActualWidth > 100);
            var viewer = (ScrollViewer)chats.chatMessagesView.FindVisualChild<ScrollViewer>()!;
            await WaitForLikedLayoutAsync(() => !chats.chatScroll.ToBottom && SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 10);
            if (chats.Data.Messages.Count != 30 || chats.Data.MessageCursor == null) throw new InvalidOperationException("Initial chat page or pagination was lost.");
            await VerifyChatAutomaticHistoryAsync(transport, viewer);
            await VerifyChatLoadingScrollAsync(transport, viewer);
            if (Math.Abs(chats.Columns.Bounds.Bottom - chats.Composer.Card.Bounds.Bottom - 16) > 1 ||
                Math.Abs(chats.chatIdentityCard.Bounds.Y + chats.chatIdentityCard.ActualHeight / 2 - chats.chatOptions.Bounds.Y - chats.chatOptions.ActualHeight / 2) > 1 ||
                !chats.chatIdentityCard.Bounds.Contains(chats.chatOptions.Bounds) || chats.chatName.Bounds.Right > chats.chatOptions.Bounds.X || !chats.chatIdentityCard.Bounds.Contains(chats.chatName.Bounds))
                throw new InvalidOperationException("Unified chat header has overlapping controls or the composer has no bottom breathing room");
            RouteWaveformClick(SettingsCenter(chats.chatOptions));
            if (chats.chatOptionsMenu.PlacementTarget != chats.chatOptions || !chats.chatOptionsMenu.Items.OfType<MenuItem>().Where(item => item.Command?.Icon != null)
                    .Select(item => item.Command!.Id).SequenceEqual(["pookie.chat.find", "pookie.chat.media", "pookie.chat.profile", "pookie.chat.settings"]) || chats.chatOptionsMenu.Items.Count != 4)
                throw new InvalidOperationException("Chat options did not open its four illustrated actions");
            await WaitForLikedLayoutAsync(() => chats.chatOptionsMenu.Reveal == 1);
            CaptureUiPreview("chats-header-options", chats.chatOptionsMenu);
            RouteWaveformClick(SettingsCenter(chats.chatName));
            chats.Info.Close();
            var hadPlayer = playerVisible.Value;
            try
            {
                playerVisible.Value = true;
                await WaitForLikedLayoutAsync(() => Math.Abs(playerChrome.ActualHeight - PlayerBarHeight) < 1 && !chats.Composer.Surface.IsResizing &&
                    Math.Abs(playerChrome.Bounds.Y - chats.Composer.Card.Bounds.Bottom - 16) < 1);
                CaptureUiPreview("chats-glass-with-player");
            }
            finally { playerVisible.Value = hadPlayer; }
            await WaitForLikedLayoutAsync(() => (hadPlayer ? Math.Abs(playerChrome.ActualHeight - PlayerBarHeight) < 1 : !playerChrome.IsVisible) && !chats.Composer.Surface.IsResizing);
            await WaitForLikedLayoutAsync(() => SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 10);
            var bound = chats.ChatRows.First(r => r.Message != null);
            var reference = bound;
            await chats.Data.RefreshAsync();
            if (!chats.ChatRows.Contains(reference) || chats.ChatRows.All(r => r.Message == null)) throw new InvalidOperationException("Polling discarded visible chat rows.");
            if (chatMusicUiSmoke || chatMediaUiSmoke)
            {
                await VerifyChatFooterUiAsync(bound.Message!);
                await VerifyChatRichAttachmentsAsync(transport, mediaTransport, musicOnly: !chatMediaUiSmoke);
                Console.WriteLine(chatMediaUiSmoke ? "UI_CHAT_MEDIA_OK: documents, images, music attachments, inline video, focus-aware autoplay, viewer reopen, controls and music suspension" :
                    "UI_CHAT_MUSIC_OK: inline artwork/title mentions, compact search attachments, ordered message queue, Next/Previous, skipped track selection, navigation, clipboard, undo and recycled bindings");
                return;
            }
            if (OperatingSystem.IsLinux())
            {
                Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
                var display = XOpenDisplay(0);
                if (display == 0) throw new InvalidOperationException("No display for chat input verification.");
                try
                {
                    chats.Composer.Input.Focus(); chats.Composer.Input.Text = "";
                    var text = "Привет World";
                    if (!text.All(c => TryFindInputKey(display, c, out _, out _))) text = "Hello World";
                    foreach (var c in text) SendCharacter(display, c);
                    await WaitForLikedLayoutAsync(() => chats.Composer.Input.Text == text);
                }
                finally { XCloseDisplay(display); }
            }
            await VerifyChatGifAnimationAsync();
            await VerifyChatAttachmentInputAsync();
            await VerifyChatComposerLayoutAsync();
            chats.Composer.Input.Text = "Черновик 🎵\nВторая строка";
            await chats.Data.SelectAsync(transport.Third);
            chats.Composer.Input.Text = "Другой черновик";
            await chats.Data.SelectAsync(transport.Other);
            if (chats.Composer.Input.Text != "Черновик 🎵\nВторая строка") throw new InvalidOperationException("Switching conversations lost drafts.");
            await WaitForLikedLayoutAsync(() => !chats.chatScroll.ToBottom && SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 10);
            viewer.SetScrollOffsets(0, 0);
            await WaitForLoginFrameAsync();
            var readingOffset = viewer.VerticalOffset;
            var threadReads = transport.ThreadReads;
            for (var unreadIndex = 0; unreadIndex < 4; unreadIndex++) transport.AddIncoming($"Новое сообщение в фоне {unreadIndex + 1}");
            await chats.Data.RefreshAsync();
            await WaitForLoginFrameAsync();
            if (Math.Abs(viewer.VerticalOffset - readingOffset) > 10) throw new InvalidOperationException($"Incoming chat message interrupted reading history: offset={viewer.VerticalOffset}, maximum={SmoothScroll.Maximum(viewer)}, following={chats.chatScroll.ToBottom}");
            if (transport.ThreadReads != threadReads + 1) throw new InvalidOperationException("The selected conversation should be fetched once per poll.");
            if (chats.Data.Unread.Badge(90) != "4") throw new InvalidOperationException($"Unread counter did not count four arrivals: {chats.Data.Unread.Badge(90)}");
            await Task.Delay(300); CaptureUiPreview("chats-unread-counter");
            if (chats.Data.Messages.Count != 39 || chats.Data.MessageCursor != null) throw new InvalidOperationException($"Older history did not merge or exhausted cursor reappeared: count={chats.Data.Messages.Count}, cursor={chats.Data.MessageCursor}.");
            chats.RequestChatBottom();
            await WaitForLikedLayoutAsync(() => SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 10);
            chats.Composer.Input.Text = "Тестовое сообщение";
            transport.NextSentAt = DateTimeOffset.FromUnixTimeSeconds(chats.Data.Messages.Last().SentAt.ToUnixTimeSeconds());
            transport.DelaySend = true;
            await chats.Emoji.ToggleAsync();
            var sending = chats.Composer.SendAsync();
            if (chats.Emoji.Popup.IsOpen) throw new InvalidOperationException("Sending a message left the emoji/GIF picker open.");
            await WaitForLikedLayoutAsync(() => transport.Sends == 1);
            if (chats.Composer.SendButton.IsEnabled) throw new InvalidOperationException("A pending send accepts a second click.");
            await chats.Composer.SendAsync();
            if (transport.Sends != 1) throw new InvalidOperationException("Duplicate chat send.");
            await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Message?.Id == chats.Data.Outgoing[90].Message.Id && r.Spinner.IsActive));
            var localRow = chats.ChatRows.First(r => r.Message?.Id == chats.Data.Outgoing[90].Message.Id);
            chats.Data.Outgoing[90].Message = chats.Data.Outgoing[90].Message with { SentAt = chats.Data.Messages.Last().SentAt.AddSeconds(-1) };
            chats.RefreshChatTimeline();
            if (chats.chatMessageItems.Last().Id != chats.Data.Outgoing[90].Message.Id)
                throw new InvalidOperationException("Client/server clock skew moved the outgoing row above previous messages.");
            CaptureUiPreview("chats-sending");
            transport.SendReady!.SetResult(); await sending;
            if (chats.Composer.Input.Text.Length != 0 || chats.Data.Pending.Count != 0 || chats.Data.Messages.Last().Body != "Тестовое сообщение") throw new InvalidOperationException("Confirmed send did not commit.");
            await WaitForLikedLayoutAsync(() => localRow.Message?.Body == "Тестовое сообщение" && localRow.Spinner.IsActive == false);
            if (chats.chatMessageItems.Last().Body != "Тестовое сообщение" || chats.ChatRows.First(r => r.Message?.Id == chats.chatMessageItems.Last().Id) != localRow)
                throw new InvalidOperationException("Server acknowledgement moved or rebuilt the optimistic row.");
            await chats.Data.RefreshThreadAsync();
            if (chats.Data.Messages.Count(m => m.Body == "Тестовое сообщение") != 1) throw new InvalidOperationException("POST and GET representations created duplicate bubbles.");
            // Capture an older GET snapshot, then complete a new send before that read returns.
            transport.DelayThread = true;
            var polling = chats.Data.RefreshThreadAsync();
            await WaitForLikedLayoutAsync(() => transport.ThreadReady != null);
            chats.Composer.Input.Text = "Тестовое сообщение";
            await chats.Composer.SendAsync();
            transport.ThreadReady!.SetResult(); await polling;
            if (chats.Data.Messages.Count(m => m.Body == "Тестовое сообщение") != 2 || chats.chatMessageItems.Count != chats.Data.Messages.Count)
                throw new InvalidOperationException("In-flight polling lost a send or merged two intentional identical messages.");
            chats.Composer.Input.Text = "Потерянный ответ сервера";
            transport.ThrowAfterSend = true;
            await chats.Composer.SendAsync();
            if (chats.Data.Pending.Count != 1 || chats.Composer.Input.Text != "Потерянный ответ сервера" || chats.Composer.SendButton.IsEnabled || chats.Data.Outgoing.GetValueOrDefault(90)?.State != ChatDelivery.Failed)
                throw new InvalidOperationException("Unknown send lost its outbox/draft or became replayable automatically.");
            if (chats.Data.LocalStore!.Load().Pending.Length != 1) throw new InvalidOperationException("Pending send is not durable.");
            await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Error.IsVisible && r.Message?.Id == chats.Data.Outgoing[90].Message.Id));
            CaptureUiPreview("chats-failed");
            transport.ThrowAfterSend = false;
            await chats.Data.RefreshThreadAsync();
            if (chats.Data.Pending.Count != 0 || chats.Composer.Input.Text.Length != 0 || transport.Sends != 3) throw new InvalidOperationException("Reconciliation replayed or failed to detect accepted send.");
            viewer.SetScrollOffsets(0, 90);
            await WaitForLikedLayoutAsync(() => chats.chatFloatingDate.IsVisible);
            await WaitForLikedLayoutAsync(() => chats.chatFloatingDate.Opacity > .95);
            var topRow = chats.ChatRows.Where(r => r.Bound && r.Message != null && r.Root.Bounds.Bottom > viewer.Bounds.Y + 30 && r.Root.Bounds.Y < viewer.Bounds.Bottom)
                .OrderBy(r => r.Root.Bounds.Y).First();
            if (Math.Abs(chats.chatFloatingDate.Bounds.X + chats.chatFloatingDate.ActualWidth / 2 - topRow.Root.Bounds.X - topRow.Root.ActualWidth / 2) > 1)
                throw new InvalidOperationException("Pinned date is not centered on the original row's axis.");
            CaptureUiPreview("chats-date-pinned");
            await WaitForLikedLayoutAsync(() => !chats.chatFloatingDate.IsVisible);
            chats.RequestChatBottom();
            await WaitForLikedLayoutAsync(() => !chats.chatScroll.ToBottom);
            byte[] photo;
            using (var resource = typeof(MainWindow).Assembly.GetManifestResourceStream("Pookie.App.Assets.Stickle.pixel-heart.png")!)
            using (var output = new MemoryStream()) { resource.CopyTo(output); photo = output.ToArray(); }
            var code = mediaTransport.Add(new(90, 42, "Смотри, какая иллюстрация", [new("heart.png", "image/png", photo)]));
            mediaTransport.DelayDownload = true;
            transport.AddIncoming(code);
            await chats.Data.RefreshAsync();
            await WaitForLikedLayoutAsync(() => mediaTransport.DownloadReady != null && chats.ChatRows.Any(r => r.Message?.Body == code &&
                r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { PreviewSource: not null, Picture.Source: null, ActualHeight: > 0 }));
            var loadingRow = chats.ChatRows.First(r => r.Message?.Body == code);
            if (loadingRow.Open.IsVisible || loadingRow.Body.Text != "Смотри, какая иллюстрация")
                throw new InvalidOperationException("Progressive media lost its authenticated caption or exposed a download button.");
            await WaitForLikedLayoutAsync(() => !loadingRow.Content.IsResizing);
            var loadingSize = loadingRow.Root.Bounds.Size;
            await Task.Delay(300);
            CaptureUiPreview("chats-media-loading");
            mediaTransport.DownloadReady!.SetResult();
            await WaitForLikedLayoutAsync(() => chats.Attachments.Cache.Summaries.Values.Any(s => s.Thumbnail != null) &&
                chats.ChatRows.Any(r => r.Message?.Body == code && !r.Open.IsVisible && r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null }));
            if (loadingRow.Root.Bounds.Size != loadingSize)
                throw new InvalidOperationException("Full photo changed the geometry reserved by its blurred thumbnail.");
            if (!chats.inboxView.Bindings.Any(b => b.Value.Recipient.Id == 90 && chats.inboxView.Visuals.TryGetValue(b.Key, out var v) && v.ThumbnailFrame.IsVisible && v.Preview.Text == "Смотри, какая иллюстрация"))
                throw new InvalidOperationException("Inbox did not show a decrypted media thumbnail.");
            if (chats.ChatRows.Where(r => r.Message != null).Any(r => r.Time.Text.Length != 5 || r.Time.Text[2] != ':'))
                throw new InvalidOperationException("Chat message contains a full date instead of time.");
            var attachmentFile = Path.Combine(Path.GetTempPath(), "pookie-chat-attachment-" + Guid.NewGuid().ToString("N") + ".png");
            await File.WriteAllBytesAsync(attachmentFile, photo);
            try
            {
                chats.Composer.AttachmentDraft.Files = [attachmentFile]; chats.Composer.UpdateAttachments();
                await WaitForLikedLayoutAsync(() => chats.Composer.AttachmentPreview.Source != null);
                await Task.Delay(350);
                CaptureUiPreview("chats-attachment-preview");
                chats.Composer.Input.Text = "А вот моя картинка";
                transport.DelaySend = true; transport.SendReady = null;
                var mediaSending = chats.Composer.SendAsync();
                if (chats.Composer.AttachmentDraft.Files.Length != 0 || chats.Composer.AttachmentDraft.Gif != null || chats.Composer.AttachmentStrip.IsVisible ||
                    !chats.Data.Outgoing[90].Files.Contains(attachmentFile) || !File.Exists(attachmentFile))
                    throw new InvalidOperationException("Sending media remained attached to the composer or lost its outgoing file before upload.");
                await WaitForLikedLayoutAsync(() => transport.SendReady != null && chats.ChatRows.Any(r => r.Message?.SenderId == 42 && r.Body.Text == "А вот моя картинка" &&
                    !r.Content.IsResizing && r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null }));
                var sendingMediaRow = chats.ChatRows.First(r => r.Message?.SenderId == 42 && r.Body.Text == "А вот моя картинка");
                var sendingMediaFrame = (ChatPhotoFrame)sendingMediaRow.Attachments.FindVisualChild<ChatPhotoFrame>()!;
                var sendingMediaSize = sendingMediaRow.Root.Bounds.Size;
                var mediaDownloadsBeforeAck = mediaTransport.Downloads;
                if (chats.Composer.AttachmentStrip.IsVisible || chats.Composer.AttachmentDraft.Files.Length != 0)
                    throw new InvalidOperationException("Composer attachments reappeared while waiting for delivery confirmation.");
                Window.PerformLayout();
                var stableItem = chats.chatMessageItems.Last();
                var bottomInset = viewer.Bounds.Bottom - sendingMediaRow.Root.Bounds.Bottom;
                var paintedInsets = new List<double>();
                var replacedItems = 0;
                void Changes(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs change)
                { if (change.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Replace) replacedItems++; }
                void Paint() { if (sendingMediaRow.Bound) paintedInsets.Add(viewer.Bounds.Bottom - sendingMediaRow.Root.Bounds.Bottom); }
                chats.chatMessageItems.CollectionChanged += Changes; Window.FrameRendered += Paint;
                try
                {
                    transport.SendReady!.SetResult(); await mediaSending;
                    await WaitForLikedLayoutAsync(() => !sendingMediaRow.Content.IsResizing && !chats.Composer.Surface.IsResizing);
                    await WaitForLoginFrameAsync();
                }
                finally { chats.chatMessageItems.CollectionChanged -= Changes; Window.FrameRendered -= Paint; }
                if (!ReferenceEquals(stableItem, chats.chatMessageItems.Last()) || replacedItems != 0)
                    throw new InvalidOperationException("Delivery acknowledgement replaced the stable timeline object.");
                if (paintedInsets.Count == 0 || paintedInsets.Any(inset => Math.Abs(inset - bottomInset) > 1))
                    throw new InvalidOperationException($"Acknowledged media shifted within a painted viewport: expected={bottomInset}, actual={string.Join(',', paintedInsets)}");
                if (!ReferenceEquals(sendingMediaFrame, sendingMediaRow.Attachments.FindVisualChild<ChatPhotoFrame>()) || sendingMediaRow.Root.Bounds.Size != sendingMediaSize || mediaTransport.Downloads != mediaDownloadsBeforeAck)
                    throw new InvalidOperationException("Media acknowledgement replaced its image, changed its geometry or downloaded the sender's own upload.");
                await WaitForLikedLayoutAsync(() => chats.Composer.AttachmentDraft.Files.Length == 0 && chats.ChatRows.Any(r =>
                    r.Message?.SenderId == 42 && r.Body.Text == "А вот моя картинка" && r.Checks.IsVisible &&
                    r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null }));
            }
            finally { chats.Composer.ClearAttachments(); File.Delete(attachmentFile); }

            await VerifyChatCachingAsync(transport, mediaTransport);

            byte[] FixtureImage(string name)
            {
                using var resource = typeof(MainWindow).Assembly.GetManifestResourceStream("Pookie.TestFixtures.Media." + name)!;
                using var output = new MemoryStream(); resource.CopyTo(output); return output.ToArray();
            }
            var brokenCode = mediaTransport.Add(new(90, 42, "", [new("broken.png", "image/png", [0x89, 0x50, 0x4E, 0x47])]));
            transport.AddIncoming(brokenCode); await chats.Data.RefreshAsync();
            await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Message?.Body == brokenCode &&
                r.Attachments.FindVisualChild<ChatFileCard>() is ChatFileCard && r.Attachments.FindVisualChild<ChatPhotoFrame>() == null));
            foreach (var (name, width, height) in new[] { ("chat-small.png", 48d, 32d), ("chat-4k.jpg", 300d, 168d) })
            {
                var bytes = FixtureImage(name);
                var imageCode = mediaTransport.Add(new(90, 42, name, [new(name, ChatAttachmentDraft.MediaType(name), bytes)]));
                transport.AddIncoming(imageCode); await chats.Data.RefreshAsync();
                await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Message?.Body == imageCode && r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null }));
                var frame = (ChatPhotoFrame)chats.ChatRows.First(r => r.Message?.Body == imageCode).Attachments.FindVisualChild<ChatPhotoFrame>()!;
                await WaitForLikedLayoutAsync(() => frame.Picture.ActualWidth > 0 && !chats.ChatRows.First(r => r.Message?.Body == imageCode).Content.IsResizing);
                var image = frame.Picture;
                if (Math.Abs(image.ActualWidth - width) > 1 / Window.DpiScale || Math.Abs(image.ActualHeight - height) > 1 / Window.DpiScale)
                    throw new InvalidOperationException("Media preview lost intrinsic sizing or aspect ratio.");
                if (chats.Attachments.Cache.SummaryFor(chats.ChatRows.First(r => r.Message?.Body == imageCode).Message!, 90)?.Thumbnail == null)
                    throw new InvalidOperationException("Photo is missing its inbox thumbnail.");
            }
            if (chats.ChatRows.Any(r => r.Message?.SenderId == 42 && r.Checks.Text != "✓") ||
                chats.inboxView.Visuals.Any(v => v.Value.Checks.IsVisible && v.Value.Checks.Text != "✓"))
                throw new InvalidOperationException("Sent status should have one check mark.");
            // Optional reproduction with a local user-selected photo; uses only the fake media host.
            if (Environment.GetEnvironmentVariable("POOKIE_CHAT_IMAGE_PROBE") is { Length: > 0 } probe)
            {
                var bytes = await File.ReadAllBytesAsync(probe);
                var probeCode = mediaTransport.Add(new(90, 42, "Проверка фотографии", [new(Path.GetFileName(probe), ChatAttachmentDraft.MediaType(probe), bytes)]));
                transport.AddIncoming(probeCode); await chats.Data.RefreshAsync();
                await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Message?.Body == probeCode && r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null }));
                chats.Composer.AttachmentDraft.Files = [probe]; chats.Composer.UpdateAttachments();
                await WaitForLikedLayoutAsync(() => chats.Composer.AttachmentPreview.Source != null);
                if (chats.Attachments.Cache.SummaryFor(chats.ChatRows.First(r => r.Message?.Body == probeCode).Message!, 90)?.Thumbnail == null)
                    throw new InvalidOperationException("Local photo has no inbox thumbnail.");
                CaptureUiPreview("chats-photo-probe");
                chats.Composer.ClearAttachments();
            }
            var edgeCode = mediaTransport.Add(new(42, 90, "Фото без рамки", [new("photo.jpg", "image/jpeg", FixtureImage("chat-4k.jpg"))]));
            transport.AddOwn(edgeCode); await chats.Data.RefreshAsync();
            await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Message?.Body == edgeCode && r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null, ActualHeight: > 0 } && !r.Content.IsResizing));
            var edgeRow = chats.ChatRows.First(r => r.Message?.Body == edgeCode);
            var edgeFrame = (ChatPhotoFrame)edgeRow.Attachments.FindVisualChild<ChatPhotoFrame>()!;
            if (edgeRow.Bubble.BorderThickness != 0 || edgeRow.Bubble.Background.A != 0 ||
                Math.Abs(edgeFrame.Bounds.X - edgeRow.Bubble.Bounds.X) > .1 || Math.Abs(edgeFrame.Bounds.Y - edgeRow.Bubble.Bounds.Y) > .1 ||
                Math.Abs(edgeFrame.Bounds.Right - edgeRow.Bubble.Bounds.Right) > .1)
                throw new InvalidOperationException("Caption media does not reach the outer bubble edges.");
            await Task.Delay(300); CaptureUiPreview("chats-media-edges");
            var photoOnlyCode = mediaTransport.Add(new(42, 90, "", [new("heart.png", "image/png", photo)]));
            transport.AddOwn(photoOnlyCode); await chats.Data.RefreshAsync();
            await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Message?.Body == photoOnlyCode &&
                r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null, ActualWidth: > 0 } && !r.Content.IsResizing));
            var photoOnlyRow = chats.ChatRows.First(r => r.Message?.Body == photoOnlyCode);
            photoOnlyRow.UpdateMediaHover(false); await Task.Delay(240);
            if (!photoOnlyRow.Content.PhotoOnly || photoOnlyRow.Footer.Opacity < .95 || photoOnlyRow.Bubble.Padding != new Thickness(0))
                throw new InvalidOperationException("Image-only message lost its persistent time overlay or has extra bubble padding.");
            CaptureUiPreview("chats-photo-only");
            photoOnlyRow.UpdateMediaHover(true); await Task.Delay(240);
            var photoOnlyFrame = (ChatPhotoFrame)photoOnlyRow.Attachments.FindVisualChild<ChatPhotoFrame>()!;
            if (photoOnlyRow.Footer.Opacity < .95 || photoOnlyRow.Footer.Bounds.Bottom > photoOnlyFrame.Bounds.Bottom ||
                photoOnlyRow.Footer.Bounds.Y < photoOnlyFrame.Bounds.Y)
                throw new InvalidOperationException("Hovered media timestamp is not an overlay inside the image.");
            CaptureUiPreview("chats-photo-hover");
            photoOnlyRow.UpdateMediaHover(false);
            foreach (var caption in new[] { string.Concat(Enumerable.Repeat("8efcfbf498b99d32.jpg", 22)), "тест" })
            {
                var captionCode = mediaTransport.Add(new(42, 90, caption, [new("heart.png", "image/png", photo)]));
                transport.AddOwn(captionCode); await chats.Data.RefreshAsync();
                await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Message?.Body == captionCode &&
                    r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null, ActualWidth: > 0 } && !r.Content.IsResizing));
                var captionRow = chats.ChatRows.First(r => r.Message?.Body == captionCode);
                var captionFrame = (ChatPhotoFrame)captionRow.Attachments.FindVisualChild<ChatPhotoFrame>()!;
                await WaitForLikedLayoutAsync(() => captionFrame.Backdrop.IsVisible && captionFrame.Backdrop.Source != null);
                var expected = caption == "тест" ? 220 : 440;
                if (captionRow.Content.PhotoOnly || Math.Abs(captionFrame.ActualWidth - expected) > 1 / Window.DpiScale ||
                    Math.Abs(captionFrame.Picture.ActualWidth - 100) > 1 / Window.DpiScale ||
                    Math.Abs(captionFrame.Picture.ActualHeight - 100) > 1 / Window.DpiScale || captionRow.Body.ActualWidth > 416)
                    throw new InvalidOperationException("Caption media is not bounded or has stretched the small photo.");
                if (caption != "тест" && captionRow.Body.ActualHeight < 100)
                    throw new InvalidOperationException("Long unbroken caption did not wrap.");
                if (caption == "тест" && captionRow.Bubble.ActualHeight > 140)
                    throw new InvalidOperationException("Short caption should share its line with the timestamp.");
                if (!chats.inboxView.Bindings.Any(b => b.Value.Recipient.Id == 90 && chats.inboxView.Visuals.TryGetValue(b.Key, out var v) &&
                    v.ThumbnailFrame.IsVisible && v.Preview.Text == ChatPresentation.Preview(caption)))
                    throw new InvalidOperationException("Inbox must display the media caption alongside its thumbnail.");
            }
            await Task.Delay(300);
            CaptureUiPreview("chats-media-captions");
            var stableRow = chats.ChatRows.First(r => r.Message?.SenderId == 42 && r.Body.Text == "тест");
            var stableFrame = (ChatPhotoFrame)stableRow.Attachments.FindVisualChild<ChatPhotoFrame>()!;
            var stableSource = stableFrame.Picture.Source;
            chats.Composer.Input.Text = "Прикольно"; transport.DelaySend = true; transport.SendReady = null;
            var stableSending = chats.Composer.SendAsync();
            await WaitForLikedLayoutAsync(() => transport.SendReady != null && chats.ChatRows.Any(r => r.Body.Text == "Прикольно" && r.Content.InlineFooter));
            if (stableRow.Attachments.FindVisualChild<ChatPhotoFrame>() != stableFrame || stableFrame.Picture.Source != stableSource || stableFrame.Skeleton.IsVisible)
                throw new InvalidOperationException("Appending a message rebuilt or faded an existing attachment.");
            transport.SendReady!.SetResult(); await stableSending;
            await WaitForLikedLayoutAsync(() => chats.chatMessageItems.Last().Body == "Прикольно");
            if (stableRow.Attachments.FindVisualChild<ChatPhotoFrame>() != stableFrame || stableFrame.Picture.Source != stableSource || stableFrame.Skeleton.IsVisible)
                throw new InvalidOperationException("Confirming a send rebuilt an existing attachment.");
            foreach (var text in new[] { "окакокакокакокакокакокакокак", "Хз как получается так сделать, но если выйдет, то будет круто" })
            { transport.AddOwn(text); await chats.Data.RefreshAsync(); }
            await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Body.Text.StartsWith("Хз как") && r.Body.ActualHeight > 0));
            var longText = new string('Ш', 100);
            transport.AddOwn(longText); await chats.Data.RefreshAsync();
            await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Body.Text == longText && r.Body.ActualHeight > 0));
            var wrappedRow = chats.ChatRows.First(r => r.Body.Text == longText);
            var lastLine = wrappedRow.Body.LastLineAt(wrappedRow.Body.ActualWidth)!.Value;
            // Length alone no longer forces an extra metadata row: use the
            // available space on the final visual line, without growing past
            // the normal bubble width or painting the time over the text.
            if (wrappedRow.Bubble.ActualWidth > 520 || wrappedRow.Content.InlineFooter &&
                wrappedRow.Footer.Bounds.X < wrappedRow.Body.Bounds.X+lastLine.Bounds.Right+6 ||
                !wrappedRow.Content.InlineFooter && wrappedRow.Footer.Bounds.Y < wrappedRow.Body.Bounds.Bottom)
                throw new InvalidOperationException("Long message timestamp overlaps its final line or stretches the bubble.");
            foreach (var row in chats.ChatRows.Where(r => r.Bound && r.Message != null && r.Body.IsVisible))
            {
                if (row.Body.ActualHeight < row.Body.FontSize) throw new InvalidOperationException("Message text has insufficient vertical ink bounds.");
                if (!row.Content.PhotoMode && row.Bubble.ClipToBounds) throw new InvalidOperationException("Text bubble clips its padded content to an inner rounded contour.");
                if (row.Content.InlineFooter && row.Footer.Bounds.Bottom < row.Body.Bounds.Bottom + .5)
                    throw new InvalidOperationException("Inline timestamp should sit slightly below the message text.");
            }
            await VerifyChatTimestampAlignmentAsync(transport, mediaTransport);
            await VerifyChatRichAttachmentsAsync(transport, mediaTransport);
            await Task.Delay(300);
            CaptureUiPreview("chats-text-layout");
            chats.Composer.Input.Text = "Послушай этот трек — как тебе?";
            await WaitForLikedLayoutAsync(() => !chats.chatScroll.ToBottom && chats.Composer.SendButton.IsEnabled);
            await Task.Delay(350);
            CaptureUiPreview("chats-wide");
            Window.WindowSize = WindowSize.Resizable(780, 780, minWidth: 760, minHeight: 600);
            await WaitForLikedLayoutAsync(() => chats.Columns.ActualWidth < 760 && chats.chatBack.IsVisible && !((FrameworkElement)chats.Columns.Children[0]).IsVisible);
            await WaitForLikedLayoutAsync(() => !chats.chatScroll.ToBottom && SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 10);
            foreach (var row in chats.ChatRows.Where(r => r.Message != null && r.Root.ActualHeight > 0))
                if (row.Root.ActualWidth > chats.chatMessagesView.ActualWidth + 1) throw new InvalidOperationException("Chat bubble exceeds narrow viewport.");
            CaptureUiPreview("chats-narrow");
            chats.Columns.Selected = false;
            await WaitForLikedLayoutAsync(() => ((FrameworkElement)chats.Columns.Children[0]).IsVisible && !((FrameworkElement)chats.Columns.Children[1]).IsVisible);
            foreach (var button in chats.inboxView.Bindings.Keys)
                ((Image)button.FindVisualChild<Image>()!).Source = ChatImagePreview.Decode(FixtureImage("chat-small.png"));
            await WaitForLoginFrameAsync();
            CaptureUiPreview("chats-inbox-narrow");
            foreach (var pair in chats.inboxView.Bindings.Where(p => chats.inboxView.Visuals.TryGetValue(p.Key, out var v) && !v.ThumbnailFrame.IsVisible))
            {
                var name = (TextBlock)pair.Key.FindVisualChild<TextBlock>()!;
                if (Math.Abs(name.Bounds.X - chats.inboxView.Visuals.GetValue(pair.Key, _ => throw new InvalidOperationException()).Preview.Bounds.X) > 1)
                    throw new InvalidOperationException("Plain conversation preview is indented relative to the name.");
            }
            var unreadBeforeHidden = chats.Data.Unread.States.GetValueOrDefault(90)?.Count ?? 0;
            transport.AddIncoming("Новое в списке чатов");
            await chats.Data.RefreshAsync();
            if (chats.Data.Unread.States[90].Count != unreadBeforeHidden + 1)
                throw new InvalidOperationException("A hidden compact thread was marked as read.");
            page.Value = Page.Home; chats.PollTimer.Stop();
            transport.AddIncoming("Новое вне раздела чатов");
            await chats.Data.RefreshAsync();
            if (chats.Data.Unread.States[90].Count != unreadBeforeHidden + 2)
                throw new InvalidOperationException("Unread synchronization stopped outside Chats.");
            page.Value = Page.Chats; chats.PollTimer.Stop();
            chats.Columns.Selected = true;
            // A clipboard file belongs to the outbox while uploading, including
            // a failed upload and an explicit retry as a document.
            var staged = chats.Composer.AttachmentDraft.Staging.AddImage(photo, ".png");
            chats.Composer.AttachmentDraft.Files = [staged]; chats.Composer.AttachmentDraft.Documents.Add(staged); chats.Composer.UpdateAttachments();
            chats.Composer.Input.Text = "Повтор вложения из буфера";
            mediaTransport.FailUploads = true;
            try { await chats.Composer.SendAsync(); }
            finally { mediaTransport.FailUploads = false; }
            if (chats.Data.Outgoing[90].State != ChatDelivery.Failed || chats.Data.Pending.ContainsKey(90) ||
                chats.Composer.AttachmentDraft.Files.Length != 0 || chats.Composer.AttachmentStrip.IsVisible || !File.Exists(staged))
                throw new InvalidOperationException("Failed upload lost the outgoing clipboard attachment or restored its composer strip.");
            transport.DelaySend = true; transport.SendReady = null;
            var retryAttachment = chats.Composer.RetryAsync();
            if (chats.Composer.AttachmentDraft.Files.Length != 0 || chats.Composer.AttachmentStrip.IsVisible || !chats.Data.Outgoing[90].Documents.Contains(staged))
                throw new InvalidOperationException("Attachment retry lost the send-as-document mode or left files in the composer.");
            await WaitForLikedLayoutAsync(() => transport.SendReady != null);
            if (!File.Exists(staged)) throw new InvalidOperationException("Clipboard attachment was pruned before delivery.");
            transport.SendReady!.SetResult(); await retryAttachment;
            if (File.Exists(staged)) throw new InvalidOperationException("Delivered clipboard attachment was not released.");
            Console.WriteLine("CHAT_ATTACHMENT_HANDOFF_OK: composer clears before upload; failed outbox retains files and document mode for explicit retry");

            transport.AddOwn("Повторяющийся текст"); await chats.Data.RefreshThreadAsync();
            chats.Composer.Input.Text = "Повторяющийся текст"; transport.RejectBeforeSend = true;
            await chats.Composer.SendAsync(); await chats.Data.RefreshThreadAsync();
            if (chats.Data.Pending.Count != 1 || chats.Data.Outgoing.GetValueOrDefault(90)?.State != ChatDelivery.Failed)
                throw new InvalidOperationException("An older identical message incorrectly confirmed a failed send.");
            if (chats.Data.LocalStore!.Load().Pending[0].BeforeIds is not { Length: > 0 })
                throw new InvalidOperationException("Outgoing reconciliation lost its baseline across restart.");
            chats.Composer.DiscardPending(); transport.RejectBeforeSend = false;
            var persisted = chats.Data.LocalStore!.Load();
            if (!persisted.Drafts.ContainsKey(90)) chats.Composer.SaveDraft();
            chats.ResetChats();
            if (chats.Data.Recipient != null || chats.Data.Messages.Count != 0 || chats.Data.Drafts.Count != 0 || chats.Attachments.Cache.Count != 0)
                throw new InvalidOperationException("Account reset retained another account's chat data.");
            Console.WriteLine("UI_CHATS_OK: skeleton, sending/error/sent indicators, media thumbnails in inbox/composer/bubbles, pinned dates, responsive scrolling, drafts and durable reconciliation without duplicate or false confirmations");
        }
        catch (Exception error) { VerificationFailure = error; Console.Error.WriteLine(error); }
        finally { Window.Close(); }
    }

    private async Task VerifyChatGifAnimationAsync()
    {
        var bytes = Convert.FromBase64String("R0lGODlhBAAEAIEAAP8AAAAAAAAAAAAAACH/C05FVFNDQVBFMi4wAwEAAAAh+QQACAAAACwAAAAABAAEAAAICQABCBxIsCCAgAAh+QQBCAABACwAAAAABAAEAIEAAP8AAAAAAAAAAAAICQABCBxIsCCAgAA7");
        var image = new Image(); var visible = true;
        using var animation = new ChatGifAnimation(image, bytes, () => visible);
        var colors = new HashSet<int>();
        for (var i = 0; i < 25 && colors.Count < 2; i++)
        {
            await Task.Delay(40, lifetime.Token);
            if (image.Source is not ImageSource source) continue;
            var pixels = new byte[4 * 4 * 4]; source.CopyPixels(pixels, 16);
            colors.Add(BitConverter.ToInt32(pixels));
        }
        if (colors.Count != 2) throw new InvalidOperationException("GIF did not animate distinct decoded frames.");
        visible = false; await Task.Delay(100, lifetime.Token);
        var paused = image.Source; await Task.Delay(160, lifetime.Token);
        if (!ReferenceEquals(paused, image.Source)) throw new InvalidOperationException("Hidden GIF continued decoding frames.");
    }

    private sealed class ChatFixtureTransport : ISoundCloudBrowserTransport
    {
        internal SoundCloudUser Other = new() { Id = 90, Username = "Аня" };
        internal SoundCloudUser Third = new() { Id = 91, Username = "Длинное имя собеседника, которое должно аккуратно обрезаться" };
        private readonly DateTimeOffset olderSentAt = DateTimeOffset.UtcNow.AddDays(-1);
        private readonly List<object> messages = Enumerable.Range(1, 30).Select(i => Message(i % 3 == 0 ? 42 : 90,
            i == 29 ? "Нашла очень классный альбом. Кажется, тебе понравится — особенно последний трек!" : i % 3 == 0 ? "Да, звучит отлично 🎧" : "Привет! Есть что-нибудь интересное послушать?", DateTimeOffset.UtcNow.AddMinutes(i - 35))).ToList();
        internal int Sends, OlderReads, ListReads, ThreadReads, ReadWrites; internal bool FailThread; internal bool FailReads, DelaySend, ThrowAfterSend, RejectBeforeSend, DelayThread, DelayList, DelayOlder; internal TaskCompletionSource? SendReady, ThreadReady, ListReady, OlderReady;
        internal DateTimeOffset? NextSentAt;
        private static object Message(long sender, string body, DateTimeOffset date) => new { sender_urn = $"soundcloud:users:{sender}", content = body, sent_at = date.ToString("O") };
        private readonly HashSet<long> unreadPeers = [];
        internal void AddIncoming(string body) { messages.Add(Message(90, body, DateTimeOffset.UtcNow)); unreadPeers.Add(90); }
        internal void AddOwn(string body) => messages.Add(Message(42, body, DateTimeOffset.UtcNow));
        private object Conversation(SoundCloudUser other, object? last = null) => new { id = $"42:{other.Id}", users = new[] { new SoundCloudUser { Id = 42, Username = "Ты" }, other }.Select(u => new { id = u.Id, username = u.Username, avatar_url = u.AvatarUrl }).ToArray(), read = !unreadPeers.Contains(other.Id),
            last_message = last ?? (other.Id == 90 ? messages.Last() : Message(91, "Спасибо за подборку!", DateTimeOffset.UtcNow.AddHours(-1))) };
        public async Task<JsonDocument> RequestChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            if (!request.IsValid()) throw new InvalidOperationException("Invalid fixture request.");
            if(FailReads && request.Kind is "list" or "thread")throw new HttpRequestException("Fixture offline");
            object result;
            if (request.Kind == "list")
            {
                ListReads++;
                if (DelayList) { DelayList = false; ListReady = new(TaskCreationOptions.RunContinuationsAsynchronously); await ListReady.Task.WaitAsync(cancellationToken); }
                result = new { collection = new[] { Conversation(Other), Conversation(Third) }, next_href = (string?)null };
            }
            else if (request.Kind == "thread")
            {
                if (request.Cursor == null) ThreadReads++;
                if (FailThread) throw new HttpRequestException("Thread unavailable");
                if (request.Cursor != null)
                {
                    OlderReads++;
                    if (DelayOlder) { DelayOlder = false; OlderReady = new(TaskCreationOptions.RunContinuationsAsynchronously); await OlderReady.Task.WaitAsync(cancellationToken); }
                }
                result = request.RecipientId == 91 ? new { collection = Array.Empty<object>(), next_href = (string?)null } :
                    request.Cursor == null ? new { collection = messages.ToArray(), next_href = (string?)"https://api-v2.soundcloud.com/users/42/conversations/90/messages?older=1" } :
                    new { collection = Enumerable.Range(1, 5).Select(i => Message(90, "Старое сообщение " + i, olderSentAt.AddMinutes(i))).ToArray(), next_href = (string?)null };
                if (DelayThread) { DelayThread = false; ThreadReady = new(TaskCreationOptions.RunContinuationsAsynchronously); await ThreadReady.Task.WaitAsync(cancellationToken); }
            }
            else if (request.Kind == "send")
            {
                Sends++; if (DelaySend) { DelaySend = false; SendReady = new(TaskCreationOptions.RunContinuationsAsynchronously); await SendReady.Task.WaitAsync(cancellationToken); }
                if (RejectBeforeSend) throw new HttpRequestException("Fixture rejected before accepting send");
                var date = NextSentAt ?? DateTimeOffset.UtcNow; NextSentAt = null;
                messages.Add(Message(42, request.Body!, date));
                if (ThrowAfterSend) throw new HttpRequestException("Fixture lost acknowledgement");
                var last = new { id = "post-id-" + Sends, sender_urn = "soundcloud:users:42", content = request.Body!, sent_at = date.ToString("O") };
                result = Conversation(request.RecipientId == 90 ? Other : Third, last);
            }
            else { if (request.Kind == "read") { ReadWrites++; unreadPeers.Remove(request.RecipientId); } result = new { }; }
            return JsonSerializer.SerializeToDocument(result);
        }
        internal TaskCompletionSource? MusicReady;
        private static object MusicTrack(string title = "Fixture track") => new { kind = "track", id = 101, title, artwork_url = "https://i1.sndcdn.com/chat-music-fixture-t500x500.jpg", waveform_url = "https://wave.sndcdn.com/chat-track-fixture.json", permalink_url = "https://soundcloud.com/fixture/track", duration = 120000, user = new { id = 7, username = "Fixture artist" } };
        internal List<long> PrivateLinkReads { get; } = [];
        internal bool ReturnPrivateLink;
        private static object PrivateMusicPlaylist(long id, string? secret = null) => new
        {
            kind = "playlist", id, title = $"Private {id}", sharing = "private", user = new { id = 42 },
            permalink_url = $"https://soundcloud.com/fixture/sets/private-{id}", secret_token = secret, track_count = 1
        };
        private static object MusicPlaylist() => new { kind = "playlist", id = 102, title = "Fixture playlist", artwork_url = "https://i1.sndcdn.com/chat-music-fixture-t500x500.jpg", permalink_url = "https://soundcloud.com/fixture/sets/list", track_count = 2, user = new { id = 7, username = "Fixture artist" }, tracks = new[] { MusicTrack() } };
        public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            if (uri.AbsolutePath == "/users/42/playlists")
                return JsonSerializer.SerializeToDocument(new { collection = new[] { PrivateMusicPlaylist(123), PrivateMusicPlaylist(124) } });
            if (uri.AbsolutePath is "/playlists/123" or "/playlists/124")
            {
                var id = long.Parse(uri.Segments[^1]);
                PrivateLinkReads.Add(id);
                return JsonSerializer.SerializeToDocument(PrivateMusicPlaylist(id, ReturnPrivateLink ? "s-current" : null));
            }
            if (uri.AbsolutePath.StartsWith("/search", StringComparison.Ordinal) && uri.Query.Contains("q=no-music-matches", StringComparison.Ordinal))
                return JsonSerializer.SerializeToDocument(new { collection = Array.Empty<object>() });
            var animated = uri.AbsolutePath == "/resolve" && uri.Query.Contains("animated", StringComparison.Ordinal);
            if (animated && MusicReady != null) await MusicReady.Task.WaitAsync(cancellationToken);
            object data = uri.AbsolutePath == "/tracks/101" ? MusicTrack() : uri.AbsolutePath == "/resolve" ? Uri.UnescapeDataString(uri.Query).Contains("/sets/", StringComparison.Ordinal) ? MusicPlaylist() : MusicTrack() :
                uri.AbsolutePath.StartsWith("/search", StringComparison.Ordinal) ? new { collection = new[] { MusicTrack(), MusicPlaylist() } } : new { collection = Array.Empty<object>() };
            if (animated) data = MusicTrack("Длинное название загружаемого трека для проверки ширины");
            return JsonSerializer.SerializeToDocument(data);
        }
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class ProgressiveFixtureStream(byte[] bytes, int boundary, Task resume) : MemoryStream(bytes, writable: false)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (Position >= boundary) await resume.WaitAsync(token);
            else buffer = buffer[..Math.Min(buffer.Length, boundary - (int)Position)];
            return await base.ReadAsync(buffer, token);
        }
    }
    private sealed class ChatFixtureMediaHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> files = [];
        internal bool DelayDownload;
        internal bool FailUploads;
        internal bool FailNextDownload;
        internal int Downloads;
        internal TaskCompletionSource? DownloadReady;
        internal string Add(ChatMediaPackage package, bool legacy = false)
        {
            var id = (files.Count + 1).ToString("D8"); var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
            files[id] = legacy ? ChatMediaCrypto.EncryptLegacy(package, key) : ChatMediaCrypto.Encrypt(package, key);
            return new ChatMediaReference('p', id, key).Code;
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (FailUploads && request.Method == HttpMethod.Post && request.RequestUri!.Host is "pomf.lain.la" or "qu.ax")
                return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable);
            if (request.Method == HttpMethod.Post && request.RequestUri!.Host == "pomf.lain.la")
            {
                var form = (MultipartFormDataContent)request.Content!;
                var file = form.Single(f => f.Headers.ContentDisposition?.FileName != null);
                var newId = (files.Count + 1).ToString("D8"); files[newId] = await file.ReadAsByteArrayAsync(cancellationToken);
                return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(
                    JsonSerializer.Serialize(new { success = true, files = new[] { new { url = $"https://pomf2.lain.la/f/{newId}.bin" } } })) };
            }
            var id = Path.GetFileNameWithoutExtension(request.RequestUri!.AbsolutePath);
            if (request.Method != HttpMethod.Get || request.RequestUri.Host != "pomf2.lain.la" || !files.TryGetValue(id, out var bytes))
                throw new InvalidOperationException("Unexpected fixture media request; public hosts must never be called.");
            Downloads++;
            if (FailNextDownload) { FailNextDownload = false; return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable); }
            // Metadata has its own Range request. Hold the original body so the
            // authenticated thumbnail can be painted before full image decode.
            if (DelayDownload && request.Headers.Range == null)
            {
                DelayDownload = false; DownloadReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var boundary = bytes.AsSpan(0, 4).SequenceEqual("PKM2"u8) ? 36 + System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)) : 0;
                return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StreamContent(new ProgressiveFixtureStream(bytes, boundary, DownloadReady.Task)) };
            }
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        }
    }
}
