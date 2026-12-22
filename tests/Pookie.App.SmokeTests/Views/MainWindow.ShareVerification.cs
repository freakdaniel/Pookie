using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;
using Aprillz.MewUI.Rendering;
using Pookie.SoundCloud;
using System.Net;
using System.Xml.Linq;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifySharePanelAsync(SoundCloudTrack track, LibraryItem playlist)
    {
        // This helper also runs from the full collections suite, independently
        // of the Share benchmark. Always install its local browser fixture.
        PrepareShareWidgetFixture();
        var previous = sharing.Clipboard;
        var clipboard = new ShareClipboard(); sharing.Clipboard = clipboard;
        try
        {
            MoveActionPointer(new(2, 2)); collectionFilter.Focus();
            var trigger = Window.FocusManager.FocusedElement;
            track = track with { PermalinkUrl = "https://soundcloud.com/fixture/shared-track/s-secret?secret_token=s-private", Duration = 180000, PlaybackCount = 65400 };
            sharing.OpenTrack(track);
            await WaitForLikedLayoutAsync(() => sharing.Dialog.IsOpen && !sharing.Dialog.Running && !sharing.Content.Resizing && sharing.Preview.Opacity == 1 && sharing.Copy.ActualWidth > 0);
            if (sharing.Link.Focusable || !sharing.FocusAnchor.IsFocused || !sharing.TimeAction.IsVisible || sharing.Link.Text != track.PermalinkUrl)
                throw new InvalidOperationException("Share panel lost its target, private link, initial focus or read-only URL.");
            VerifyShareChrome();
            await VerifyTabHoverFadeAsync(sharing.Tabs[1]);
            await VerifySharePageTransitionsAsync();
            if (sharing.StartSeconds != null || sharing.TimeAction.Width != 48 || sharing.Tab.Value != 0 || sharing.Destinations.Count != 5)
                throw new InvalidOperationException("Share retained playback position, another tab or missing destinations.");
            if (sharing.Destinations.Any(button => TooltipHints.TextFor(button) != null || button.ToolTip != null))
                throw new InvalidOperationException("Share destinations retained redundant tooltips above their visible captions.");
            RouteWaveformClick(SettingsCenter(sharing.TimeAction));
            await WaitForLikedLayoutAsync(() => sharing.TimePopup?.Reveal == 1 && sharing.Minutes.IsFocused);
            await WaitForLoginFrameAsync();
            if (!sharing.Minutes.IsFocused || sharing.Minutes.SelectionLength != sharing.Minutes.Text.Length)
                throw new InvalidOperationException("Time popup lost initial focus or select-all.");
            var popupLayer = (ChatPopupLayer)VisualTree.Find(sharing.TimePopup!, element => element is ChatPopupLayer)!;
            await WaitForLikedLayoutAsync(() => popupLayer.HasGlassBackdrop);
            var popupCard = (GlassCard)VisualTree.Find(sharing.TimePopup!, element => element is GlassCard)!;
            RouteWaveformClick(new(popupCard.Bounds.X + 12, popupCard.Bounds.Y + 12));
            await WaitForLoginFrameAsync();
            if (!sharing.TimePopup!.IsOpen || !sharing.Dialog.IsOpen || sharing.Minutes.IsFocusWithin || sharing.Seconds.IsFocusWithin || !popupCard.IsFocused ||
                new[] { sharing.Hours, sharing.Minutes, sharing.Seconds }.Any(field => field.SelectionLength != 0))
                throw new InvalidOperationException("Blank popup click closed it or retained an input caret/selection.");
            RouteWaveformClick(SettingsCenter(sharing.Minutes));
            if (!sharing.Minutes.IsFocused) throw new InvalidOperationException("Time input did not resume after a blank click.");
            await VerifyPopupGlassSourceAsync(popupLayer);
            CaptureUiPreview("share-time-popup");
            RouteShareKey(Key.Tab);
            if (!sharing.Seconds.IsFocused) throw new InvalidOperationException("Time popup Tab escaped the editor.");
            sharing.Minutes.Text = "01"; sharing.Seconds.Text = "23";
            if (sharing.Link.Text != track.PermalinkUrl) throw new InvalidOperationException("Time draft changed the link before applying.");
            RouteShareKey(Key.Enter);
            if (sharing.TimePopup!.IsOpen || sharing.TimeAction.Width != 48)
                throw new InvalidOperationException("Applying time did not close the popup or snapped the width.");
            await Task.Delay(60, lifetime.Token); await WaitForLoginFrameAsync();
            if (sharing.TimeAction.Width <= 48 || sharing.TimePrefix.Opacity <= 0)
                throw new InvalidOperationException("Selected time failed to animate into the icon button.");
            await WaitForLikedLayoutAsync(() => !sharing.TimeMotion.IsRunning);
            if (sharing.TimeLabel.Text != "1:23" || sharing.TimePrefix.Opacity != 1 || sharing.TimeLabel.Bounds.X >= sharing.TimeAction.Bounds.Right - 20)
                throw new InvalidOperationException("Time label did not settle left of the icon.");
            if (!sharing.Link.Text.EndsWith("#t=1:23", StringComparison.Ordinal) || !sharing.Link.Text.Contains("secret_token=s-private"))
                throw new InvalidOperationException("Timed sharing removed the private access token or failed to add the timestamp.");
            RouteWaveformClick(SettingsCenter(sharing.Copy));
            if (clipboard.Text != sharing.Link.Text || TooltipHints.TextFor(sharing.Copy) != "Скопировано" ||
                !sharing.CopyIcon.Confirmed || !sharing.CopyIcon.Animating)
                throw new InvalidOperationException("Share copy button did not write the displayed link.");
            await Task.Delay(250, lifetime.Token); await WaitForLoginFrameAsync();
            CaptureUiPreview("share-track");
            await VerifyShareCopyFeedbackAsync(clipboard);
            sharing.ToggleTime();
            await WaitForLikedLayoutAsync(() => sharing.TimePopup!.Reveal == 1 && sharing.Minutes.IsFocused);
            var appliedLink = sharing.Link.Text;
            if (sharing.Hours.IsVisible || !sharing.Minutes.IsVisible || TooltipHints.TextFor(sharing.Minutes) != null || TooltipHints.TextFor(sharing.Seconds) != null)
                throw new InvalidOperationException("Sub-hour timecode retained hours or redundant field tooltips.");
            var restingBackground = sharing.Minutes.Background;
            sharing.Seconds.Text = "99";
            if (!sharing.TimeFields.Invalid || !sharing.TimeFields.Animating || sharing.Minutes.Background != restingBackground)
                throw new InvalidOperationException("Invalid timecode did not start smooth field feedback.");
            await Task.Delay(65, lifetime.Token); await WaitForLoginFrameAsync();
            if (sharing.Minutes.Background == restingBackground || sharing.TimeFields.Offset == 0)
                throw new InvalidOperationException("Invalid timecode did not animate red and shake.");
            await WaitForLikedLayoutAsync(() => !sharing.TimeFields.Animating);
            if (sharing.Minutes.Background != ShareTimeFields.ErrorSurface || sharing.Minutes.Foreground != ShareTimeFields.ErrorText)
                throw new InvalidOperationException("Invalid timecode did not settle on red inputs and digits.");
            CaptureUiPreview("share-time-error");
            sharing.Seconds.Text = "23";
            await WaitForLikedLayoutAsync(() => !sharing.TimeFields.Animating);
            if (sharing.TimeFields.Invalid || sharing.Minutes.Background != TrackButtons.TonalSurface || sharing.Minutes.Foreground != TrackButtons.OnSurface)
                throw new InvalidOperationException("Correcting timecode did not restore normal field colors.");
            foreach (var (hours, minutes, seconds) in new[] { ("00", "00", "99"), ("00", "60", "00"), ("00", "03", "01"), ("00", "-1", "00"), ("00", "aa", "00"), ("00", "", "00") })
            {
                sharing.Hours.Text = hours; sharing.Minutes.Text = minutes; sharing.Seconds.Text = seconds;
                if (sharing.TimeApply.IsEnabled || !sharing.Copy.IsEnabled || sharing.Link.Text != appliedLink)
                    throw new InvalidOperationException("Invalid time draft changed the applied link or enabled confirmation.");
            }
            RouteShareKey(Key.Escape);
            if (sharing.TimePopup!.IsOpen || !sharing.Dialog.IsOpen || sharing.Link.Text != appliedLink)
                throw new InvalidOperationException("Escape did not cancel only the time draft.");
            sharing.ToggleTime();
            if (sharing.Minutes.Text != "01" || sharing.Seconds.Text != "23")
                throw new InvalidOperationException("Cancelled draft replaced the committed time.");
            sharing.Hours.Text = "00"; sharing.Minutes.Text = "00"; sharing.Seconds.Text = "00"; sharing.CommitTime();
            if (!sharing.Copy.IsEnabled || !sharing.Link.Text.EndsWith("#t=0:00", StringComparison.Ordinal))
                throw new InvalidOperationException("Zero timestamp cannot be shared.");
            await WaitForLikedLayoutAsync(() => !sharing.TimeMotion.IsRunning);
            var expandedWidth = sharing.TimeAction.Width;
            sharing.ToggleTime(); sharing.ApplyTime(null);
            if (sharing.TimeAction.Width != expandedWidth || sharing.Link.Text != track.PermalinkUrl)
                throw new InvalidOperationException("Reset snapped button width or retained the timestamp.");
            await WaitForLikedLayoutAsync(() => !sharing.TimeMotion.IsRunning);
            if (sharing.TimeAction.Width != 48 || sharing.TimePrefix.Opacity != 0)
                throw new InvalidOperationException("Reset failed to collapse the time button.");
            sharing.SelectTab(2);
            await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing && sharing.EmbedCopy.ActualHeight > 0);
            var iframe = XElement.Parse(sharing.EmbedCode.Text);
            var source = new Uri(iframe.Attribute("src")!.Value);
            var decoded = WebUtility.UrlDecode(source.Query);
            if (source.Host != "w.soundcloud.com" || !decoded.Contains(track.PermalinkUrl) ||
                !decoded.Contains("auto_play=false") || iframe.Attribute("height")!.Value != "166")
                throw new InvalidOperationException("Embed lost private access or produced an invalid/default-autoplay iframe.");
            sharing.CopyEmbed();
            if (clipboard.Text != sharing.EmbedCode.Text || !sharing.EmbedCopyGlyph.Confirmed)
                throw new InvalidOperationException("Embed did not copy its actual displayed HTML.");
            sharing.EmbedColor.Text = "\"bad";
            if (sharing.EmbedCopy.IsEnabled || sharing.EmbedCode.Text != "" || !sharing.Message.IsVisible)
                throw new InvalidOperationException("Invalid embed color remained copyable.");
            sharing.EmbedColor.Text = "#14ABCD"; sharing.SetEmbedLayout(true);
            if (!sharing.EmbedCode.Text.Contains("height=\"450\"") || !sharing.EmbedCode.Text.Contains("%2314abcd"))
                throw new InvalidOperationException("Embed layout/color selection did not change the generated iframe.");
            await Task.Delay(250, lifetime.Token); await WaitForLoginFrameAsync();
            CaptureUiPreview("share-embed");
            await VerifyShareWidgetAsync(track);
            var users = chats.Data.Conversations.ToArray();
            try
            {
                var recipient = new SoundCloudUser { Id = 77, Username = "Получатель", FullName = "Александр Соколов", AvatarUrl = "https://i1.sndcdn.com/share-avatar-fixture.jpg" };
                var avatarPixels = new byte[40 * 40 * 4];
                for (var y = 0; y < 40; y++) for (var x = 0; x < 40; x++)
                { var index = (y * 40 + x) * 4; avatarPixels[index] = 220; avatarPixels[index + 1] = (byte)(110 + y * 2); avatarPixels[index + 2] = (byte)(70 + x * 2); avatarPixels[index + 3] = 255; }
                artworkLoader.ArtworkRequests[recipient.AvatarUrl] = Task.FromResult<ImageSource?>(ImageSource.FromBgraPixels(40, 40, avatarPixels));
                chats.Data.Inbox.ReplaceDialogs([]); chats.Data.Inbox.AddMissing(new("fixture-share", recipient, null, true));
                chats.Data.Inbox.AddMissing(new("fixture-share-two", new() { Id = 78, Username = "тихий берег", FullName = "Ночной плейлист" }, null, true));
                chats.Data.Inbox.AddMissing(new("fixture-share-three", new() { Id = 79, Username = "Lena", FullName = "Елена" }, null, true));
                sharing.SelectTab(1); await sharing.SearchRecipientsAsync();
                if (sharing.RecipientChoices.Children.Count != 3) throw new InvalidOperationException("Recent share recipients were not shown.");
                await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing && sharing.RecipientChoices.ActualHeight > 100);
                var row = (Button)sharing.RecipientChoices.Children[0];
                var avatar = (Image)VisualTree.Find(row, element => element is Image { Width: 40 })!;
                var name = (TextBlock)VisualTree.Find(row, element => element is TextBlock { Text: "Получатель" })!;
                if (name.Bounds.X <= avatar.Bounds.Right || name.HorizontalAlignment != HorizontalAlignment.Left || avatar.Source == null)
                    throw new InvalidOperationException("Share recipients lost avatars or left-aligned names.");
                var captions = new List<string>();
                VisualTree.Visit(sharing.RecipientPicker, element => { if (element is TextBlock text) captions.Add(text.Text); });
                if (captions.Contains("Недавние диалоги") || captions.Contains("Результаты поиска")) throw new InvalidOperationException("Recipient list retained its redundant headings.");
                CaptureUiPreview("share-recipients");
                sharing.RecipientSearch.Text = "несуществующий получатель"; await sharing.SearchRecipientsAsync();
                await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing && sharing.RecipientEmpty.IsVisible);
                if (sharing.RecipientResults.IsVisible || !sharing.RecipientEmptyArt.IsVisible || sharing.RecipientEmptyArt.Source == null ||
                    sharing.RecipientEmptyTitle.Text != "А тут тупик" || sharing.RecipientEmptyText.Text != "Я искал вдоль и поперек, но никого не нашел...")
                    throw new InvalidOperationException("Empty recipient search lost the route illustration or its requested copy.");
                CaptureUiPreview("share-recipients-empty");
                sharing.RecipientSearch.Text = "?"; await sharing.SearchRecipientsAsync();
                if (!sharing.SearchGlass.ClearButton.IsVisible || sharing.SearchGlass.Glyph.Loading) throw new InvalidOperationException("Recipient search did not expose clear/settle its loading state.");
                await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing && sharing.SearchGlass.ClearButton.ActualWidth > 0);
                RouteWaveformClick(SettingsCenter(sharing.SearchGlass.ClearButton)); await sharing.SearchRecipientsAsync();
                await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing && sharing.RecipientSearch.Text.Length == 0 && !sharing.SearchGlass.ClearButton.IsVisible && sharing.RecipientChoices.Children.Count == 3);
                row = (Button)sharing.RecipientChoices.Children[0]; RouteWaveformClick(SettingsCenter(row));
                if (sharing.Recipient?.Id != 77 || sharing.RecipientDetails.Text != recipient.FullName) throw new InvalidOperationException("Recipient row click did not select its actual profile.");
                sharing.ComposeText.Text = "Послушай";
                await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing && sharing.Send.ActualHeight > 0);
                if (!sharing.Send.IsEnabled || sharing.RecipientPicker.IsVisible || !sharing.ComposeFields.IsVisible)
                    throw new InvalidOperationException("Selecting a recipient did not reveal a usable draft composer.");
                var draft = ShareContent.SharedMessageDraft("Старый черновик", sharing.ComposeText.Text, sharing.Link.Text);
                if (draft != "Старый черновик\nПослушай\n" + sharing.Link.Text || ShareContent.SharedMessageDraft(draft, "", "") != draft)
                    throw new InvalidOperationException("Preparing Share would replace an existing draft.");
                await Task.Delay(250, lifetime.Token); await WaitForLoginFrameAsync();
                CaptureUiPreview("share-message");
            }
            finally { artworkLoader.ArtworkRequests["https://i1.sndcdn.com/share-avatar-fixture.jpg"] = Task.FromResult<ImageSource?>(null); chats.Data.Inbox.ReplaceDialogs(users); }
            Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            sharing.SelectTab(0);
            var escape = new KeyEventArgs(Key.Escape, 0); sharing.Dialog.HandleKey(escape);
            await WaitForLikedLayoutAsync(() => !sharing.Dialog.IsVisible);
            if (!escape.Handled || Window.FocusManager.FocusedElement != trigger)
                throw new InvalidOperationException("Dismissing Share failed to restore focus.");
            sharing.Open(playlist);
            await WaitForLikedLayoutAsync(() => sharing.Dialog.IsOpen && !sharing.Dialog.Running);
            if (sharing.TrackStats.IsVisible || sharing.TimeAction.IsVisible || ((MaterialTrackButton)sharing.Copy).IsConnected || sharing.Link.Text.Contains("#t=") || sharing.Target?.Playlist?.Id != playlist.Playlist?.Id)
                throw new InvalidOperationException("Playlist sharing retained the previous track's time or target.");
            CaptureUiPreview("share-playlist");
            sharing.Close(); sharing.OpenTrack(track);
            await WaitForLikedLayoutAsync(() => sharing.Dialog.IsOpen && !sharing.Dialog.Running);
            if (sharing.Target?.Track?.Id != track.Id || !sharing.Content.IsHitTestVisible)
                throw new InvalidOperationException("Reopening Share during dismissal left the old close callback active.");
            sharing.OpenTrack(track with { Duration = 7200000 });
            await WaitForLikedLayoutAsync(() => sharing.Dialog.IsOpen && !sharing.Dialog.Running);
            sharing.ToggleTime();
            sharing.Hours.Text = "01"; sharing.Minutes.Text = "02"; sharing.Seconds.Text = "03"; sharing.CommitTime();
            await WaitForLikedLayoutAsync(() => !sharing.TimeMotion.IsRunning);
            if (!sharing.Link.Text.EndsWith("#t=1:02:03", StringComparison.Ordinal) || sharing.TimeLabel.Text != "1:02:03")
                throw new InvalidOperationException("Hour timestamp was not preserved in the link and time button.");
            sharing.ToggleTime();
            if (!sharing.Hours.IsVisible || !sharing.Hours.IsFocused || TooltipHints.TextFor(sharing.Hours) != null)
                throw new InvalidOperationException("Long track did not expose/focus hours without a tooltip.");
            sharing.Hours.Text = "999999";
            if (sharing.TimeApply.IsEnabled) throw new InvalidOperationException("Overflow timecode remained applicable.");
            sharing.Close(true);
            if (sharing.TimePopup!.IsOpen) throw new InvalidOperationException("Closing Share left its time popup open.");
            foreach (var (duration, hours, minutes) in new[] { (59999d, false, true), (60000d, false, true), (3599999d, false, true), (3600000d, true, true) })
            {
                sharing.OpenTrack(track with { Duration = duration, PlaybackCount = null });
                await WaitForLikedLayoutAsync(() => sharing.Dialog.IsOpen && !sharing.Dialog.Running);
                sharing.ToggleTime();
                await WaitForLikedLayoutAsync(() => sharing.TimePopup!.Reveal == 1);
                if (sharing.Hours.IsVisible != hours || sharing.Minutes.IsVisible != minutes ||
                    !(hours ? sharing.Hours : minutes ? sharing.Minutes : sharing.Seconds).IsFocused || sharing.TrackPlays.Text != "—")
                    throw new InvalidOperationException("Timecode unit visibility/focus or missing count failed at duration " + duration);
                if (duration < 60000)
                {
                    sharing.Hours.Text = "999999"; sharing.Minutes.Text = "00"; sharing.Seconds.Text = "59";
                    if (!sharing.TimeApply.IsEnabled) throw new InvalidOperationException("Hidden hours affected minute/second validation.");
                    CaptureUiPreview("share-time-seconds");
                    sharing.CommitTime();
                    if (!sharing.Link.Text.EndsWith("#t=0:59", StringComparison.Ordinal)) throw new InvalidOperationException("Sub-minute link was not formatted correctly.");
                }
                sharing.Close(true);
            }
            await VerifyShareMessageSendingAsync(track);
            await VerifyShareTabResetAsync(track);
            if (Environment.GetEnvironmentVariable("POOKIE_WIDGET_NATIVE") == "1") await VerifyShareWidgetNativeAsync(track);
            Console.WriteLine("SHARE_UI_OK: compact dialog chrome and equal plaque padding, five destination icons including Snapchat, icon copy/tooltip, duration-aware timecode units, animated red/shaking fields without tooltips/error text, plaque duration/plays, draft validation, popup focus/keyboard, animated time width/reset, private widget HTML/color/layout/copy, background message sending, Escape/focus return and reopen");
        }
        finally { sharing.Close(true); sharing.Clipboard = previous; }
    }

    private void RouteShareKey(Key key)
    {
        var args = new KeyEventArgs(key, 0);
        typeof(Window).GetMethod("RaisePreviewKeyDown", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(Window, [args]);
        if (!args.Handled) RouteSettingsKey(key);
    }

    private async Task VerifySharePageTransitionsAsync()
    {
        var samples = 0; var fading = 0; var y = sharing.FocusAnchor.Bounds.Y - sharing.Content.BodyBounds.Y;
        void Frame()
        {
            if (!sharing.Pages.Animating) return;
            samples++;
            if (sharing.Pages.ContentOverlaps || Math.Abs(sharing.FocusAnchor.Bounds.Y - sharing.Content.BodyBounds.Y - y) > .5)
                throw new InvalidOperationException("Share's shared header moved or its tab pages overlapped during transition.");
            var page = sharing.Pages.PageContent(sharing.Tab.Value).Parent as UIElement;
            if (page?.Opacity is > 0 and < 1) fading++;
        }
        Window.FrameRendered += Frame;
        try
        {
            foreach (var tab in new[] { 1, 2, 0 })
            {
                sharing.SelectTab(tab);
                await WaitForLikedLayoutAsync(() => !sharing.Pages.Animating && !sharing.Content.Resizing);
            }
            sharing.SelectTab(1); await Task.Delay(65, lifetime.Token);
            sharing.SelectTab(2); await Task.Delay(65, lifetime.Token);
            sharing.SelectTab(0);
            await WaitForLikedLayoutAsync(() => !sharing.Pages.Animating && !sharing.Content.Resizing);
            if (samples < 6 || fading < 3 || !sharing.LinksPanel.IsVisible || sharing.ComposePanel.IsVisible || sharing.EmbedPanel.IsVisible)
                throw new InvalidOperationException("Share skipped fade-through frames or settled on an outdated page after rapid retargeting.");
            Console.WriteLine("SHARE_PAGE_TRANSITIONS_OK: same fade-through slide as playlists, stationary shared header, separate content, fixed page viewports and rapid retargeting");
        }
        finally { Window.FrameRendered -= Frame; }
    }

    private async Task VerifyShareTabResetAsync(SoundCloudTrack track)
    {
        MoveActionPointer(new(2, 2));
        foreach (var last in new[] { 2, 1, 2 })
        {
            sharing.OpenTrack(track); sharing.SelectTab(last);
            await WaitForLikedLayoutAsync(() => !sharing.Dialog.Running && !sharing.Content.Resizing);
            sharing.Close(); await WaitForLikedLayoutAsync(() => !sharing.Dialog.IsVisible);
            sharing.OpenTrack(track);
            Check();
            await WaitForLikedLayoutAsync(() => !sharing.Dialog.Running); Check();
            CaptureUiPreview("share-tabs-reopened-" + last);
            sharing.Close(true);
        }
        Console.WriteLine("SHARE_TAB_RESET_OK: Link alone is selected immediately and after opening, following Widget/Message/Widget dismissal cycles");
        void Check()
        {
            if (sharing.Tab.Value != 0 || !sharing.LinksPanel.IsVisible || sharing.EmbedPanel.IsVisible || sharing.ComposePanel.IsVisible)
                throw new InvalidOperationException("Reopening Share did not reset its content to Link.");
            for (var index = 0; index < sharing.Tabs.Length; index++)
            {
                var line = (Border)VisualTree.Find(sharing.Tabs[index], element => element is Border { Height: 2 })!;
                if (line.Opacity != (index == 0 ? 1 : 0)) throw new InvalidOperationException("Reopened Share retained an animated underline on tab " + index);
            }
        }
    }

    private async Task VerifyPopupGlassSourceAsync(ChatPopupLayer popup)
    {
        var root = (Panel)Window.Content!;
        Element branch = popup;
        while (branch.Parent != root) branch = branch.Parent!;
        var fixture = new PopupGlassFixture { IsHitTestVisible = false };
        var area = popup.SurfaceBounds;
        var point = new Point(area.X + 30, area.Y + 28);
        fixture.Split = point.X;
        root.Insert(root.Children.ToList().IndexOf(branch), fixture.Row(0));
        async Task SetColors(Color left, Color right)
        {
            var card = (GlassCard)VisualTree.Find(popup, element => element is GlassCard)!;
            var painted = card.PopupBackdropPaintVersion;
            fixture.LeftColor = left; fixture.RightColor = right; fixture.InvalidateVisual();
            // Assert the real window's retained drawing before any offscreen
            // Render() below can hide a stale retained drawing. The new color
            // must already be in the same window frame as the new glass.
            await WaitForLoginFrameAsync();
            if (card.PopupBackdropPaintVersion <= painted)
                throw new InvalidOperationException("The popup did not sample the changed background on its next frame.");
        }
        Color Read(Point location)
        {
            using var scope = Window.GraphicsFactory.AcquireBackgroundRenderScope();
            using var surface = CreateGlassProbeSurface();
            using var context = Window.GraphicsFactory.CreateContext(surface);
            context.BeginFrame(surface); context.Clear(Color.Transparent); context.Translate(2 - location.X, 2 - location.Y);
            popup.Render(context); context.EndFrame();
            var cpu = (ICpuPixelSurface)surface; var pixels = cpu.GetReadOnlyPixelSpan(); var index = 2 * cpu.StrideBytes + 8;
            return Color.FromRgb(pixels[index + 2], pixels[index + 1], pixels[index]);
        }
        try
        {
            var red = Color.FromRgb(240, 30, 30); var blue = Color.FromRgb(30, 30, 240);
            await SetColors(red, red); var first = Read(point);
            await SetColors(blue, blue); var second = Read(point);
            if (first.R < first.B + 30 || second.B < second.R + 30)
                throw new InvalidOperationException($"Popup glass did not follow its actual background or sampled itself: red={first}, blue={second}.");
            await SetColors(red, blue);
            var left = Read(new(point.X - 3, point.Y)); var right = Read(new(point.X + 3, point.Y));
            if (Math.Min(left.R, left.B) < 30 || Math.Min(right.R, right.B) < 30 || Math.Abs(left.R - right.R) > 30)
                throw new InvalidOperationException($"Popup glass retained a sharp background edge instead of blurring: left={left}, right={right}.");
            for (var step = 0; step < 6; step++)
            {
                var showRed = step % 2 == 0;
                fixture.Split = point.X + (showRed ? 24 : -24);
                await SetColors(red, blue);
                var pixel = Read(point);
                if (showRed ? pixel.R < pixel.B + 30 : pixel.B < pixel.R + 30)
                    throw new InvalidOperationException($"Moving backdrop was a frame behind the popup at step {step}: {pixel}.");
            }
            Console.WriteLine("LIVE_POPUP_BACKDROP_OK: six consecutive positions sampled in the same frame");
        }
        finally
        {
            root.Remove(fixture); fixture.Dispose();
            for (var frame = 0; frame < 4; frame++) await WaitForLoginFrameAsync();
        }
    }

    private sealed class PopupGlassFixture : Control
    {
        internal double Split;
        internal Color LeftColor, RightColor;
        protected override void OnRender(IGraphicsContext context)
        {
            context.FillRectangle(Bounds, LeftColor);
            context.FillRectangle(new Rect(Split, Bounds.Y, Math.Max(0, Bounds.Right - Split), Bounds.Height), RightColor);
        }
    }

    private void VerifyShareChrome()
    {
        var cover = sharing.Cover.TranslateRect(new(0, 0, sharing.Cover.ActualWidth, sharing.Cover.ActualHeight), Window);
        var plaque = sharing.Preview.TranslateRect(new(0, 0, sharing.Preview.ActualWidth, sharing.Preview.ActualHeight), Window);
        if (Math.Abs(cover.X - plaque.X - 16) > .1 || Math.Abs(cover.Y - plaque.Y - 16) > .1 || Math.Abs(plaque.Bottom - cover.Bottom - 16) > .1)
            throw new InvalidOperationException($"Unequal share plaque insets: cover={cover}, plaque={plaque}.");
        var controls = 0; VisualTree.Visit(sharing.Preview, element => { if (element is Button || element is TrackWaveform) controls++; });
        if (controls != 0 || sharing.Dialog.Children.OfType<MaterialTrackButton>().Count() != 1)
            throw new InvalidOperationException("Share plaque gained player controls or lost the external close button.");
        var headings = new List<string>();
        VisualTree.Visit(sharing.Form, element => { if (element is TextBlock text) headings.Add(text.Text); });
        if (!headings.Contains("Виджет") || headings.Contains("Встроить"))
            throw new InvalidOperationException("Share did not rename its embed tab to Widget.");
        if (headings.Contains("Поделиться") || headings.Contains("Ссылка на трек") || sharing.Copy.Content is not CopyFeedbackGlyph ||
            sharing.LinkGlass.Background.A == 255 || sharing.LinkGlass.CornerRadius != 24 || sharing.Link.Parent != sharing.TimeAction.Parent ||
            ((MaterialTrackButton)sharing.Copy).IsConnected || ((MaterialTrackButton)sharing.TimeAction).IsConnected)
            throw new InvalidOperationException("Share lost its glass URL/timecode group or separate circular copy button.");
        if (Math.Abs(sharing.Destinations[0].Bounds.X - sharing.LinkGlass.Bounds.X) > .1 ||
            Math.Abs(sharing.Destinations[^1].Bounds.Right - sharing.Copy.Bounds.Right) > .1)
            throw new InvalidOperationException("Outer social buttons are not aligned with the URL and copy row.");
        var step = SettingsCenter(sharing.Destinations[1]).X - SettingsCenter(sharing.Destinations[0]).X;
        // Natural caption widths can snap adjacent button centres to either
        // side of a physical pixel at fractional layout coordinates.
        var spacingTolerance = 1 / Window.DpiScale + .01;
        for (var index = 2; index < sharing.Destinations.Count; index++)
            if (Math.Abs(SettingsCenter(sharing.Destinations[index]).X - SettingsCenter(sharing.Destinations[index - 1]).X - step) > spacingTolerance)
                throw new InvalidOperationException("Social button spacing is uneven: " + string.Join(", ", sharing.Destinations.Select(button => SettingsCenter(button).X)));
        if (sharing.Destinations[2].Background != Color.Black)
            throw new InvalidOperationException("X lost its black background.");
        if (sharing.TrackDuration.Text != "3:00" || sharing.TrackPlays.Text != $"{65.4:0.#}K" ||
            Math.Abs(sharing.TrackDuration.Bounds.Right - plaque.Right + 16) > .1 ||
            sharing.TrackPlays.Parent is not StackPanel line || line.Children[0] is not Image { Source: not null, ActualWidth: > 0 } glyph ||
            glyph.Bounds.Right >= sharing.TrackPlays.Bounds.X || sharing.TrackPlays.Bounds.Y <= sharing.TrackDuration.Bounds.Y)
            throw new InvalidOperationException("Share plaque lost right-aligned duration/play count or their order.");
        foreach (var name in new[] { "SimpleIcons.social-telegram", "SimpleIcons.social-vk", "SimpleIcons.social-x", "snapchat", "envelope" })
            if (Icons.Source(name).IntrinsicSize.Width <= 0) throw new InvalidOperationException("Share logo failed to load: " + name);
    }

    private async Task VerifyShareCopyFeedbackAsync(ShareClipboard clipboard)
    {
        var bounds = sharing.Copy.Bounds;
        await Task.Delay(1000, lifetime.Token);
        if (!sharing.CopyIcon.Confirmed || sharing.CopyIcon.Animating || sharing.CopyIcon.Progress != 1)
            throw new InvalidOperationException("Copy confirmation did not settle or returned too early.");
        sharing.CopyLink();
        await Task.Delay(1100, lifetime.Token);
        if (!sharing.CopyIcon.Confirmed || TooltipHints.TextFor(sharing.Copy) != "Скопировано")
            throw new InvalidOperationException("Repeated copying did not restart the confirmation delay.");
        await WaitForLikedLayoutAsync(() => !sharing.CopyIcon.Confirmed && sharing.CopyIcon.Progress is > 0 and < 1);
        CaptureUiPreview("share-copy-return");
        await WaitForLikedLayoutAsync(() => !sharing.CopyIcon.Animating && sharing.CopyIcon.Progress == 0);
        if (sharing.Copy.Bounds != bounds || TooltipHints.TextFor(sharing.Copy) != "Скопировать ссылку")
            throw new InvalidOperationException("Copy reversal moved the button or retained its success hint.");
        sharing.CopyLink();
        await WaitForLikedLayoutAsync(() => sharing.CopyIcon.Progress is > 0 and < 1);
        CaptureUiPreview("share-copy-confirm");
        sharing.RefreshLink();
        await WaitForLikedLayoutAsync(() => !sharing.CopyIcon.Animating && sharing.CopyIcon.Progress == 0);
        clipboard.AcceptWrites = false;
        sharing.CopyLink();
        if (sharing.CopyIcon.Confirmed || TooltipHints.TextFor(sharing.Copy) != "Не удалось скопировать. Повторить")
            throw new InvalidOperationException("Failed copying showed a success check.");
        clipboard.AcceptWrites = true;
        sharing.RefreshLink();
        Console.WriteLine("SHARE_COPY_FEEDBACK_OK: animated confirmation and return after two seconds, repeat restarts the delay, stable geometry, link reset and failed-write feedback");
    }

    private sealed class ShareClipboard : IClipboardService
    {
        internal string Text = "";
        internal bool AcceptWrites = true;
        public bool TrySetText(string text) { if (!AcceptWrites) return false; Text = text; return true; }
        public bool TryGetText(out string text) { text = Text; return true; }
    }
}
