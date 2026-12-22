using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    internal (long Header, long Emoji) CaptureVersions =>
        (_shellControls.StartupHeader?.NavigationCard.PopupBackdropPaintVersion ?? 0, _chat.Page.Emoji.Card?.PopupBackdropPaintVersion ?? 0);

    private async Task VerifyChatEmojiUiAsync()
    {
        try
        {
            var transport = new ChatFixtureTransport();
            var mediaFixture = new ChatFixtureMediaHandler();
            _chat.Page.chatMedia.Dispose(); _chat.Page.chatMedia = new(mediaFixture);
            _runtime.Api.Session = new("chatfixture", "fixture-token", "Test"); _runtime.Api.BrowserTransport = transport;
            _identity.User = new() { Id = 42, Username = "Ты" }; _identity.SignedIn.Value = true;
            await _account.ShowWorkspaceAsync(); Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            await _navigation.PageCoordinator.OpenAsync(Page.Chats); _chat.Page.Session.PollTimer.Stop(); await _chat.Page.Data.SelectAsync(transport.Other);
            await WaitForLikedLayoutAsync(() => !_chat.Page.Scroll.State.ToBottom && !_chat.Page.Composer.Surface.IsResizing && _chat.Page.Composer.Input.IsEnabled);
            Window.WindowSize = WindowSize.Resizable(VerificationWindowWidth(1840), OperatingSystem.IsWindows() ? 760 : 900, minWidth: 760, minHeight: 600);
            _chat.Page.Info.Open(); await WaitForLikedLayoutAsync(() => !_chat.Page.Columns.Animating && _chat.Page.Columns.DetailsOpen);
            Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            MoveActionPointer(new Point(2, 2));
            if (Environment.GetEnvironmentVariable("POOKIE_EMOJI_QUALITY_PROBE") == "1")
            { VerifyEmojiSampling(); return; }
            var viewer = (ScrollViewer)_chat.Page.Messages.Control.FindVisualChild<ScrollViewer>()!;
            var column = _chat.Page.Composer.Card.Bounds; var offset = viewer.VerticalOffset;
            _chat.Page.Composer.Input.Text = "До после"; _chat.Page.Composer.Input.Select(3, 0);
            var frames = new List<double>(); void Sample() => frames.Add(_chat.Page.Emoji.Popup.Reveal);
            Window.FrameRendered += Sample;
            await _chat.Page.Emoji.ToggleAsync();
            try { await WaitForLikedLayoutAsync(() => _chat.Page.Emoji.Popup.Reveal > .999 && !_chat.Page.Emoji.Loading && _chat.Page.Emoji.Results.ActualHeight > 100); }
            catch { throw new InvalidOperationException($"Emoji opening failed: active={Window.IsActive}, open={_chat.Page.Emoji.Popup.IsOpen}, reveal={_chat.Page.Emoji.Popup.Reveal}, loading={_chat.Page.Emoji.Loading}, height={_chat.Page.Emoji.Results.ActualHeight}, focused={_chat.Page.Emoji.Card.IsFocusWithin}, mode={_chat.Page.Emoji.GifMode}."); }
            Window.FrameRendered -= Sample;
            if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("POOKIE_POPUP_PIXELS") == "1")
                await CheckPopupPixelsAsync();
            if (!frames.Any(a => a is > .01 and < .99) || !_chat.Page.Columns.DetailsOpen ||
                Math.Abs(column.X - _chat.Page.Composer.Card.Bounds.X) > 1 || Math.Abs(offset - viewer.VerticalOffset) > 1)
                throw new InvalidOperationException("Emoji panel snapped, dismissed details or moved the conversation.");
            if (_chat.Page.Emoji.Popup.SurfaceBounds.Width > 383 || _chat.Page.Emoji.Popup.SurfaceBounds.Height > 421 ||
                _chat.Page.Emoji.Popup.HitTest(new Point(2, 2)) != null || _chat.Page.Emoji.Card.Background != _chat.Page.Composer.Card.Background)
                throw new InvalidOperationException("Emoji panel lost its compact glass geometry or blocks the workspace.");
            // Simulate a backend that coalesces the damage and never echoes
            // the exact expanded bounds. A second request would loop forever.
            var center = _chat.Page.Emoji.Popup.SurfaceBounds.Center;
            var requested = new HashSet<Rect>();
            LiveGlassBackdrop.ExpandDamage(Window, [new Rect(center.X, center.Y, 1, 1)], bounds =>
            {
                if (!requested.Add(bounds)) throw new InvalidOperationException("Repeated glass damage in one frame.");
            });
            if (!requested.Any(bounds => bounds.Contains(_chat.Page.Emoji.Popup.SurfaceBounds)))
                throw new InvalidOperationException("A partial repaint missed the emoji backdrop.");
            MoveActionPointer(SettingsCenter(_chat.Page.Emoji.Card));
            await WaitForLoginFrameAsync();
            MoveActionPointer(new Point(2, 2));
            await WaitForLikedLayoutAsync(() => !_chat.Page.Emoji.Popup.IsVisible);
            await _chat.Page.Emoji.ToggleAsync();
            await WaitForLikedLayoutAsync(() => _chat.Page.Emoji.Popup.Reveal > .999 && !_chat.Page.Emoji.Loading);
            if (_chat.Page.Emoji.Modes.Emoji.IsHitTestVisible || _chat.Page.Emoji.Modes.Emoji.Focusable || _chat.Page.Emoji.Modes.Children.Count != 2 ||
                Math.Abs((_chat.Page.Emoji.Modes.Emoji.Bounds.X + _chat.Page.Emoji.Modes.Gif.Bounds.Right) / 2 - (_chat.Page.Emoji.Modes.Bounds.X + _chat.Page.Emoji.Modes.ActualWidth / 2)) > 1)
                throw new InvalidOperationException("Emoji footer lost its centred icon modes or passive selection.");
            CaptureUiPreview("chat-emoji-panel");
            _chat.Page.Emoji.Pick("👨‍👩‍👧‍👦");
            if (_chat.Page.Composer.Input.Text != "До 👨‍👩‍👧‍👦после" || !_chat.Page.Composer.Input.IsFocused || !_chat.Page.Emoji.Popup.IsOpen || transport.Sends != 0)
                throw new InvalidOperationException("Emoji insertion lost the caret, closed the panel or sent a message.");
            _chat.Page.Composer.Input.Undo(); if (_chat.Page.Composer.Input.Text != "До после") throw new InvalidOperationException("Emoji insertion bypassed native undo.");
            _chat.Page.Composer.Input.Text = new string('я', 19999); _chat.Page.Composer.Input.CaretPosition = 19999; _chat.Page.Emoji.Pick("👨‍👩‍👧‍👦");
            if (_chat.Page.Composer.Input.Text.Length != 19999) throw new InvalidOperationException("Emoji insertion clipped a Unicode sequence at the message limit.");
            _chat.Page.Composer.Input.Select(19989, 10); _chat.Page.Emoji.Pick("👨‍👩‍👧‍👦");
            if (_chat.Page.Composer.Input.Text.Length != 20000 || !_chat.Page.Composer.Input.Text.EndsWith("👨‍👩‍👧‍👦", StringComparison.Ordinal))
                throw new InvalidOperationException("Replacing a selection could not fit a complete emoji at the body limit.");
            _chat.Page.Composer.Input.Text = "До после";
            const string link = "https://soundcloud.com/fixture/track";
            _chat.Page.Composer.Input.Text = link; _chat.Page.Composer.Input.CaretPosition = link.Length;
            _chat.Page.Composer.MusicEditor!.Update([new(link, "Тестовый трек", null)]); _chat.Page.Emoji.Pick("🦊");
            if (_chat.Page.Composer.Input.Text != link + " 🦊") throw new InvalidOperationException("An emoji merged with the preceding music URL.");
            _chat.Page.Composer.Input.Text = "До после";
            var searchFrames = new List<double>(); void SearchSample() => searchFrames.Add(_chat.Page.Emoji.Layout.SearchReveal);
            Window.FrameRendered += SearchSample; _chat.Page.Emoji.Search.Focus(); _chat.Page.Emoji.Search.Text = "сердце";
            await WaitForLikedLayoutAsync(() => _chat.Page.Emoji.Layout.SearchReveal > .999);
            Window.FrameRendered -= SearchSample;
            await WaitForLikedLayoutAsync(() => _chat.Page.Emoji.Slots.Any(pair => pair.Value.Value == "❤️" && pair.Key.IsVisible));
            if (!searchFrames.Any(a => a is > .01 and < .99)) throw new InvalidOperationException("Emoji search snapped instead of sliding its header.");
            CaptureUiPreview("chat-emoji-search");
            bool CategoriesShown() => _chat.Page.Emoji.Layout.SearchReveal < .001 && _chat.Page.Emoji.Categories.IsVisible &&
                _chat.Page.Emoji.Categories.ActualHeight > 0 && _chat.Page.Emoji.Layout.Children[0] is FrameworkElement { Opacity: > .999, IsHitTestVisible: true };
            searchFrames.Clear(); Window.FrameRendered += SearchSample;
            _chat.Page.Emoji.Search.Text = "";
            await WaitForLikedLayoutAsync(CategoriesShown);
            Window.FrameRendered -= SearchSample;
            if (!_chat.Page.Emoji.Search.IsFocused || !searchFrames.Any(a => a is > .01 and < .99))
                throw new InvalidOperationException("Clearing emoji search did not smoothly restore interactive categories while retaining focus.");
            _chat.Page.Emoji.Card.Focus(); _chat.Page.Emoji.Search.Focus(); await WaitForLoginFrameAsync();
            if (!CategoriesShown()) throw new InvalidOperationException("Focusing an empty emoji search hid its categories again.");
            _chat.Page.Emoji.Search.Text = "сердце";
            await WaitForLikedLayoutAsync(() => _chat.Page.Emoji.Layout.SearchReveal is > .01 and < .99);
            _chat.Page.Emoji.Search.Text = "   ";
            await WaitForLikedLayoutAsync(CategoriesShown);
            _chat.Page.Emoji.Search.Text = "";
            CaptureUiPreview("chat-emoji-search-cleared");
            foreach (var group in ChatEmojiCatalog.Groups) { _chat.Page.Emoji.SelectCategory(group.Group); await WaitForLoginFrameAsync(); }
            if (ChatEmojiArtwork.CachedCount > 192) throw new InvalidOperationException("Emoji artwork cache exceeded its bound.");
            var gifTransport = new EmojiGifFixture(); _chat.Page.klipy.Dispose(); _chat.Page.klipy = new(gifTransport) { ApiKey = "local-fixture" };
            _chat.Page.Emoji.SetGifMode(true);
            await WaitForLikedLayoutAsync(() => gifTransport.SearchStarted.Task.IsCompleted && _chat.Page.Emoji.GifResults.Children.OfType<ChatMediaSkeleton>().Count() == 9 && !_chat.Page.Emoji.PanelTransition.Animating && _chat.Page.Emoji.Layout.SearchReveal > .999);
            if (_chat.Page.Emoji.GifStatus.IsVisible || _chat.Page.Emoji.GifRetry.IsVisible || _chat.Page.Emoji.Modes.Gif.IsHitTestVisible || _chat.Page.Emoji.Modes.Children.Count != 2)
                throw new InvalidOperationException("GIF metadata loading exposed a text placeholder or the wrong footer actions.");
            CaptureUiPreview("chat-gif-query-skeletons"); gifTransport.SearchReady.SetResult();
            try { await WaitForLikedLayoutAsync(() => gifTransport.Active > 0 && _chat.Page.Emoji.GifResults.Children.Count == 12); }
            catch { throw new InvalidOperationException($"GIF opening failed: active={Window.IsActive}, open={_chat.Page.Emoji.Popup.IsOpen}, mode={_chat.Page.Emoji.GifMode}, gifs={_chat.Page.Emoji.GifsOpen.Value}, results={_chat.Page.Emoji.GifResults.Children.Count}, queued={_chat.Page.Emoji.GifPreviewQueue.Count}, activeRequests={gifTransport.Active}, focus={_chat.Page.Emoji.Card.IsFocusWithin}, attach={_chat.Page.Composer.AttachButton.IsMouseOver}/{_chat.Page.Composer.AttachMenu.IsOpen}, status={_chat.Page.Emoji.GifStatus.Text}."); }
            if (gifTransport.MaximumActive > 2) throw new InvalidOperationException("GIF preview loading exceeded its concurrency bound.");
            CaptureUiPreview("chat-gif-skeletons");
            gifTransport.Ready.TrySetResult();
            await WaitForLikedLayoutAsync(() => _chat.Page.Emoji.GifResults.Children.OfType<Button>().Count(b => b.FindVisualChild<Image>() is Image { Source: not null, Opacity: > .99 }) >= 6);
            CaptureUiPreview("chat-gif-panel");
            // A routed click alone leaves the Windows cursor outside the auto-closing popup.
            void ClickPicker(Point point)
            {
                if (!OperatingSystem.IsWindows()) { RouteWaveformClick(point); return; }
                MoveActionPointer(point);
                PressActionPointer(point, true);
                PressActionPointer(point, false);
                if (_chat.Page.Emoji.Popup.IsOpen) MoveActionPointer(SettingsCenter(_chat.Page.Emoji.Search));
            }
            ClickPicker(SettingsCenter(_chat.Page.Emoji.Modes.Emoji));
            await WaitForLikedLayoutAsync(() => CategoriesShown() && !_chat.Page.Emoji.PanelTransition.Animating);
            if (!_chat.Page.Emoji.Popup.IsOpen || _chat.Page.Emoji.GifMode || _chat.Page.Emoji.Search.Text.Length != 0 || !_chat.Page.Emoji.Results.IsVisible)
                throw new InvalidOperationException($"Emoji return failed: open={_chat.Page.Emoji.Popup.IsOpen}, gif={_chat.Page.Emoji.GifMode}, queryLength={_chat.Page.Emoji.Search.Text.Length}, results={_chat.Page.Emoji.Results.IsVisible}, active={Window.IsActive}, focus={Window.FocusManager.FocusedElement?.GetType().Name}.");
            CaptureUiPreview("chat-emoji-return-from-gifs");
            ClickPicker(SettingsCenter(_chat.Page.Emoji.Modes.Gif));
            try { await WaitForLikedLayoutAsync(() => _chat.Page.Emoji.GifMode && _chat.Page.Emoji.Layout.SearchReveal > .999 && !_chat.Page.Emoji.PanelTransition.Animating &&
                _chat.Page.Emoji.GifResults.Children.OfType<Button>().Count(b => b.FindVisualChild<Image>() is Image { Source: not null, Opacity: > .99 }) >= 6); }
            catch { throw new InvalidOperationException($"GIF return failed: open={_chat.Page.Emoji.Popup.IsOpen}, gif={_chat.Page.Emoji.GifMode}, active={Window.IsActive}, focus={Window.FocusManager.FocusedElement?.GetType().Name}, results={_chat.Page.Emoji.GifResults.Children.Count}, queued={_chat.Page.Emoji.GifPreviewQueue.Count}, hover={_chat.Page.Emoji.Card.IsMouseOver}."); }
            gifTransport.FailSearch = true; await _chat.Page.Emoji.SearchGifsAsync();
            if (!_chat.Page.Emoji.GifRetry.IsVisible || !_chat.Page.Emoji.GifStatus.IsVisible || _chat.Page.Emoji.GifResults.Children.Count != 0)
                throw new InvalidOperationException("GIF failure retained loading tiles or hid the retry action.");
            gifTransport.FailSearch = false; gifTransport.EmptySearch = true; await _chat.Page.Emoji.SearchGifsAsync();
            if (_chat.Page.Emoji.GifRetry.IsVisible || _chat.Page.Emoji.GifStatus.Text != "GIF не найдены")
                throw new InvalidOperationException("Empty GIF search retained an error or loading state.");
            gifTransport.EmptySearch = false; await _chat.Page.Emoji.SearchGifsAsync();
            await WaitForLikedLayoutAsync(() => _chat.Page.Emoji.GifResults.Children.OfType<Button>().Count(b => b.FindVisualChild<Image>() is Image { Source: not null, Opacity: > .99 }) >= 6);
            var gifButton = _chat.Page.Emoji.GifResults.Children.OfType<Button>().First(); ClickPicker(SettingsCenter(gifButton));
            await WaitForLikedLayoutAsync(() => !_chat.Page.Emoji.Popup.IsVisible && _chat.Page.Composer.AttachmentDraft.Gif != null);
            if (transport.Sends != 0 || _chat.Page.MediaView.Animations.Keys.Any(image => _chat.Page.Emoji.GifResults.IsAncestorOf(image)))
                throw new InvalidOperationException("Selecting a GIF sent it directly or kept picker animations alive.");
            _chat.Page.Composer.ClearAttachments(); await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing);
            MoveActionPointer(new Point(2, 2)); Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            await _chat.Page.Emoji.ToggleAsync();
            try { await WaitForLikedLayoutAsync(() => _chat.Page.Emoji.Popup.Reveal > .999 && !_chat.Page.Emoji.Loading); }
            catch { throw new InvalidOperationException($"Emoji reopen failed: active={Window.IsActive}, open={_chat.Page.Emoji.Popup.IsOpen}, amount={_chat.Page.Emoji.Popup.Reveal}, loading={_chat.Page.Emoji.Loading}, focus={Window.FocusManager.FocusedElement?.GetType().Name}, within={_chat.Page.Emoji.Card.IsFocusWithin}, attach={_chat.Page.Composer.AttachButton.IsMouseOver}/{_chat.Page.Composer.AttachMenu.IsOpen}, importing={_chat.Page.Composer.Importing}, sending={_chat.Page.Composer.Sending}."); }
            _options.Preferences = _options.Preferences with { KlipyEnabled = false }; _chat.Page.Emoji.SetGifMode(false);
            if (!_chat.Page.Composer.EmojiButton.IsVisible || !_chat.Page.Emoji.Popup.IsOpen) throw new InvalidOperationException("Disabling GIFs removed emoji input.");
            frames.Clear(); Window.FrameRendered += Sample; RouteChatEscape();
            await WaitForLikedLayoutAsync(() => !_chat.Page.Emoji.Popup.IsVisible); Window.FrameRendered -= Sample;
            if (!frames.Any(a => a is > .01 and < .99) || !_chat.Page.Columns.DetailsOpen) throw new InvalidOperationException("Escape snapped emoji dismissal or closed details first.");
            _options.Preferences = _options.Preferences with { KlipyEnabled = true };
            _chat.Page.Info.Close(); await WaitForLikedLayoutAsync(() => !_chat.Page.Columns.Animating);
            transport.AddIncoming("А"); await _chat.Page.Data.RefreshAsync();
            _chat.Page.Scroll.RequestBottom(); await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && !_chat.Page.Scroll.State.ToBottom && _chat.Page.Scroll.State.RestoreOffset == null && SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 1);
            var row = _chat.Page.Messages.Rows.Single(r => r.Bound && r.Message?.Body == "А");
            var target = row.Message!;
            var originalWidth = row.Bubble.ActualWidth;
            var point = new Point(row.Bubble.Bounds.Right - 8, row.Bubble.Bounds.Y + 16);
            var router = typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowInputRouter", true)!;
            var mouse = router.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static).Single(m => m.Name == "MouseButton" && m.GetParameters().Length == 10);
            mouse.Invoke(null, [Window, point, new Point(0, 0), MouseButton.Right, true, false, true, false, 1, ModifierKeys.None]);
            mouse.Invoke(null, [Window, point, new Point(0, 0), MouseButton.Right, false, false, false, false, 1, ModifierKeys.None]);
            await WaitForLikedLayoutAsync(() => _chat.Page.Overlays.Menu.Layer.Reveal > .999);
            var visibleActions = _chat.Page.Overlays.Menu.Items.Where(item => item.Button.IsVisible).Select(item => item.Action).ToArray();
            if (_chat.Page.Overlays.Menu.Reactions.Count != 6 || !visibleActions.SequenceEqual(["reply", "copy", "select"]))
                throw new InvalidOperationException($"Unexpected menu for an incoming text message: {_chat.Page.Overlays.Menu.Reactions.Count} quick reactions and actions [{string.Join(", ", visibleActions)}].");
            RouteContextRightClick(new(row.Bubble.Bounds.X + 2, row.Bubble.Bounds.Y + 8));
            if (_chat.Page.Overlays.Menu.Layer.IsOpen) throw new InvalidOperationException("Repeated right click on the same message reopened its menu.");
            await WaitForLikedLayoutAsync(() => !_chat.Page.Overlays.Menu.Layer.IsVisible);
            RouteContextRightClick(point);
            await WaitForLikedLayoutAsync(() => _chat.Page.Overlays.Menu.Layer.Reveal > .999);
            CaptureUiPreview("chat-message-menu");
            await _chat.Page.Overlays.Menu.OpenEmojiAsync();
            await WaitForLikedLayoutAsync(() => _chat.Page.Emoji.Popup.Reveal > .999 && !_chat.Page.Emoji.Loading);
            if (_chat.Page.Emoji.Target?.Id != target.Id || _chat.Page.Emoji.Modes.Gif.IsVisible)
                throw new InvalidOperationException("Extended reactions exposed GIFs or lost the target message.");
            var widths = new List<double>(); void SampleWidth() => widths.Add(row.Bubble.ActualWidth);
            Window.FrameRendered += SampleWidth;
            _chat.Page.Emoji.Pick("🦊");
            await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Sending && transport.Sends == 1 && _chat.Page.Data.Reactions.GetValueOrDefault(target.Id)?.GetValueOrDefault(42) == "🦊");
            await WaitForLikedLayoutAsync(() => !row.Reactions.Animating && !row.Content.IsResizing && row.Reactions.HasContent);
            Window.FrameRendered -= SampleWidth;
            if (!widths.Any(w => w > originalWidth + .5 && w < row.Bubble.ActualWidth - .5))
                throw new InvalidOperationException($"Adding a reaction snapped the bubble's width: {originalWidth}->{row.Bubble.ActualWidth}; {string.Join(',', widths.Select(w => w.ToString("F2")))}.");
            _chat.Page.Scroll.RequestBottom(); await WaitForLikedLayoutAsync(() => !_chat.Page.Scroll.State.ToBottom && _chat.Page.Scroll.State.RestoreOffset == null && SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 1);
            if (_chat.Page.Data.Messages.Last().Body.Length > 36 || !row.Bubble.Bounds.Contains(row.Reactions.Bounds) || row.Reactions.Bounds.Bottom > viewer.Bounds.Bottom + 1 || row.Footer.Bounds.X < row.Reactions.Buttons.First(b => b.IsVisible).Bounds.Right)
            {
                CaptureUiPreview("chat-reaction-layout-failure");
                throw new InvalidOperationException($"Reaction layout: wire={_chat.Page.Data.Messages.Last().Body.Length}, bubble={row.Bubble.Bounds}, reactions={row.Reactions.Bounds}, chip={row.Reactions.Buttons.First(b => b.IsVisible).Bounds}, footer={row.Footer.Bounds}, viewport={viewer.Bounds}, scroll={viewer.VerticalOffset}/{SmoothScroll.Maximum(viewer)}.");
            }
            CaptureUiPreview("chat-message-reaction");
            var expandedWidth = row.Bubble.ActualWidth; widths.Clear(); Window.FrameRendered += SampleWidth;
            await _chat.Page.Composer.ReactAsync(target, "🦊");
            await WaitForLikedLayoutAsync(() => !row.Reactions.HasContent && !row.Reactions.Animating && !row.Content.IsResizing);
            Window.FrameRendered -= SampleWidth;
            if (!widths.Any(w => w > originalWidth + .5 && w < expandedWidth - .5) || Math.Abs(row.Bubble.ActualWidth - originalWidth) > 1)
                throw new InvalidOperationException("Removing a reaction snapped the bubble width or did not restore its original layout.");
            _chat.Page.Data.Thread.Reactions[target.Id] = new() { [42] = "🔥", [90] = "❤️" }; row.RefreshExtensions();
            await WaitForLikedLayoutAsync(() => !row.Reactions.Animating && !row.Content.IsResizing);
            if (row.Reactions.Buttons.Count(b => b.IsVisible) != 2 || row.Reactions.Buttons.Where(b => b.IsVisible).Max(b => b.Bounds.Right) > row.Footer.Bounds.X - 1)
                throw new InvalidOperationException("Two participants' reactions overlap the timestamp.");
            await VerifyEmojiPhotoCornersAsync(row);
            MoveActionPointer(new Point(2, 2));
            foreach (var requestedWidth in new[] { 780, 1000, 2560 })
            {
                var width = VerificationWindowWidth(requestedWidth);
                Window.WindowSize = WindowSize.Resizable(width, 900, minWidth: 760, minHeight: 600);
                await WaitForLikedLayoutAsync(() => Math.Abs(Window.ClientSize.Width - width) < 1 && !_chat.Page.Columns.Animating);
                await _chat.Page.Emoji.ToggleAsync();
                try { await WaitForLikedLayoutAsync(() => _chat.Page.Emoji.Popup.Reveal > .999 && !_chat.Page.Emoji.Loading); }
                catch (Exception error)
                {
                    throw new InvalidOperationException($"Resized emoji at {width}: open={_chat.Page.Emoji.Popup.IsOpen}, visible={_chat.Page.Emoji.Popup.IsVisible}, reveal={_chat.Page.Emoji.Popup.Reveal}, loading={_chat.Page.Emoji.Loading}, recipient={_chat.Page.Data.Recipient != null}, sending={_chat.Page.Composer.Sending}, voice={_chat.Page.Voice.Draft != null}, recording={_chat.Page.Voice.Recorder?.Recording}, active={Window.IsActive}, within={_chat.Page.Emoji.Card.IsFocusWithin}.", error);
                }
                if (!_chat.Page.Columns.Bounds.Contains(_chat.Page.Emoji.Popup.SurfaceBounds)) throw new InvalidOperationException($"Emoji panel escaped a resized chat workspace: requested={width}, window={Window.ClientSize}, workspace={_chat.Page.Columns.Bounds}, popup={_chat.Page.Emoji.Popup.SurfaceBounds}.");
                _chat.Page.Emoji.Close(); await WaitForLikedLayoutAsync(() => !_chat.Page.Emoji.Popup.IsVisible);
            }
            Window.WindowSize = WindowSize.Resizable(1000, 900, minWidth: 760, minHeight: 600);
            await WaitForLikedLayoutAsync(() => Math.Abs(Window.ClientSize.Width - 1000) < 1 && !_chat.Page.Columns.Animating);
            var nativeDpi = Window.Dpi;
            try
            {
                foreach (var dpi in new uint[] { 96, 110, 144, 192 })
                {
                    typeof(Window).GetMethod("SetDpi", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(Window, [dpi]);
                    Window.PerformLayout(); await WaitForLoginFrameAsync();
                    Console.WriteLine($"EMOJI_DPI_CHANGE dpi={dpi} frame={Window.LastFramePerformanceStats.FrameIndex} client={Window.ClientSize}");
                    await _chat.Page.Emoji.ToggleAsync(); await WaitForLikedLayoutAsync(() => _chat.Page.Emoji.Popup.Reveal > .999 && !_chat.Page.Emoji.Loading);
                    if (!_chat.Page.Columns.Bounds.Contains(_chat.Page.Emoji.Popup.SurfaceBounds) || _chat.Page.Emoji.Popup.SurfaceBounds.Width > 383)
                        throw new InvalidOperationException("Emoji panel escaped its bounds after a DPI change.");
                    _chat.Page.Emoji.Close(); await WaitForLikedLayoutAsync(() => !_chat.Page.Emoji.Popup.IsVisible);
                }
            }
            finally { typeof(Window).GetMethod("SetDpi", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(Window, [nativeDpi]); Window.PerformLayout(); }
            await _chat.Page.Emoji.ToggleAsync(); await _chat.Page.Data.SelectAsync(transport.Third);
            await WaitForLikedLayoutAsync(() => !_chat.Page.Emoji.Popup.IsVisible);
            if (_chat.Page.Emoji.Target != null || _chat.Page.Emoji.GifPreviewQueue.Count != 0) throw new InvalidOperationException("Switching conversation retained picker work or reaction context.");
            VerifyChatMenuOwnership();
            await _chat.Page.Data.SelectAsync(transport.Other); _chat.Page.Session.PollTimer.Stop();
            const string unicode = "Текст 😀 ❤ 👋🏽 👨‍👩‍👧‍👦 🇨🇦 1️⃣ 日本語";
            transport.AddIncoming(unicode); await _chat.Page.Data.RefreshThreadAsync(); _chat.Page.Scroll.RequestBottom();
            _chat.Page.Composer.Input.Text = unicode;
            await WaitForLikedLayoutAsync(() => _chat.Page.Composer.EmojiEditor?.Count == 6 && _chat.Page.Messages.Rows.Any(r => r.Body.Text == unicode && r.Body.EmojiCount == 6));
            _chat.Page.Scroll.RequestBottom();
            await WaitForLikedLayoutAsync(() => !_chat.Page.Scroll.State.ToBottom && !_chat.Page.Composer.Surface.IsResizing &&
                _chat.Page.Messages.Rows.Any(r => r.Body.Text == unicode && r.Body.Bounds.Y >= viewer.Bounds.Y && r.Body.Bounds.Bottom <= viewer.Bounds.Bottom));
            await WaitForLoginFrameAsync();
            if (ChatEmojiArtwork.TextureCount is < 1 or > 192)
                throw new InvalidOperationException("Inline Apple emoji were not rendered or exceeded the GPU texture bound.");
            var messageBody = _chat.Page.Messages.Rows.First(r => r.Body.Text == unicode).Body;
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
            _chat.Page.Composer.Input.SelectAll();
            if (_chat.Page.Composer.Input.SelectedText != unicode) throw new InvalidOperationException("Emoji presentation changed the selected Unicode text.");
            CaptureUiPreview("chat-apple-emoji-inline");
            _chat.Page.Composer.Input.Text = "a👨‍👩‍👧‍👦b"; _chat.Page.Composer.Input.CaretPosition = _chat.Page.Composer.Input.Text.Length - 1; _chat.Page.Composer.Input.Focus();
            typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowInputRouter", true)!
                .GetMethod("KeyDown", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!
                .Invoke(null, [Window, new KeyEventArgs(Key.Backspace, 0)]);
            if (_chat.Page.Composer.Input.Text != "ab") throw new InvalidOperationException("Backspace split a displayed emoji sequence.");
            _chat.Page.Composer.Input.Undo();
            if (_chat.Page.Composer.Input.Text != "a👨‍👩‍👧‍👦b") throw new InvalidOperationException("Undo did not restore the complete Unicode emoji.");
            _chat.Page.Composer.Input.Text = unicode;
            await _chat.Page.Composer.SendAsync();
            if (!_chat.Page.Data.Messages.Any(m => m.SenderId == 42 && m.Body == unicode))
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
        foreach (var box in new[] { _chat.Page.Search.Field, _chat.Page.Search.MessageSearch })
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
        _chat.Page.Data.Recipient = transport.Other;
        await _chat.Page.Data.RefreshAsync();
        var message = _chat.Page.Data.Messages.Last(m => m.Body.Contains("😀", StringComparison.Ordinal));
        _chat.Page.Composer.ReplyTo(message); _chat.Page.Search.Field.Text = "Друг";
        await _chat.Page.Search.SearchSidebarAsync(); _chat.Page.Search.OpenThread(); _chat.Page.Search.MessageSearch.Text = "Текст";
        _chat.Page.Search.MessageTimer.Stop(); await _chat.Page.Search.SearchMessagesAsync();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && _chat.Page.Search.Hits.Length > 0);
        await WaitForLoginFrameAsync(); CaptureUiPreview("application-apple-emoji-search-reply");
        _chat.Page.Search.CloseThread(); _chat.Page.Search.Field.Text = ""; _chat.Page.Composer.Reply = null; _chat.Page.Composer.RefreshReply();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing);
        Console.WriteLine("GLOBAL_APPLE_EMOJI_OK: ordinary labels and both native search editors share whole-sequence artwork; Unicode selection retained");
    }

    private async Task VerifyGifRestorationAsync(ChatFixtureTransport transport, ChatFixtureMediaHandler media)
    {
        var gifFixture = new EmojiGifFixture(); _chat.Page.klipy.Dispose(); _chat.Page.klipy = new(gifFixture) { ApiKey = "local-fixture" };
        var code = media.Add(new(42, 90, "", [], "https://static.klipy.com/restored.gif"));
        transport.AddOwn(code); await _chat.Page.Data.RefreshAsync(); _chat.Page.Scroll.RequestBottom();
        var viewer = (ScrollViewer)_chat.Page.Messages.Control.FindVisualChild<ScrollViewer>()!;
        await WaitForLikedLayoutAsync(() => gifFixture.Active > 0 && !_chat.Page.Scroll.State.ToBottom &&
            _chat.Page.Messages.Rows.Any(r => r.Message?.Body == code && r.Attachments.FindVisualChild<ChatPhotoFrame>() != null));
        await _chat.Page.Data.SelectAsync(transport.Third);
        var positions = new List<double>();
        void BeforePaint()
        {
            if (_chat.Page.Data.Recipient?.Id == 90 && _chat.Page.Messages.Rows.FirstOrDefault(r => r.Bound && r.Message?.Body == code) is { } row)
                positions.Add(viewer.Bounds.Bottom - row.Root.Bounds.Bottom);
        }
        Window.FrameRendered += BeforePaint;
        await _chat.Page.Data.SelectAsync(transport.Other);
        await WaitForLikedLayoutAsync(() => gifFixture.Active > 0 && !_chat.Page.Scroll.State.ToBottom && _chat.Page.Scroll.State.RestoreOffset == null);
        await WaitForLoginFrameAsync(); Window.FrameRendered -= BeforePaint;
        if (positions.Count == 0 || positions.Any(gap => gap > 24 || gap < -2))
            throw new InvalidOperationException($"GIF restore painted a blank gap before scrolling: {string.Join(',', positions)}.");
        gifFixture.Ready.TrySetResult();
        await WaitForLikedLayoutAsync(() => _chat.Page.Messages.Rows.Any(r => r.Message?.Body == code && !r.Content.IsResizing &&
            r.Attachments.FindVisualChild<ChatPhotoFrame>() is ChatPhotoFrame { Picture.Source: not null }) &&
            !_chat.Page.Scroll.State.ToBottom && SmoothScroll.Maximum(viewer) - viewer.VerticalOffset < 1);
        var downloads = gifFixture.Downloads;
        await _chat.Page.Data.SelectAsync(transport.Third);
        _chat.Page.Attachments.Cache.ClearDecoded();
        _chat.Page.Attachments.ResetGifCache(); // Simulate a fresh service and empty decoded cache.
        await _chat.Page.Data.SelectAsync(transport.Other);
        await WaitForLikedLayoutAsync(() => _chat.Page.Messages.Rows.Any(r => r.Message?.Body == code &&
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
        _chat.Page.Scroll.RequestBottom();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Scroll.State.ToBottom && _chat.Page.Scroll.State.RestoreOffset == null && picture.ActualHeight > 0);
        if (row.Reactions.Bounds.Y < row.Attachments.Bounds.Bottom - .5 || row.Footer.Bounds.Bottom > row.Attachments.Bounds.Bottom + .5)
            throw new InvalidOperationException("Bare-media reactions moved its floating timestamp below the image.");
        CaptureUiPreview("chat-photo-reactions");
        using var scope = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(Aprillz.MewUI.Rendering.RenderSurfaceDescriptor.CpuPixels((int)Window.ClientSize.Width, (int)Window.ClientSize.Height, 1));
        using var context = Window.GraphicsFactory.CreateContext(surface);
        using var viewport = WindowPresentation.CaptureViewport(surface);
        context.BeginFrame(surface);
        context.Clear(ShellAppearance.Surface);
        Window.Content!.Render(context);
        context.EndFrame();
        var cpu = (Aprillz.MewUI.Rendering.ICpuPixelSurface)surface; var data = cpu.GetReadOnlyPixelSpan();
        var center = (int)(picture.Bounds.Y + picture.Bounds.Height / 2) * cpu.StrideBytes + (int)(picture.Bounds.X + picture.Bounds.Width / 2) * 4;
        if (!data.Slice(center, 3).SequenceEqual(pixels.AsSpan(0, 3)))
            throw new InvalidOperationException("The photo fixture did not render its solid center.");
        var offset = ((int)row.Attachments.Bounds.Bottom - 2) * cpu.StrideBytes + ((int)row.Attachments.Bounds.X + 1) * 4;
        if (Math.Abs(data[offset] - ShellAppearance.Surface.B) > 2 || Math.Abs(data[offset + 1] - ShellAppearance.Surface.G) > 2 || Math.Abs(data[offset + 2] - ShellAppearance.Surface.R) > 2)
            throw new InvalidOperationException($"Photo corner at {row.Attachments.Bounds} has BGR ({data[offset]}, {data[offset + 1]}, {data[offset + 2]}), expected ({ShellAppearance.Surface.B}, {ShellAppearance.Surface.G}, {ShellAppearance.Surface.R}).");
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
