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
        var previous = _dialogsView.ShareDialog.Clipboard;
        var clipboard = new ShareClipboard(); _dialogsView.ShareDialog.Clipboard = clipboard;
        try
        {
            MoveActionPointer(new(2, 2)); _collection.CollectionFilter.Focus();
            var trigger = Window.FocusManager.FocusedElement;
            track = track with { PermalinkUrl = "https://soundcloud.com/fixture/shared-track/s-secret?secret_token=s-private", Duration = 180000, PlaybackCount = 65400 };
            _dialogsView.ShareDialog.OpenTrack(track);
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.Dialog.IsOpen && !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.Preview.Opacity == 1 && _dialogsView.ShareDialog.Copy.ActualWidth > 0);
            if (_dialogsView.ShareDialog.Link.Focusable || !_dialogsView.ShareDialog.FocusAnchor.IsFocused || !_dialogsView.ShareDialog.TimeAction.IsVisible || _dialogsView.ShareDialog.Link.Text != track.PermalinkUrl)
                throw new InvalidOperationException("Share panel lost its target, private link, initial focus or read-only URL.");
            VerifyShareChrome();
            await VerifyTabHoverFadeAsync(_dialogsView.ShareDialog.Tabs[1]);
            await VerifySharePageTransitionsAsync();
            if (_dialogsView.ShareDialog.StartSeconds != null || _dialogsView.ShareDialog.TimeAction.Width != 48 || _dialogsView.ShareDialog.Tab.Value != 0 || _dialogsView.ShareDialog.Destinations.Count != 5)
                throw new InvalidOperationException("Share retained playback position, another tab or missing destinations.");
            if (_dialogsView.ShareDialog.Destinations.Any(button => TooltipHints.TextFor(button) != null || button.ToolTip != null))
                throw new InvalidOperationException("Share destinations retained redundant tooltips above their visible captions.");
            RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.TimeAction));
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.TimePopup?.Reveal == 1 && _dialogsView.ShareDialog.Minutes.IsFocused);
            await WaitForLoginFrameAsync();
            if (!_dialogsView.ShareDialog.Minutes.IsFocused || _dialogsView.ShareDialog.Minutes.SelectionLength != _dialogsView.ShareDialog.Minutes.Text.Length)
                throw new InvalidOperationException("Time popup lost initial focus or select-all.");
            var popupLayer = (ChatPopupLayer)VisualTree.Find(_dialogsView.ShareDialog.TimePopup!, element => element is ChatPopupLayer)!;
            await WaitForLikedLayoutAsync(() => popupLayer.HasGlassBackdrop);
            var popupCard = (GlassCard)VisualTree.Find(_dialogsView.ShareDialog.TimePopup!, element => element is GlassCard)!;
            RouteWaveformClick(new(popupCard.Bounds.X + 12, popupCard.Bounds.Y + 12));
            await WaitForLoginFrameAsync();
            if (!_dialogsView.ShareDialog.TimePopup!.IsOpen || !_dialogsView.ShareDialog.Dialog.IsOpen || _dialogsView.ShareDialog.Minutes.IsFocusWithin || _dialogsView.ShareDialog.Seconds.IsFocusWithin || !popupCard.IsFocused ||
                new[] { _dialogsView.ShareDialog.Hours, _dialogsView.ShareDialog.Minutes, _dialogsView.ShareDialog.Seconds }.Any(field => field.SelectionLength != 0))
                throw new InvalidOperationException("Blank popup click closed it or retained an input caret/selection.");
            RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.Minutes));
            if (!_dialogsView.ShareDialog.Minutes.IsFocused) throw new InvalidOperationException("Time input did not resume after a blank click.");
            await VerifyPopupGlassSourceAsync(popupLayer);
            CaptureUiPreview("share-time-popup");
            RouteShareKey(Key.Tab);
            if (!_dialogsView.ShareDialog.Seconds.IsFocused) throw new InvalidOperationException("Time popup Tab escaped the editor.");
            _dialogsView.ShareDialog.Minutes.Text = "01"; _dialogsView.ShareDialog.Seconds.Text = "23";
            if (_dialogsView.ShareDialog.Link.Text != track.PermalinkUrl) throw new InvalidOperationException("Time draft changed the link before applying.");
            RouteShareKey(Key.Enter);
            if (_dialogsView.ShareDialog.TimePopup!.IsOpen || _dialogsView.ShareDialog.TimeAction.Width != 48)
                throw new InvalidOperationException("Applying time did not close the popup or snapped the width.");
            await Task.Delay(60, _runtime.Lifetime.Token); await WaitForLoginFrameAsync();
            if (_dialogsView.ShareDialog.TimeAction.Width <= 48 || _dialogsView.ShareDialog.TimePrefix.Opacity <= 0)
                throw new InvalidOperationException("Selected time failed to animate into the icon button.");
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.TimeMotion.IsRunning);
            if (_dialogsView.ShareDialog.TimeLabel.Text != "1:23" || _dialogsView.ShareDialog.TimePrefix.Opacity != 1 || _dialogsView.ShareDialog.TimeLabel.Bounds.X >= _dialogsView.ShareDialog.TimeAction.Bounds.Right - 20)
                throw new InvalidOperationException("Time label did not settle left of the icon.");
            if (!_dialogsView.ShareDialog.Link.Text.EndsWith("#t=1:23", StringComparison.Ordinal) || !_dialogsView.ShareDialog.Link.Text.Contains("secret_token=s-private"))
                throw new InvalidOperationException("Timed sharing removed the private access token or failed to add the timestamp.");
            RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.Copy));
            if (clipboard.Text != _dialogsView.ShareDialog.Link.Text || TooltipHints.TextFor(_dialogsView.ShareDialog.Copy) != "Скопировано" ||
                !_dialogsView.ShareDialog.CopyIcon.Confirmed || !_dialogsView.ShareDialog.CopyIcon.Animating)
                throw new InvalidOperationException("Share copy button did not write the displayed link.");
            await Task.Delay(250, _runtime.Lifetime.Token); await WaitForLoginFrameAsync();
            CaptureUiPreview("share-track");
            await VerifyShareCopyFeedbackAsync(clipboard);
            _dialogsView.ShareDialog.ToggleTime();
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.TimePopup!.Reveal == 1 && _dialogsView.ShareDialog.Minutes.IsFocused);
            var appliedLink = _dialogsView.ShareDialog.Link.Text;
            if (_dialogsView.ShareDialog.Hours.IsVisible || !_dialogsView.ShareDialog.Minutes.IsVisible || TooltipHints.TextFor(_dialogsView.ShareDialog.Minutes) != null || TooltipHints.TextFor(_dialogsView.ShareDialog.Seconds) != null)
                throw new InvalidOperationException("Sub-hour timecode retained hours or redundant field tooltips.");
            var restingBackground = _dialogsView.ShareDialog.Minutes.Background;
            _dialogsView.ShareDialog.Seconds.Text = "99";
            if (!_dialogsView.ShareDialog.TimeFields.Invalid || !_dialogsView.ShareDialog.TimeFields.Animating || _dialogsView.ShareDialog.Minutes.Background != restingBackground)
                throw new InvalidOperationException("Invalid timecode did not start smooth field feedback.");
            await Task.Delay(65, _runtime.Lifetime.Token); await WaitForLoginFrameAsync();
            if (_dialogsView.ShareDialog.Minutes.Background == restingBackground || _dialogsView.ShareDialog.TimeFields.Offset == 0)
                throw new InvalidOperationException("Invalid timecode did not animate red and shake.");
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.TimeFields.Animating);
            if (_dialogsView.ShareDialog.Minutes.Background != ShareTimeFields.ErrorSurface || _dialogsView.ShareDialog.Minutes.Foreground != ShareTimeFields.ErrorText)
                throw new InvalidOperationException("Invalid timecode did not settle on red inputs and digits.");
            CaptureUiPreview("share-time-error");
            _dialogsView.ShareDialog.Seconds.Text = "23";
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.TimeFields.Animating);
            if (_dialogsView.ShareDialog.TimeFields.Invalid || _dialogsView.ShareDialog.Minutes.Background != TrackButtons.TonalSurface || _dialogsView.ShareDialog.Minutes.Foreground != TrackButtons.OnSurface)
                throw new InvalidOperationException("Correcting timecode did not restore normal field colors.");
            foreach (var (hours, minutes, seconds) in new[] { ("00", "00", "99"), ("00", "60", "00"), ("00", "03", "01"), ("00", "-1", "00"), ("00", "aa", "00"), ("00", "", "00") })
            {
                _dialogsView.ShareDialog.Hours.Text = hours; _dialogsView.ShareDialog.Minutes.Text = minutes; _dialogsView.ShareDialog.Seconds.Text = seconds;
                if (_dialogsView.ShareDialog.TimeApply.IsEnabled || !_dialogsView.ShareDialog.Copy.IsEnabled || _dialogsView.ShareDialog.Link.Text != appliedLink)
                    throw new InvalidOperationException("Invalid time draft changed the applied link or enabled confirmation.");
            }
            RouteShareKey(Key.Escape);
            if (_dialogsView.ShareDialog.TimePopup!.IsOpen || !_dialogsView.ShareDialog.Dialog.IsOpen || _dialogsView.ShareDialog.Link.Text != appliedLink)
                throw new InvalidOperationException("Escape did not cancel only the time draft.");
            _dialogsView.ShareDialog.ToggleTime();
            if (_dialogsView.ShareDialog.Minutes.Text != "01" || _dialogsView.ShareDialog.Seconds.Text != "23")
                throw new InvalidOperationException("Cancelled draft replaced the committed time.");
            _dialogsView.ShareDialog.Hours.Text = "00"; _dialogsView.ShareDialog.Minutes.Text = "00"; _dialogsView.ShareDialog.Seconds.Text = "00"; _dialogsView.ShareDialog.CommitTime();
            if (!_dialogsView.ShareDialog.Copy.IsEnabled || !_dialogsView.ShareDialog.Link.Text.EndsWith("#t=0:00", StringComparison.Ordinal))
                throw new InvalidOperationException("Zero timestamp cannot be shared.");
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.TimeMotion.IsRunning);
            var expandedWidth = _dialogsView.ShareDialog.TimeAction.Width;
            _dialogsView.ShareDialog.ToggleTime(); _dialogsView.ShareDialog.ApplyTime(null);
            if (_dialogsView.ShareDialog.TimeAction.Width != expandedWidth || _dialogsView.ShareDialog.Link.Text != track.PermalinkUrl)
                throw new InvalidOperationException("Reset snapped button width or retained the timestamp.");
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.TimeMotion.IsRunning);
            if (_dialogsView.ShareDialog.TimeAction.Width != 48 || _dialogsView.ShareDialog.TimePrefix.Opacity != 0)
                throw new InvalidOperationException("Reset failed to collapse the time button.");
            _dialogsView.ShareDialog.SelectTab(2);
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.EmbedCopy.ActualHeight > 0);
            var iframe = XElement.Parse(_dialogsView.ShareDialog.EmbedCode.Text);
            var source = new Uri(iframe.Attribute("src")!.Value);
            var decoded = WebUtility.UrlDecode(source.Query);
            if (source.Host != "w.soundcloud.com" || !decoded.Contains(track.PermalinkUrl) ||
                !decoded.Contains("auto_play=false") || iframe.Attribute("height")!.Value != "166")
                throw new InvalidOperationException("Embed lost private access or produced an invalid/default-autoplay iframe.");
            _dialogsView.ShareDialog.CopyEmbed();
            if (clipboard.Text != _dialogsView.ShareDialog.EmbedCode.Text || !_dialogsView.ShareDialog.EmbedCopyGlyph.Confirmed)
                throw new InvalidOperationException("Embed did not copy its actual displayed HTML.");
            _dialogsView.ShareDialog.EmbedColor.Text = "\"bad";
            if (_dialogsView.ShareDialog.EmbedCopy.IsEnabled || _dialogsView.ShareDialog.EmbedCode.Text != "" || !_dialogsView.ShareDialog.Message.IsVisible)
                throw new InvalidOperationException("Invalid embed color remained copyable.");
            _dialogsView.ShareDialog.EmbedColor.Text = "#14ABCD"; _dialogsView.ShareDialog.SetEmbedLayout(true);
            if (!_dialogsView.ShareDialog.EmbedCode.Text.Contains("height=\"450\"") || !_dialogsView.ShareDialog.EmbedCode.Text.Contains("%2314abcd"))
                throw new InvalidOperationException("Embed layout/color selection did not change the generated iframe.");
            await Task.Delay(250, _runtime.Lifetime.Token); await WaitForLoginFrameAsync();
            CaptureUiPreview("share-embed");
            await VerifyShareWidgetAsync(track);
            var users = _chat.Page.Data.Conversations.ToArray();
            try
            {
                var recipient = new SoundCloudUser { Id = 77, Username = "Получатель", FullName = "Александр Соколов", AvatarUrl = "https://i1.sndcdn.com/share-avatar-fixture.jpg" };
                var avatarPixels = new byte[40 * 40 * 4];
                for (var y = 0; y < 40; y++) for (var x = 0; x < 40; x++)
                { var index = (y * 40 + x) * 4; avatarPixels[index] = 220; avatarPixels[index + 1] = (byte)(110 + y * 2); avatarPixels[index + 2] = (byte)(70 + x * 2); avatarPixels[index + 3] = 255; }
                _artwork.Loader.ArtworkRequests[recipient.AvatarUrl] = Task.FromResult<ImageSource?>(ImageSource.FromBgraPixels(40, 40, avatarPixels));
                _chat.Page.Data.Inbox.ReplaceDialogs([]); _chat.Page.Data.Inbox.AddMissing(new("fixture-share", recipient, null, true));
                _chat.Page.Data.Inbox.AddMissing(new("fixture-share-two", new() { Id = 78, Username = "тихий берег", FullName = "Ночной плейлист" }, null, true));
                _chat.Page.Data.Inbox.AddMissing(new("fixture-share-three", new() { Id = 79, Username = "Lena", FullName = "Елена" }, null, true));
                _dialogsView.ShareDialog.SelectTab(1); await _dialogsView.ShareDialog.SearchRecipientsAsync();
                if (_dialogsView.ShareDialog.RecipientChoices.Children.Count != 3) throw new InvalidOperationException("Recent share recipients were not shown.");
                await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.RecipientChoices.ActualHeight > 100);
                var row = (Button)_dialogsView.ShareDialog.RecipientChoices.Children[0];
                var avatar = (Image)VisualTree.Find(row, element => element is Image { Width: 40 })!;
                var name = (TextBlock)VisualTree.Find(row, element => element is TextBlock { Text: "Получатель" })!;
                if (name.Bounds.X <= avatar.Bounds.Right || name.HorizontalAlignment != HorizontalAlignment.Left || avatar.Source == null)
                    throw new InvalidOperationException("Share recipients lost avatars or left-aligned names.");
                var captions = new List<string>();
                VisualTree.Visit(_dialogsView.ShareDialog.RecipientPicker, element => { if (element is TextBlock text) captions.Add(text.Text); });
                if (captions.Contains("Недавние диалоги") || captions.Contains("Результаты поиска")) throw new InvalidOperationException("Recipient list retained its redundant headings.");
                CaptureUiPreview("share-recipients");
                _dialogsView.ShareDialog.RecipientSearch.Text = "несуществующий получатель"; await _dialogsView.ShareDialog.SearchRecipientsAsync();
                await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.RecipientEmpty.IsVisible);
                if (_dialogsView.ShareDialog.RecipientResults.IsVisible || !_dialogsView.ShareDialog.RecipientEmptyArt.IsVisible || _dialogsView.ShareDialog.RecipientEmptyArt.Source == null ||
                    _dialogsView.ShareDialog.RecipientEmptyTitle.Text != "А тут тупик" || _dialogsView.ShareDialog.RecipientEmptyText.Text != "Я искал вдоль и поперек, но никого не нашел...")
                    throw new InvalidOperationException("Empty recipient search lost the route illustration or its requested copy.");
                CaptureUiPreview("share-recipients-empty");
                _dialogsView.ShareDialog.RecipientSearch.Text = "?"; await _dialogsView.ShareDialog.SearchRecipientsAsync();
                if (!_dialogsView.ShareDialog.SearchGlass.ClearButton.IsVisible || _dialogsView.ShareDialog.SearchGlass.Glyph.Loading) throw new InvalidOperationException("Recipient search did not expose clear/settle its loading state.");
                await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.SearchGlass.ClearButton.ActualWidth > 0);
                RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.SearchGlass.ClearButton)); await _dialogsView.ShareDialog.SearchRecipientsAsync();
                await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.RecipientSearch.Text.Length == 0 && !_dialogsView.ShareDialog.SearchGlass.ClearButton.IsVisible && _dialogsView.ShareDialog.RecipientChoices.Children.Count == 3);
                row = (Button)_dialogsView.ShareDialog.RecipientChoices.Children[0]; RouteWaveformClick(SettingsCenter(row));
                if (_dialogsView.ShareDialog.Recipient?.Id != 77 || _dialogsView.ShareDialog.RecipientDetails.Text != recipient.FullName) throw new InvalidOperationException("Recipient row click did not select its actual profile.");
                _dialogsView.ShareDialog.ComposeText.Text = "Послушай";
                await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.Send.ActualHeight > 0);
                if (!_dialogsView.ShareDialog.Send.IsEnabled || _dialogsView.ShareDialog.RecipientPicker.IsVisible || !_dialogsView.ShareDialog.ComposeFields.IsVisible)
                    throw new InvalidOperationException("Selecting a recipient did not reveal a usable draft composer.");
                var draft = ShareContent.SharedMessageDraft("Старый черновик", _dialogsView.ShareDialog.ComposeText.Text, _dialogsView.ShareDialog.Link.Text);
                if (draft != "Старый черновик\nПослушай\n" + _dialogsView.ShareDialog.Link.Text || ShareContent.SharedMessageDraft(draft, "", "") != draft)
                    throw new InvalidOperationException("Preparing Share would replace an existing draft.");
                await Task.Delay(250, _runtime.Lifetime.Token); await WaitForLoginFrameAsync();
                CaptureUiPreview("share-message");
            }
            finally { _artwork.Loader.ArtworkRequests["https://i1.sndcdn.com/share-avatar-fixture.jpg"] = Task.FromResult<ImageSource?>(null); _chat.Page.Data.Inbox.ReplaceDialogs(users); }
            Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            _dialogsView.ShareDialog.SelectTab(0);
            var escape = new KeyEventArgs(Key.Escape, 0); _dialogsView.ShareDialog.Dialog.HandleKey(escape);
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.IsVisible);
            if (!escape.Handled || Window.FocusManager.FocusedElement != trigger)
                throw new InvalidOperationException("Dismissing Share failed to restore focus.");
            _dialogsView.ShareDialog.Open(playlist);
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.Dialog.IsOpen && !_dialogsView.ShareDialog.Dialog.Running);
            if (_dialogsView.ShareDialog.TrackStats.IsVisible || _dialogsView.ShareDialog.TimeAction.IsVisible || ((MaterialTrackButton)_dialogsView.ShareDialog.Copy).IsConnected || _dialogsView.ShareDialog.Link.Text.Contains("#t=") || _dialogsView.ShareDialog.Target?.Playlist?.Id != playlist.Playlist?.Id)
                throw new InvalidOperationException("Playlist sharing retained the previous track's time or target.");
            CaptureUiPreview("share-playlist");
            _dialogsView.ShareDialog.Close(); _dialogsView.ShareDialog.OpenTrack(track);
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.Dialog.IsOpen && !_dialogsView.ShareDialog.Dialog.Running);
            if (_dialogsView.ShareDialog.Target?.Track?.Id != track.Id || !_dialogsView.ShareDialog.Content.IsHitTestVisible)
                throw new InvalidOperationException("Reopening Share during dismissal left the old close callback active.");
            _dialogsView.ShareDialog.OpenTrack(track with { Duration = 7200000 });
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.Dialog.IsOpen && !_dialogsView.ShareDialog.Dialog.Running);
            _dialogsView.ShareDialog.ToggleTime();
            _dialogsView.ShareDialog.Hours.Text = "01"; _dialogsView.ShareDialog.Minutes.Text = "02"; _dialogsView.ShareDialog.Seconds.Text = "03"; _dialogsView.ShareDialog.CommitTime();
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.TimeMotion.IsRunning);
            if (!_dialogsView.ShareDialog.Link.Text.EndsWith("#t=1:02:03", StringComparison.Ordinal) || _dialogsView.ShareDialog.TimeLabel.Text != "1:02:03")
                throw new InvalidOperationException("Hour timestamp was not preserved in the link and time button.");
            _dialogsView.ShareDialog.ToggleTime();
            if (!_dialogsView.ShareDialog.Hours.IsVisible || !_dialogsView.ShareDialog.Hours.IsFocused || TooltipHints.TextFor(_dialogsView.ShareDialog.Hours) != null)
                throw new InvalidOperationException("Long track did not expose/focus hours without a tooltip.");
            _dialogsView.ShareDialog.Hours.Text = "999999";
            if (_dialogsView.ShareDialog.TimeApply.IsEnabled) throw new InvalidOperationException("Overflow timecode remained applicable.");
            _dialogsView.ShareDialog.Close(true);
            if (_dialogsView.ShareDialog.TimePopup!.IsOpen) throw new InvalidOperationException("Closing Share left its time popup open.");
            foreach (var (duration, hours, minutes) in new[] { (59999d, false, true), (60000d, false, true), (3599999d, false, true), (3600000d, true, true) })
            {
                _dialogsView.ShareDialog.OpenTrack(track with { Duration = duration, PlaybackCount = null });
                await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.Dialog.IsOpen && !_dialogsView.ShareDialog.Dialog.Running);
                _dialogsView.ShareDialog.ToggleTime();
                await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.TimePopup!.Reveal == 1);
                if (_dialogsView.ShareDialog.Hours.IsVisible != hours || _dialogsView.ShareDialog.Minutes.IsVisible != minutes ||
                    !(hours ? _dialogsView.ShareDialog.Hours : minutes ? _dialogsView.ShareDialog.Minutes : _dialogsView.ShareDialog.Seconds).IsFocused || _dialogsView.ShareDialog.TrackPlays.Text != "—")
                    throw new InvalidOperationException("Timecode unit visibility/focus or missing count failed at duration " + duration);
                if (duration < 60000)
                {
                    _dialogsView.ShareDialog.Hours.Text = "999999"; _dialogsView.ShareDialog.Minutes.Text = "00"; _dialogsView.ShareDialog.Seconds.Text = "59";
                    if (!_dialogsView.ShareDialog.TimeApply.IsEnabled) throw new InvalidOperationException("Hidden hours affected minute/second validation.");
                    CaptureUiPreview("share-time-seconds");
                    _dialogsView.ShareDialog.CommitTime();
                    if (!_dialogsView.ShareDialog.Link.Text.EndsWith("#t=0:59", StringComparison.Ordinal)) throw new InvalidOperationException("Sub-minute link was not formatted correctly.");
                }
                _dialogsView.ShareDialog.Close(true);
            }
            await VerifyShareMessageSendingAsync(track);
            await VerifyShareTabResetAsync(track);
            if (Environment.GetEnvironmentVariable("POOKIE_WIDGET_NATIVE") == "1") await VerifyShareWidgetNativeAsync(track);
            Console.WriteLine("SHARE_UI_OK: compact dialog chrome and equal plaque padding, five destination icons including Snapchat, icon copy/tooltip, duration-aware timecode units, animated red/shaking fields without tooltips/error text, plaque duration/plays, draft validation, popup focus/keyboard, animated time width/reset, private widget HTML/color/layout/copy, background message sending, Escape/focus return and reopen");
        }
        finally { _dialogsView.ShareDialog.Close(true); _dialogsView.ShareDialog.Clipboard = previous; }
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
        var samples = 0; var fading = 0; var y = _dialogsView.ShareDialog.FocusAnchor.Bounds.Y - _dialogsView.ShareDialog.Content.BodyBounds.Y;
        void Frame()
        {
            if (!_dialogsView.ShareDialog.Pages.Animating) return;
            samples++;
            if (_dialogsView.ShareDialog.Pages.ContentOverlaps || Math.Abs(_dialogsView.ShareDialog.FocusAnchor.Bounds.Y - _dialogsView.ShareDialog.Content.BodyBounds.Y - y) > .5)
                throw new InvalidOperationException("Share's shared header moved or its tab pages overlapped during transition.");
            var page = _dialogsView.ShareDialog.Pages.PageContent(_dialogsView.ShareDialog.Tab.Value).Parent as UIElement;
            if (page?.Opacity is > 0 and < 1) fading++;
        }
        Window.FrameRendered += Frame;
        try
        {
            foreach (var tab in new[] { 1, 2, 0 })
            {
                _dialogsView.ShareDialog.SelectTab(tab);
                await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Pages.Animating && !_dialogsView.ShareDialog.Content.Resizing);
            }
            _dialogsView.ShareDialog.SelectTab(1); await Task.Delay(65, _runtime.Lifetime.Token);
            _dialogsView.ShareDialog.SelectTab(2); await Task.Delay(65, _runtime.Lifetime.Token);
            _dialogsView.ShareDialog.SelectTab(0);
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Pages.Animating && !_dialogsView.ShareDialog.Content.Resizing);
            if (samples < 6 || fading < 3 || !_dialogsView.ShareDialog.LinksPanel.IsVisible || _dialogsView.ShareDialog.ComposePanel.IsVisible || _dialogsView.ShareDialog.EmbedPanel.IsVisible)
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
            _dialogsView.ShareDialog.OpenTrack(track); _dialogsView.ShareDialog.SelectTab(last);
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Resizing);
            _dialogsView.ShareDialog.Close(); await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.IsVisible);
            _dialogsView.ShareDialog.OpenTrack(track);
            Check();
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.Running); Check();
            CaptureUiPreview("share-tabs-reopened-" + last);
            _dialogsView.ShareDialog.Close(true);
        }
        Console.WriteLine("SHARE_TAB_RESET_OK: Link alone is selected immediately and after opening, following Widget/Message/Widget dismissal cycles");
        void Check()
        {
            if (_dialogsView.ShareDialog.Tab.Value != 0 || !_dialogsView.ShareDialog.LinksPanel.IsVisible || _dialogsView.ShareDialog.EmbedPanel.IsVisible || _dialogsView.ShareDialog.ComposePanel.IsVisible)
                throw new InvalidOperationException("Reopening Share did not reset its content to Link.");
            for (var index = 0; index < _dialogsView.ShareDialog.Tabs.Length; index++)
            {
                var line = (Border)VisualTree.Find(_dialogsView.ShareDialog.Tabs[index], element => element is Border { Height: 2 })!;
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
        var cover = _dialogsView.ShareDialog.Cover.TranslateRect(new(0, 0, _dialogsView.ShareDialog.Cover.ActualWidth, _dialogsView.ShareDialog.Cover.ActualHeight), Window);
        var plaque = _dialogsView.ShareDialog.Preview.TranslateRect(new(0, 0, _dialogsView.ShareDialog.Preview.ActualWidth, _dialogsView.ShareDialog.Preview.ActualHeight), Window);
        if (Math.Abs(cover.X - plaque.X - 16) > .1 || Math.Abs(cover.Y - plaque.Y - 16) > .1 || Math.Abs(plaque.Bottom - cover.Bottom - 16) > .1)
            throw new InvalidOperationException($"Unequal share plaque insets: cover={cover}, plaque={plaque}.");
        var controls = 0; VisualTree.Visit(_dialogsView.ShareDialog.Preview, element => { if (element is Button || element is TrackWaveform) controls++; });
        if (controls != 0 || _dialogsView.ShareDialog.Dialog.Children.OfType<MaterialTrackButton>().Count() != 1)
            throw new InvalidOperationException("Share plaque gained player controls or lost the external close button.");
        var headings = new List<string>();
        VisualTree.Visit(_dialogsView.ShareDialog.Form, element => { if (element is TextBlock text) headings.Add(text.Text); });
        if (!headings.Contains("Виджет") || headings.Contains("Встроить"))
            throw new InvalidOperationException("Share did not rename its embed tab to Widget.");
        if (headings.Contains("Поделиться") || headings.Contains("Ссылка на трек") || _dialogsView.ShareDialog.Copy.Content is not CopyFeedbackGlyph ||
            _dialogsView.ShareDialog.LinkGlass.Background.A == 255 || _dialogsView.ShareDialog.LinkGlass.CornerRadius != 24 || _dialogsView.ShareDialog.Link.Parent != _dialogsView.ShareDialog.TimeAction.Parent ||
            ((MaterialTrackButton)_dialogsView.ShareDialog.Copy).IsConnected || ((MaterialTrackButton)_dialogsView.ShareDialog.TimeAction).IsConnected)
            throw new InvalidOperationException("Share lost its glass URL/timecode group or separate circular copy button.");
        if (Math.Abs(_dialogsView.ShareDialog.Destinations[0].Bounds.X - _dialogsView.ShareDialog.LinkGlass.Bounds.X) > .1 ||
            Math.Abs(_dialogsView.ShareDialog.Destinations[^1].Bounds.Right - _dialogsView.ShareDialog.Copy.Bounds.Right) > .1)
            throw new InvalidOperationException("Outer social buttons are not aligned with the URL and copy row.");
        var step = SettingsCenter(_dialogsView.ShareDialog.Destinations[1]).X - SettingsCenter(_dialogsView.ShareDialog.Destinations[0]).X;
        // Natural caption widths can snap adjacent button centres to either
        // side of a physical pixel at fractional layout coordinates.
        var spacingTolerance = 1 / Window.DpiScale + .01;
        for (var index = 2; index < _dialogsView.ShareDialog.Destinations.Count; index++)
            if (Math.Abs(SettingsCenter(_dialogsView.ShareDialog.Destinations[index]).X - SettingsCenter(_dialogsView.ShareDialog.Destinations[index - 1]).X - step) > spacingTolerance)
                throw new InvalidOperationException("Social button spacing is uneven: " + string.Join(", ", _dialogsView.ShareDialog.Destinations.Select(button => SettingsCenter(button).X)));
        if (_dialogsView.ShareDialog.Destinations[2].Background != Color.Black)
            throw new InvalidOperationException("X lost its black background.");
        if (_dialogsView.ShareDialog.TrackDuration.Text != "3:00" || _dialogsView.ShareDialog.TrackPlays.Text != $"{65.4:0.#}K" ||
            Math.Abs(_dialogsView.ShareDialog.TrackDuration.Bounds.Right - plaque.Right + 16) > .1 ||
            _dialogsView.ShareDialog.TrackPlays.Parent is not StackPanel line || line.Children[0] is not Image { Source: not null, ActualWidth: > 0 } glyph ||
            glyph.Bounds.Right >= _dialogsView.ShareDialog.TrackPlays.Bounds.X || _dialogsView.ShareDialog.TrackPlays.Bounds.Y <= _dialogsView.ShareDialog.TrackDuration.Bounds.Y)
            throw new InvalidOperationException("Share plaque lost right-aligned duration/play count or their order.");
        foreach (var name in new[] { "SimpleIcons.social-telegram", "SimpleIcons.social-vk", "SimpleIcons.social-x", "snapchat", "envelope" })
            if (Icons.Source(name).IntrinsicSize.Width <= 0) throw new InvalidOperationException("Share logo failed to load: " + name);
    }

    private async Task VerifyShareCopyFeedbackAsync(ShareClipboard clipboard)
    {
        var bounds = _dialogsView.ShareDialog.Copy.Bounds;
        await Task.Delay(1000, _runtime.Lifetime.Token);
        if (!_dialogsView.ShareDialog.CopyIcon.Confirmed || _dialogsView.ShareDialog.CopyIcon.Animating || _dialogsView.ShareDialog.CopyIcon.Progress != 1)
            throw new InvalidOperationException("Copy confirmation did not settle or returned too early.");
        _dialogsView.ShareDialog.CopyLink();
        await Task.Delay(1100, _runtime.Lifetime.Token);
        if (!_dialogsView.ShareDialog.CopyIcon.Confirmed || TooltipHints.TextFor(_dialogsView.ShareDialog.Copy) != "Скопировано")
            throw new InvalidOperationException("Repeated copying did not restart the confirmation delay.");
        await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.CopyIcon.Confirmed && _dialogsView.ShareDialog.CopyIcon.Progress is > 0 and < 1);
        CaptureUiPreview("share-copy-return");
        await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.CopyIcon.Animating && _dialogsView.ShareDialog.CopyIcon.Progress == 0);
        if (_dialogsView.ShareDialog.Copy.Bounds != bounds || TooltipHints.TextFor(_dialogsView.ShareDialog.Copy) != "Скопировать ссылку")
            throw new InvalidOperationException("Copy reversal moved the button or retained its success hint.");
        _dialogsView.ShareDialog.CopyLink();
        await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.CopyIcon.Progress is > 0 and < 1);
        CaptureUiPreview("share-copy-confirm");
        _dialogsView.ShareDialog.RefreshLink();
        await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.CopyIcon.Animating && _dialogsView.ShareDialog.CopyIcon.Progress == 0);
        clipboard.AcceptWrites = false;
        _dialogsView.ShareDialog.CopyLink();
        if (_dialogsView.ShareDialog.CopyIcon.Confirmed || TooltipHints.TextFor(_dialogsView.ShareDialog.Copy) != "Не удалось скопировать. Повторить")
            throw new InvalidOperationException("Failed copying showed a success check.");
        clipboard.AcceptWrites = true;
        _dialogsView.ShareDialog.RefreshLink();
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
