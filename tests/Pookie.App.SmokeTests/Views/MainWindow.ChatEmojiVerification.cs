using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    internal (long Header, long Emoji) CaptureVersions =>
        (startupHeader?.NavigationCard.PopupBackdropPaintVersion ?? 0, chats.Emoji.Card?.PopupBackdropPaintVersion ?? 0);

    private async Task VerifyChatEmojiUiAsync()
    {
        try
        {
            var transport = new ChatFixtureTransport();
            var mediaFixture = new ChatFixtureMediaHandler();
            chats.chatMedia.Dispose(); chats.chatMedia = new(mediaFixture);
            api.Session = new("chatfixture", "fixture-token", "Test"); api.BrowserTransport = transport;
            me = new() { Id = 42, Username = "Ты" }; signedIn.Value = true;
            await ShowWorkspaceAsync(); Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            await pageCoordinator.OpenAsync(Page.Chats); chats.PollTimer.Stop(); await chats.Data.SelectAsync(transport.Other);
            await WaitForLikedLayoutAsync(() => !chats.chatScroll.ToBottom && !chats.Composer.Surface.IsResizing && chats.Composer.Input.IsEnabled);
            Window.WindowSize = WindowSize.Resizable(VerificationWindowWidth(1840), OperatingSystem.IsWindows() ? 760 : 900, minWidth: 760, minHeight: 600);
            chats.Info.Open(); await WaitForLikedLayoutAsync(() => !chats.Columns.Animating && chats.Columns.DetailsOpen);
            Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            MoveActionPointer(new Point(2, 2));
            if (Environment.GetEnvironmentVariable("POOKIE_EMOJI_QUALITY_PROBE") == "1")
            { VerifyEmojiSampling(); return; }
            var viewer = (ScrollViewer)chats.chatMessagesView.FindVisualChild<ScrollViewer>()!;
            var column = chats.Composer.Card.Bounds; var offset = viewer.VerticalOffset;
            chats.Composer.Input.Text = "До после"; chats.Composer.Input.Select(3, 0);
            var frames = new List<double>(); void Sample() => frames.Add(chats.Emoji.Popup.Reveal);
            Window.FrameRendered += Sample;
            await chats.Emoji.ToggleAsync();
            try { await WaitForLikedLayoutAsync(() => chats.Emoji.Popup.Reveal > .999 && !chats.Emoji.Loading && chats.Emoji.Results.ActualHeight > 100); }
            catch { throw new InvalidOperationException($"Emoji opening failed: active={Window.IsActive}, open={chats.Emoji.Popup.IsOpen}, reveal={chats.Emoji.Popup.Reveal}, loading={chats.Emoji.Loading}, height={chats.Emoji.Results.ActualHeight}, focused={chats.Emoji.Card.IsFocusWithin}, mode={chats.Emoji.GifMode}."); }
            Window.FrameRendered -= Sample;
            if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("POOKIE_POPUP_PIXELS") == "1")
                await CheckPopupPixelsAsync();
            if (!frames.Any(a => a is > .01 and < .99) || !chats.Columns.DetailsOpen ||
                Math.Abs(column.X - chats.Composer.Card.Bounds.X) > 1 || Math.Abs(offset - viewer.VerticalOffset) > 1)
                throw new InvalidOperationException("Emoji panel snapped, dismissed details or moved the conversation.");
            if (chats.Emoji.Popup.SurfaceBounds.Width > 383 || chats.Emoji.Popup.SurfaceBounds.Height > 421 ||
                chats.Emoji.Popup.HitTest(new Point(2, 2)) != null || chats.Emoji.Card.Background != chats.Composer.Card.Background)
                throw new InvalidOperationException("Emoji panel lost its compact glass geometry or blocks the workspace.");
            // Simulate a backend that coalesces the damage and never echoes
            // the exact expanded bounds. A second request would loop forever.
            var center = chats.Emoji.Popup.SurfaceBounds.Center;
            var requested = new HashSet<Rect>();
            LiveGlassBackdrop.ExpandDamage(Window, [new Rect(center.X, center.Y, 1, 1)], bounds =>
            {
                if (!requested.Add(bounds)) throw new InvalidOperationException("Repeated glass damage in one frame.");
            });
            if (!requested.Any(bounds => bounds.Contains(chats.Emoji.Popup.SurfaceBounds)))
                throw new InvalidOperationException("A partial repaint missed the emoji backdrop.");
            MoveActionPointer(SettingsCenter(chats.Emoji.Card));
            await WaitForLoginFrameAsync();
            MoveActionPointer(new Point(2, 2));
            await WaitForLikedLayoutAsync(() => !chats.Emoji.Popup.IsVisible);
            await chats.Emoji.ToggleAsync();
            await WaitForLikedLayoutAsync(() => chats.Emoji.Popup.Reveal > .999 && !chats.Emoji.Loading);
            if (chats.Emoji.Modes.Emoji.IsHitTestVisible || chats.Emoji.Modes.Emoji.Focusable || chats.Emoji.Modes.Children.Count != 2 ||
                Math.Abs((chats.Emoji.Modes.Emoji.Bounds.X + chats.Emoji.Modes.Gif.Bounds.Right) / 2 - (chats.Emoji.Modes.Bounds.X + chats.Emoji.Modes.ActualWidth / 2)) > 1)
                throw new InvalidOperationException("Emoji footer lost its centred icon modes or passive selection.");
            CaptureUiPreview("chat-emoji-panel");
            chats.Emoji.Pick("👨‍👩‍👧‍👦");
            if (chats.Composer.Input.Text != "До 👨‍👩‍👧‍👦после" || !chats.Composer.Input.IsFocused || !chats.Emoji.Popup.IsOpen || transport.Sends != 0)
                throw new InvalidOperationException("Emoji insertion lost the caret, closed the panel or sent a message.");
            chats.Composer.Input.Undo(); if (chats.Composer.Input.Text != "До после") throw new InvalidOperationException("Emoji insertion bypassed native undo.");
            chats.Composer.Input.Text = new string('я', 19999); chats.Composer.Input.CaretPosition = 19999; chats.Emoji.Pick("👨‍👩‍👧‍👦");
            if (chats.Composer.Input.Text.Length != 19999) throw new InvalidOperationException("Emoji insertion clipped a Unicode sequence at the message limit.");
            chats.Composer.Input.Select(19989, 10); chats.Emoji.Pick("👨‍👩‍👧‍👦");
            if (chats.Composer.Input.Text.Length != 20000 || !chats.Composer.Input.Text.EndsWith("👨‍👩‍👧‍👦", StringComparison.Ordinal))
                throw new InvalidOperationException("Replacing a selection could not fit a complete emoji at the body limit.");
            chats.Composer.Input.Text = "До после";
            const string link = "https://soundcloud.com/fixture/track";
            chats.Composer.Input.Text = link; chats.Composer.Input.CaretPosition = link.Length;
            chats.Composer.MusicEditor!.Update([new(link, "Тестовый трек", null)]); chats.Emoji.Pick("🦊");
            if (chats.Composer.Input.Text != link + " 🦊") throw new InvalidOperationException("An emoji merged with the preceding music URL.");
            chats.Composer.Input.Text = "До после";
            var searchFrames = new List<double>(); void SearchSample() => searchFrames.Add(chats.Emoji.Layout.SearchReveal);
            Window.FrameRendered += SearchSample; chats.Emoji.Search.Focus(); chats.Emoji.Search.Text = "сердце";
            await WaitForLikedLayoutAsync(() => chats.Emoji.Layout.SearchReveal > .999);
            Window.FrameRendered -= SearchSample;
            await WaitForLikedLayoutAsync(() => chats.Emoji.Slots.Any(pair => pair.Value.Value == "❤️" && pair.Key.IsVisible));
            if (!searchFrames.Any(a => a is > .01 and < .99)) throw new InvalidOperationException("Emoji search snapped instead of sliding its header.");
            CaptureUiPreview("chat-emoji-search");
            bool CategoriesShown() => chats.Emoji.Layout.SearchReveal < .001 && chats.Emoji.Categories.IsVisible &&
                chats.Emoji.Categories.ActualHeight > 0 && chats.Emoji.Layout.Children[0] is FrameworkElement { Opacity: > .999, IsHitTestVisible: true };
            searchFrames.Clear(); Window.FrameRendered += SearchSample;
            chats.Emoji.Search.Text = "";
            await WaitForLikedLayoutAsync(CategoriesShown);
            Window.FrameRendered -= SearchSample;
            if (!chats.Emoji.Search.IsFocused || !searchFrames.Any(a => a is > .01 and < .99))
                throw new InvalidOperationException("Clearing emoji search did not smoothly restore interactive categories while retaining focus.");
            chats.Emoji.Card.Focus(); chats.Emoji.Search.Focus(); await WaitForLoginFrameAsync();
            if (!CategoriesShown()) throw new InvalidOperationException("Focusing an empty emoji search hid its categories again.");
            chats.Emoji.Search.Text = "сердце";
            await WaitForLikedLayoutAsync(() => chats.Emoji.Layout.SearchReveal is > .01 and < .99);
            chats.Emoji.Search.Text = "   ";
            await WaitForLikedLayoutAsync(CategoriesShown);
            chats.Emoji.Search.Text = "";
            CaptureUiPreview("chat-emoji-search-cleared");
            foreach (var group in ChatEmojiCatalog.Groups) { chats.Emoji.SelectCategory(group.Group); await WaitForLoginFrameAsync(); }
            if (ChatEmojiArtwork.CachedCount > 192) throw new InvalidOperationException("Emoji artwork cache exceeded its bound.");
            var gifTransport = new EmojiGifFixture(); chats.klipy.Dispose(); chats.klipy = new(gifTransport) { ApiKey = "local-fixture" };
            chats.Emoji.SetGifMode(true);
            await WaitForLikedLayoutAsync(() => gifTransport.SearchStarted.Task.IsCompleted && chats.Emoji.GifResults.Children.OfType<ChatMediaSkeleton>().Count() == 9 && !chats.Emoji.PanelTransition.Animating && chats.Emoji.Layout.SearchReveal > .999);
            if (chats.Emoji.GifStatus.IsVisible || chats.Emoji.GifRetry.IsVisible || chats.Emoji.Modes.Gif.IsHitTestVisible || chats.Emoji.Modes.Children.Count != 2)
                throw new InvalidOperationException("GIF metadata loading exposed a text placeholder or the wrong footer actions.");
            CaptureUiPreview("chat-gif-query-skeletons"); gifTransport.SearchReady.SetResult();
            try { await WaitForLikedLayoutAsync(() => gifTransport.Active > 0 && chats.Emoji.GifResults.Children.Count == 12); }
            catch { throw new InvalidOperationException($"GIF opening failed: active={Window.IsActive}, open={chats.Emoji.Popup.IsOpen}, mode={chats.Emoji.GifMode}, gifs={chats.Emoji.GifsOpen.Value}, results={chats.Emoji.GifResults.Children.Count}, queued={chats.Emoji.GifPreviewQueue.Count}, activeRequests={gifTransport.Active}, focus={chats.Emoji.Card.IsFocusWithin}, attach={chats.Composer.AttachButton.IsMouseOver}/{chats.Composer.AttachMenu.IsOpen}, status={chats.Emoji.GifStatus.Text}."); }
            if (gifTransport.MaximumActive > 2) throw new InvalidOperationException("GIF preview loading exceeded its concurrency bound.");
            CaptureUiPreview("chat-gif-skeletons");
            gifTransport.Ready.TrySetResult();
            await WaitForLikedLayoutAsync(() => chats.Emoji.GifResults.Children.OfType<Button>().Count(b => b.FindVisualChild<Image>() is Image { Source: not null, Opacity: > .99 }) >= 6);
            CaptureUiPreview("chat-gif-panel");
            // A routed click alone leaves the Windows cursor outside the auto-closing popup.
            void ClickPicker(Point point)
            {
                if (!OperatingSystem.IsWindows()) { RouteWaveformClick(point); return; }
                MoveActionPointer(point);
                PressActionPointer(point, true);
                PressActionPointer(point, false);
                if (chats.Emoji.Popup.IsOpen) MoveActionPointer(SettingsCenter(chats.Emoji.Search));
            }
            ClickPicker(SettingsCenter(chats.Emoji.Modes.Emoji));
            await WaitForLikedLayoutAsync(() => CategoriesShown() && !chats.Emoji.PanelTransition.Animating);
            if (!chats.Emoji.Popup.IsOpen || chats.Emoji.GifMode || chats.Emoji.Search.Text.Length != 0 || !chats.Emoji.Results.IsVisible)
                throw new InvalidOperationException($"Emoji return failed: open={chats.Emoji.Popup.IsOpen}, gif={chats.Emoji.GifMode}, queryLength={chats.Emoji.Search.Text.Length}, results={chats.Emoji.Results.IsVisible}, active={Window.IsActive}, focus={Window.FocusManager.FocusedElement?.GetType().Name}.");
            CaptureUiPreview("chat-emoji-return-from-gifs");
            ClickPicker(SettingsCenter(chats.Emoji.Modes.Gif));
            try { await WaitForLikedLayoutAsync(() => chats.Emoji.GifMode && chats.Emoji.Layout.SearchReveal > .999 && !chats.Emoji.PanelTransition.Animating &&
                chats.Emoji.GifResults.Children.OfType<Button>().Count(b => b.FindVisualChild<Image>() is Image { Source: not null, Opacity: > .99 }) >= 6); }
            catch { throw new InvalidOperationException($"GIF return failed: open={chats.Emoji.Popup.IsOpen}, gif={chats.Emoji.GifMode}, active={Window.IsActive}, focus={Window.FocusManager.FocusedElement?.GetType().Name}, results={chats.Emoji.GifResults.Children.Count}, queued={chats.Emoji.GifPreviewQueue.Count}, hover={chats.Emoji.Card.IsMouseOver}."); }
            gifTransport.FailSearch = true; await chats.Emoji.SearchGifsAsync();
            if (!chats.Emoji.GifRetry.IsVisible || !chats.Emoji.GifStatus.IsVisible || chats.Emoji.GifResults.Children.Count != 0)
                throw new InvalidOperationException("GIF failure retained loading tiles or hid the retry action.");
            gifTransport.FailSearch = false; gifTransport.EmptySearch = true; await chats.Emoji.SearchGifsAsync();
            if (chats.Emoji.GifRetry.IsVisible || chats.Emoji.GifStatus.Text != "GIF не найдены")
                throw new InvalidOperationException("Empty GIF search retained an error or loading state.");
            gifTransport.EmptySearch = false; await chats.Emoji.SearchGifsAsync();
            await WaitForLikedLayoutAsync(() => chats.Emoji.GifResults.Children.OfType<Button>().Count(b => b.FindVisualChild<Image>() is Image { Source: not null, Opacity: > .99 }) >= 6);
            var gifButton = chats.Emoji.GifResults.Children.OfType<Button>().First(); ClickPicker(SettingsCenter(gifButton));
            await WaitForLikedLayoutAsync(() => !chats.Emoji.Popup.IsVisible && chats.Composer.AttachmentDraft.Gif != null);
            if (transport.Sends != 0 || chats.MediaView.Animations.Keys.Any(image => chats.Emoji.GifResults.IsAncestorOf(image)))
                throw new InvalidOperationException("Selecting a GIF sent it directly or kept picker animations alive.");
            chats.Composer.ClearAttachments(); await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing);
            MoveActionPointer(new Point(2, 2)); Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            await chats.Emoji.ToggleAsync();
            try { await WaitForLikedLayoutAsync(() => chats.Emoji.Popup.Reveal > .999 && !chats.Emoji.Loading); }
            catch { throw new InvalidOperationException($"Emoji reopen failed: active={Window.IsActive}, open={chats.Emoji.Popup.IsOpen}, amount={chats.Emoji.Popup.Reveal}, loading={chats.Emoji.Loading}, focus={Window.FocusManager.FocusedElement?.GetType().Name}, within={chats.Emoji.Card.IsFocusWithin}, attach={chats.Composer.AttachButton.IsMouseOver}/{chats.Composer.AttachMenu.IsOpen}, importing={chats.Composer.Importing}, sending={chats.Composer.Sending}."); }
            preferences = preferences with { KlipyEnabled = false }; chats.Emoji.SetGifMode(false);
            if (!chats.Composer.EmojiButton.IsVisible || !chats.Emoji.Popup.IsOpen) throw new InvalidOperationException("Disabling GIFs removed emoji input.");
            frames.Clear(); Window.FrameRendered += Sample; RouteChatEscape();
            await WaitForLikedLayoutAsync(() => !chats.Emoji.Popup.IsVisible); Window.FrameRendered -= Sample;
            if (!frames.Any(a => a is > .01 and < .99) || !chats.Columns.DetailsOpen) throw new InvalidOperationException("Escape snapped emoji dismissal or closed details first.");
            preferences = preferences with { KlipyEnabled = true };
            chats.Info.Close(); await WaitForLikedLayoutAsync(() => !chats.Columns.Animating);
            transport.AddIncoming("А"); await chats.Data.RefreshAsync();
            chats.RequestChatBottom(); await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && !chats.chatScroll.ToBottom && chats.chatScroll.RestoreOffset == null && SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 1);
            var row = chats.ChatRows.Single(r => r.Bound && r.Message?.Body == "А");
            var target = row.Message!;
            var originalWidth = row.Bubble.ActualWidth;
            var point = new Point(row.Bubble.Bounds.Right - 8, row.Bubble.Bounds.Y + 16);
            var router = typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowInputRouter", true)!;
            var mouse = router.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static).Single(m => m.Name == "MouseButton" && m.GetParameters().Length == 10);
            mouse.Invoke(null, [Window, point, new Point(0, 0), MouseButton.Right, true, false, true, false, 1, ModifierKeys.None]);
            mouse.Invoke(null, [Window, point, new Point(0, 0), MouseButton.Right, false, false, false, false, 1, ModifierKeys.None]);
            await WaitForLikedLayoutAsync(() => chats.MessageMenu.Layer.Reveal > .999);
            var visibleActions = chats.MessageMenu.Items.Where(item => item.Button.IsVisible).Select(item => item.Action).ToArray();
            if (chats.MessageMenu.Reactions.Count != 6 || !visibleActions.SequenceEqual(["reply", "copy", "select"]))
                throw new InvalidOperationException($"Unexpected menu for an incoming text message: {chats.MessageMenu.Reactions.Count} quick reactions and actions [{string.Join(", ", visibleActions)}].");
            RouteContextRightClick(new(row.Bubble.Bounds.X + 2, row.Bubble.Bounds.Y + 8));
            if (chats.MessageMenu.Layer.IsOpen) throw new InvalidOperationException("Repeated right click on the same message reopened its menu.");
            await WaitForLikedLayoutAsync(() => !chats.MessageMenu.Layer.IsVisible);
            RouteContextRightClick(point);
            await WaitForLikedLayoutAsync(() => chats.MessageMenu.Layer.Reveal > .999);
            CaptureUiPreview("chat-message-menu");
            await chats.MessageMenu.OpenEmojiAsync();
            await WaitForLikedLayoutAsync(() => chats.Emoji.Popup.Reveal > .999 && !chats.Emoji.Loading);
            if (chats.Emoji.Target?.Id != target.Id || chats.Emoji.Modes.Gif.IsVisible)
                throw new InvalidOperationException("Extended reactions exposed GIFs or lost the target message.");
            var widths = new List<double>(); void SampleWidth() => widths.Add(row.Bubble.ActualWidth);
            Window.FrameRendered += SampleWidth;
            chats.Emoji.Pick("🦊");
            await WaitForLikedLayoutAsync(() => !chats.Composer.Sending && transport.Sends == 1 && chats.Data.Reactions.GetValueOrDefault(target.Id)?.GetValueOrDefault(42) == "🦊");
            await WaitForLikedLayoutAsync(() => !row.Reactions.Animating && !row.Content.IsResizing && row.Reactions.HasContent);
            Window.FrameRendered -= SampleWidth;
            if (!widths.Any(w => w > originalWidth + .5 && w < row.Bubble.ActualWidth - .5))
                throw new InvalidOperationException($"Adding a reaction snapped the bubble's width: {originalWidth}->{row.Bubble.ActualWidth}; {string.Join(',', widths.Select(w => w.ToString("F2")))}.");
            chats.RequestChatBottom(); await WaitForLikedLayoutAsync(() => !chats.chatScroll.ToBottom && chats.chatScroll.RestoreOffset == null && SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 1);
            if (chats.Data.Messages.Last().Body.Length > 36 || !row.Bubble.Bounds.Contains(row.Reactions.Bounds) || row.Reactions.Bounds.Bottom > viewer.Bounds.Bottom + 1 || row.Footer.Bounds.X < row.Reactions.Buttons.First(b => b.IsVisible).Bounds.Right)
            {
                CaptureUiPreview("chat-reaction-layout-failure");
                throw new InvalidOperationException($"Reaction layout: wire={chats.Data.Messages.Last().Body.Length}, bubble={row.Bubble.Bounds}, reactions={row.Reactions.Bounds}, chip={row.Reactions.Buttons.First(b => b.IsVisible).Bounds}, footer={row.Footer.Bounds}, viewport={viewer.Bounds}, scroll={viewer.VerticalOffset}/{SmoothScroll.Maximum(viewer)}.");
            }
            CaptureUiPreview("chat-message-reaction");
            var expandedWidth = row.Bubble.ActualWidth; widths.Clear(); Window.FrameRendered += SampleWidth;
            await chats.Composer.ReactAsync(target, "🦊");
            await WaitForLikedLayoutAsync(() => !row.Reactions.HasContent && !row.Reactions.Animating && !row.Content.IsResizing);
            Window.FrameRendered -= SampleWidth;
            if (!widths.Any(w => w > originalWidth + .5 && w < expandedWidth - .5) || Math.Abs(row.Bubble.ActualWidth - originalWidth) > 1)
                throw new InvalidOperationException("Removing a reaction snapped the bubble width or did not restore its original layout.");
            chats.Data.Thread.Reactions[target.Id] = new() { [42] = "🔥", [90] = "❤️" }; row.RefreshExtensions();
            await WaitForLikedLayoutAsync(() => !row.Reactions.Animating && !row.Content.IsResizing);
            if (row.Reactions.Buttons.Count(b => b.IsVisible) != 2 || row.Reactions.Buttons.Where(b => b.IsVisible).Max(b => b.Bounds.Right) > row.Footer.Bounds.X - 1)
                throw new InvalidOperationException("Two participants' reactions overlap the timestamp.");
            await VerifyEmojiPhotoCornersAsync(row);
            MoveActionPointer(new Point(2, 2));
            foreach (var requestedWidth in new[] { 780, 1000, 2560 })
            {
                var width = VerificationWindowWidth(requestedWidth);
                Window.WindowSize = WindowSize.Resizable(width, 900, minWidth: 760, minHeight: 600);
                await WaitForLikedLayoutAsync(() => Math.Abs(Window.ClientSize.Width - width) < 1 && !chats.Columns.Animating);
                await chats.Emoji.ToggleAsync();
                try { await WaitForLikedLayoutAsync(() => chats.Emoji.Popup.Reveal > .999 && !chats.Emoji.Loading); }
                catch (Exception error)
                {
                    throw new InvalidOperationException($"Resized emoji at {width}: open={chats.Emoji.Popup.IsOpen}, visible={chats.Emoji.Popup.IsVisible}, reveal={chats.Emoji.Popup.Reveal}, loading={chats.Emoji.Loading}, recipient={chats.Data.Recipient != null}, sending={chats.Composer.Sending}, voice={chats.Voice.Draft != null}, recording={chats.Voice.Recorder?.Recording}, active={Window.IsActive}, within={chats.Emoji.Card.IsFocusWithin}.", error);
                }
                if (!chats.Columns.Bounds.Contains(chats.Emoji.Popup.SurfaceBounds)) throw new InvalidOperationException($"Emoji panel escaped a resized chat workspace: requested={width}, window={Window.ClientSize}, workspace={chats.Columns.Bounds}, popup={chats.Emoji.Popup.SurfaceBounds}.");
                chats.Emoji.Close(); await WaitForLikedLayoutAsync(() => !chats.Emoji.Popup.IsVisible);
            }
            Window.WindowSize = WindowSize.Resizable(1000, 900, minWidth: 760, minHeight: 600);
            await WaitForLikedLayoutAsync(() => Math.Abs(Window.ClientSize.Width - 1000) < 1 && !chats.Columns.Animating);
            var nativeDpi = Window.Dpi;
            try
            {
                foreach (var dpi in new uint[] { 96, 110, 144, 192 })
                {
                    typeof(Window).GetMethod("SetDpi", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(Window, [dpi]);
                    Window.PerformLayout(); await WaitForLoginFrameAsync();
                    Console.WriteLine($"EMOJI_DPI_CHANGE dpi={dpi} frame={Window.LastFramePerformanceStats.FrameIndex} client={Window.ClientSize}");
                    await chats.Emoji.ToggleAsync(); await WaitForLikedLayoutAsync(() => chats.Emoji.Popup.Reveal > .999 && !chats.Emoji.Loading);
                    if (!chats.Columns.Bounds.Contains(chats.Emoji.Popup.SurfaceBounds) || chats.Emoji.Popup.SurfaceBounds.Width > 383)
                        throw new InvalidOperationException("Emoji panel escaped its bounds after a DPI change.");
                    chats.Emoji.Close(); await WaitForLikedLayoutAsync(() => !chats.Emoji.Popup.IsVisible);
                }
            }
            finally { typeof(Window).GetMethod("SetDpi", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(Window, [nativeDpi]); Window.PerformLayout(); }
            await chats.Emoji.ToggleAsync(); await chats.Data.SelectAsync(transport.Third);
            await WaitForLikedLayoutAsync(() => !chats.Emoji.Popup.IsVisible);
            if (chats.Emoji.Target != null || chats.Emoji.GifPreviewQueue.Count != 0) throw new InvalidOperationException("Switching conversation retained picker work or reaction context.");
            VerifyChatMenuOwnership();
            await chats.Data.SelectAsync(transport.Other); chats.PollTimer.Stop();
            const string unicode = "Текст 😀 ❤ 👋🏽 👨‍👩‍👧‍👦 🇨🇦 1️⃣ 日本語";
            transport.AddIncoming(unicode); await chats.Data.RefreshThreadAsync(); chats.RequestChatBottom();
            chats.Composer.Input.Text = unicode;
            await WaitForLikedLayoutAsync(() => chats.Composer.EmojiEditor?.Count == 6 && chats.ChatRows.Any(r => r.Body.Text == unicode && r.Body.EmojiCount == 6));
            chats.RequestChatBottom();
            await WaitForLikedLayoutAsync(() => !chats.chatScroll.ToBottom && !chats.Composer.Surface.IsResizing &&
                chats.ChatRows.Any(r => r.Body.Text == unicode && r.Body.Bounds.Y >= viewer.Bounds.Y && r.Body.Bounds.Bottom <= viewer.Bounds.Bottom));
            await WaitForLoginFrameAsync();
            if (ChatEmojiArtwork.TextureCount is < 1 or > 192)
                throw new InvalidOperationException("Inline Apple emoji were not rendered or exceeded the GPU texture bound.");
            var messageBody = chats.ChatRows.First(r => r.Body.Text == unicode).Body;
            var copyMessage = messageBody.CopyText;
            try
            {
                string? copiedMessage = null;
                messageBody.CopyText = value => copiedMessage = value;
                messageBody.Focus();
                RouteSelectableTextKey(Key.A, ModifierKeys.Control);
                RouteSelectableTextKey(Key.C, ModifierKeys.Control);
                if (messageBody.SelectedText != unicode || copiedMessage != unicode)
                    throw new InvalidOperationException("Shared message selection or Unicode keyboard copying regressed.");
                RouteSelectableTextKey(Key.End);
                RouteSelectableTextKey(Key.Left, ModifierKeys.Shift);
                if (messageBody.SelectedText != "語")
                    throw new InvalidOperationException("Message keyboard selection no longer follows text elements.");
            }
            finally { messageBody.CopyText = copyMessage; }
            chats.Composer.Input.SelectAll();
            if (chats.Composer.Input.SelectedText != unicode) throw new InvalidOperationException("Emoji presentation changed the selected Unicode text.");
            CaptureUiPreview("chat-apple-emoji-inline");
            chats.Composer.Input.Text = "a👨‍👩‍👧‍👦b"; chats.Composer.Input.CaretPosition = chats.Composer.Input.Text.Length - 1; chats.Composer.Input.Focus();
            typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowInputRouter", true)!
                .GetMethod("KeyDown", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!
                .Invoke(null, [Window, new KeyEventArgs(Key.Backspace, 0)]);
            if (chats.Composer.Input.Text != "ab") throw new InvalidOperationException("Backspace split a displayed emoji sequence.");
            chats.Composer.Input.Undo();
            if (chats.Composer.Input.Text != "a👨‍👩‍👧‍👦b") throw new InvalidOperationException("Undo did not restore the complete Unicode emoji.");
            chats.Composer.Input.Text = unicode;
            await chats.Composer.SendAsync();
            if (!chats.Data.Messages.Any(m => m.SenderId == 42 && m.Body == unicode))
                throw new InvalidOperationException("Inline Apple artwork changed the actual message body.");
            await VerifyChatPastePresentationAsync();
            await VerifyPublicEmojiEditorAsync();
            await VerifyGlobalEmojiTextAsync(transport);
            await VerifyGifRestorationAsync(transport, mediaFixture);
            Console.WriteLine("APPLE_EMOJI_INLINE_OK: same artwork in composer and messages; Unicode selection, whole-sequence backspace, undo and transport preserved; bounded GPU textures");
            Console.WriteLine("UI_CHAT_EMOJI_OK: native caret/undo, Russian search, bounded offline artwork, animated non-modal picker, quick/extended reactions, compact sends, embedded chips, narrow/wide layout and ownership");
        }
        catch (Exception error) { VerificationFailure = error; Console.Error.WriteLine(error); }
        finally { Window.Close(); }
    }
    private async Task VerifyGlobalEmojiTextAsync(ChatFixtureTransport transport)
    {
        // Ordinary framework controls must use the same presentation as the chat
        // composer, without an editor extension or a custom message control.
        foreach (var box in new[] { chats.Search.Field, chats.Search.MessageSearch })
        {
            box.Text = "👨‍👩‍👧‍👦";
            box.Measure(new Size(320, 48)); box.Arrange(new Rect(0, 0, 320, 48));
            var advance = box.GetCharRectInWindow(box.Text.Length).X - box.GetCharRectInWindow(0).X;
            if (Math.Abs(advance - box.FontSize * 1.3) > 1)
                throw new InvalidOperationException($"Standard search control missed emoji layout: {advance}.");
            box.SelectAll();
            if (box.SelectedText != "👨‍👩‍👧‍👦") throw new InvalidOperationException("Search presentation changed Unicode selection.");
            box.Text = "";
        }
        var label = new TextBlock().Text("😀").FontSize(20);
        label.Measure(new Size(300, 100));
        if (Math.Abs(label.DesiredSize.Width - 26) > 1)
            throw new InvalidOperationException($"A standard username/comment label bypassed emoji layout: {label.DesiredSize}.");
        transport.Other = new() { Id = 90, Username = "Друг 😀 👋🏽" };
        chats.Data.Recipient = transport.Other;
        await chats.Data.RefreshAsync();
        var message = chats.Data.Messages.Last(m => m.Body.Contains("😀", StringComparison.Ordinal));
        chats.Composer.ReplyTo(message); chats.Search.Field.Text = "Друг";
        await chats.Search.SearchSidebarAsync(); chats.Search.OpenThread(); chats.Search.MessageSearch.Text = "Текст";
        chats.Search.MessageTimer.Stop(); await chats.Search.SearchMessagesAsync();
        await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && chats.Search.Hits.Length > 0);
        await WaitForLoginFrameAsync(); CaptureUiPreview("application-apple-emoji-search-reply");
        chats.Search.CloseThread(); chats.Search.Field.Text = ""; chats.Composer.Reply = null; chats.Composer.RefreshReply();
        await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing);
        Console.WriteLine("GLOBAL_APPLE_EMOJI_OK: ordinary labels and both native search editors share whole-sequence artwork; Unicode selection retained");
    }

    private async Task VerifyGifRestorationAsync(ChatFixtureTransport transport, ChatFixtureMediaHandler media)
    {
        var gifFixture = new EmojiGifFixture(); chats.klipy.Dispose(); chats.klipy = new(gifFixture) { ApiKey = "local-fixture" };
        var code = media.Add(new(42, 90, "", [], "https://static.klipy.com/restored.gif"));
        transport.AddOwn(code); await chats.Data.RefreshAsync(); chats.RequestChatBottom();
        var viewer = (ScrollViewer)chats.chatMessagesView.FindVisualChild<ScrollViewer>()!;
        await WaitForLikedLayoutAsync(() => gifFixture.Active > 0 && !chats.chatScroll.ToBottom &&
            chats.ChatRows.Any(r => r.Message?.Body == code && r.Attachments.FindVisualChild<ChatPhotoFrame>() != null));
        await chats.Data.SelectAsync(transport.Third);
        var positions = new List<double>();
        void BeforePaint()
        {
            if (chats.Data.Recipient?.Id == 90 && chats.ChatRows.FirstOrDefault(r => r.Bound && r.Message?.Body == code) is { } row)
                positions.Add(viewer.Bounds.Bottom - row.Root.Bounds.Bottom);
        }
        Window.FrameRendered += BeforePaint;
        await chats.Data.SelectAsync(transport.Other);
        await WaitForLikedLayoutAsync(() => gifFixture.Active > 0 && !chats.chatScroll.ToBottom && chats.chatScroll.RestoreOffset == null);
        await WaitForLoginFrameAsync(); Window.FrameRendered -= BeforePaint;
        if (positions.Count == 0 || positions.Any(gap => gap > 24 || gap < -2))
            throw new InvalidOperationException($"GIF restore painted a blank gap before scrolling: {string.Join(',', positions)}.");
        gifFixture.Ready.TrySetResult();
        await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Message?.Body == code && !r.Content.IsResizing &&
            r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null }) &&
            !chats.chatScroll.ToBottom && SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 1);
        var downloads = gifFixture.Downloads;
        await chats.Data.SelectAsync(transport.Third);
        chats.Attachments.Cache.ClearDecoded();
        chats.Attachments.ResetGifCache(); // Simulate a fresh service and empty decoded cache.
        await chats.Data.SelectAsync(transport.Other);
        await WaitForLikedLayoutAsync(() => chats.ChatRows.Any(r => r.Message?.Body == code &&
            r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null }));
        if (gifFixture.Downloads != downloads)
            throw new InvalidOperationException("Recreated GIF service redownloaded encrypted cached media.");
        CaptureUiPreview("chat-gif-restored-bottom");
        Console.WriteLine("GIF_RESTORE_OK: first painted position stable while download waits; intrinsic resize follows bottom; fresh service uses encrypted disk cache");
    }

    private async Task VerifyEmojiPhotoCornersAsync(ChatBubbleRow row)
    {
        var pixels = new byte[180 * 120 * 4];
        for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = 180; pixels[i + 1] = 80; pixels[i + 2] = 30; pixels[i + 3] = 255; }
        var picture = new ChatPhotoFrame(new Size(180, 120), () => Window.IsActive);
        picture.ShowImmediate(ImageSource.FromBgraPixels(180, 120, pixels), null);
        row.Attachments.Clear(); row.Attachments.Add(picture); row.Attachments.IsVisible = true; row.Body.IsVisible = false;
        row.SetPhotoLayout(new Size(180, 120)); row.Root.InvalidateMeasure();
        chats.RequestChatBottom();
        await WaitForLikedLayoutAsync(() => !chats.chatScroll.ToBottom && chats.chatScroll.RestoreOffset == null && picture.ActualHeight > 0);
        if (row.Reactions.Bounds.Y < row.Attachments.Bounds.Bottom - .5 || row.Footer.Bounds.Bottom > row.Attachments.Bounds.Bottom + .5)
            throw new InvalidOperationException("Bare-media reactions moved its floating timestamp below the image.");
        CaptureUiPreview("chat-photo-reactions");
        using var scope = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(Aprillz.MewUI.Rendering.RenderSurfaceDescriptor.CpuPixels((int)Window.ClientSize.Width, (int)Window.ClientSize.Height, 1));
        using var context = Window.GraphicsFactory.CreateContext(surface);
        using var viewport = WindowPresentation.CaptureViewport(surface);
        context.BeginFrame(surface);
        context.Clear(Surface);
        Window.Content!.Render(context);
        context.EndFrame();
        var cpu = (Aprillz.MewUI.Rendering.ICpuPixelSurface)surface; var data = cpu.GetReadOnlyPixelSpan();
        var center = (int)(picture.Bounds.Y + picture.Bounds.Height / 2) * cpu.StrideBytes + (int)(picture.Bounds.X + picture.Bounds.Width / 2) * 4;
        if (!data.Slice(center, 3).SequenceEqual(pixels.AsSpan(0, 3)))
            throw new InvalidOperationException("The photo fixture did not render its solid center.");
        var offset = ((int)row.Attachments.Bounds.Bottom - 2) * cpu.StrideBytes + ((int)row.Attachments.Bounds.X + 1) * 4;
        if (Math.Abs(data[offset] - Surface.B) > 2 || Math.Abs(data[offset + 1] - Surface.G) > 2 || Math.Abs(data[offset + 2] - Surface.R) > 2)
            throw new InvalidOperationException($"Photo corner at {row.Attachments.Bounds} has BGR ({data[offset]}, {data[offset + 1]}, {data[offset + 2]}), expected ({Surface.B}, {Surface.G}, {Surface.R}).");
    }
    private sealed class EmojiGifFixture : HttpMessageHandler
    {
        internal readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource SearchStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource SearchReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Active, MaximumActive, Downloads;
        internal bool FailSearch, EmptySearch;
        private static readonly byte[] gif = Convert.FromBase64String("R0lGODlhBAAEAIEAAP8AAAAAAAAAAAAAACH/C05FVFNDQVBFMi4wAwEAAAAh+QQACAAAACwAAAAABAAEAAAICQABCBxIsCCAgAAh+QQBCAABACwAAAAABAAEAIEAAP8AAAAAAAAAAAAICQABCBxIsCCAgAA7");
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.Host == "api.klipy.com")
            {
                SearchStarted.TrySetResult(); await SearchReady.Task.WaitAsync(cancellationToken);
                if (FailSearch) return new(System.Net.HttpStatusCode.ServiceUnavailable);
                var items = Enumerable.Range(0, EmptySearch ? 0 : 12).Select(i => new { slug = "local-" + i, file = new { md = new { gif = new { url = "https://static.klipy.com/" + i + ".gif" } }, xs = new { gif = new { url = "https://static.klipy.com/preview-" + i + ".gif" } } } });
                return new(System.Net.HttpStatusCode.OK) { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { data = new { data = items } })) };
            }
            Interlocked.Increment(ref Downloads);
            var active = Interlocked.Increment(ref Active); MaximumActive = Math.Max(MaximumActive, active);
            try { await Ready.Task.WaitAsync(cancellationToken); return new(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(gif) }; }
            finally { Interlocked.Decrement(ref Active); }
        }
    }
}
