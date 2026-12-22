using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    // The steep part of the track's exit lasts less than one 50 ms
    // layout poll. Check actual presented frames so a one-frame jump from
    // fully open to closed still fails, even when the UI thread is busy.
    private async Task WaitForDialogFrameAsync(Func<bool> ready)
    {
        if (ready()) return;
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Presented() { if (ready()) seen.TrySetResult(); }
        WindowPresentation.FramePresented(Window) += Presented;
        try { await seen.Task.WaitAsync(TimeSpan.FromSeconds(4), _runtime.Lifetime.Token); }
        finally { WindowPresentation.FramePresented(Window) -= Presented; }
    }

    private async Task VerifyPlaylistDialogAsync(SoundCloudTrack track, CollectionFixtureTransport transport)
    {
        Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive); MoveActionPointer(new(2, 2));
        await VerifyPlaylistMoreFocusAsync();
        _collection.CollectionFilter.Focus();
        const string cover = "https://i1.sndcdn.com/playlist-dialog-cover.jpg";
        await _runtime.ImageDiskCache.WriteAsync(cover, ArtworkFixtureBitmap(128), _runtime.Lifetime.Token);
        track = track with { ArtworkUrl = cover };
        var opening = new HashSet<double>(); var closing = new HashSet<double>(); var heights = new HashSet<double>();
        void Sample()
        {
            if (_dialogsView.PlaylistDialog.Reveal is > 0 and < 1)
                (_dialogsView.PlaylistDialog.IsOpen ? opening : closing).Add(_dialogsView.PlaylistDialog.Reveal);
            if (_dialogs.PlaylistDialogContent.Resizing) heights.Add(_dialogs.PlaylistDialogContent.BodyBounds.Height);
        }
        Window.FrameRendered += Sample;
        try
        {
            transport.PickerHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var loading = _dialogs.OpenPlaylistPickerAsync(track);
            if (!_dialogsView.PlaylistDialog.IsFocusWithin) throw new InvalidOperationException("Dialog did not receive focus immediately.");
            await WaitForDialogFrameAsync(() => _dialogsView.PlaylistDialog.Reveal is > .15 and < .85 && _dialogsView.PlaylistDialog.HasSnapshots);
            if (_dialogs.PlaylistDialogContent.TrackReveal != 0) throw new InvalidOperationException("The track preview appeared before its dialog.");
            CaptureUiPreview("dialog-opening");
            await WaitForLikedLayoutAsync(() => !_dialogsView.PlaylistDialog.Running && _dialogsView.PlaylistDialog.Reveal == 1);
            var loadingBounds = _dialogs.PlaylistDialogContent.BodyBounds;
            CaptureUiPreview("dialog-loading-rows");
            if (!_dialogs.PlaylistPickerLoading.Root.ClipToBounds || _dialogs.PlaylistPickerLoading.Skeleton.Bounds.Right > loadingBounds.Right ||
                _dialogs.PlaylistPickerLoading.Skeleton.Bounds.Bottom > loadingBounds.Bottom)
                throw new InvalidOperationException("Playlist skeleton escaped the dialog list viewport.");
            await WaitForLikedLayoutAsync(() => _dialogs.PlaylistDialogContent.TrackReveal == 1 && !_dialogs.PlaylistDialogContent.Animating);
            if (_dialogs.PlaylistPickerClose.StyleName != TrackButtons.Glass || _dialogs.PlaylistDialogContent.TrackBounds.Bottom >= loadingBounds.Y)
                throw new InvalidOperationException("The track preview did not emerge above the dialog or its close button lost the glass style.");
            transport.PickerHold.SetResult(); await loading;
            await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistPickerLoading.Skeleton.IsVisible && !_dialogs.PlaylistDialogContent.Resizing && _dialogs.PlaylistPickerPreview.Palette != PlayerPalette.Neutral);
            var compactHeight = _dialogs.PlaylistDialogContent.BodyBounds.Height;
            if (compactHeight >= loadingBounds.Height || heights.Count < 3 || _dialogs.PlaylistPickerTrack.Text != track.Title || _dialogs.PlaylistPickerArtist.Text != track.Author ||
                _dialogs.PlaylistPickerDuration.Text != TrackText.FormatTime(track.DurationSeconds) || _dialogs.PlaylistPickerPlays.Text != (track.PlaybackCount is { } plays ? TrackText.ShortCount(plays) : "—"))
                throw new InvalidOperationException("The loaded playlist dialog did not shrink smoothly or lost the track preview.");
            if (_dialogs.PlaylistDialogContent.Children.OfType<GlassCard>().Single().BorderThickness != 0)
                throw new InvalidOperationException("The main dialog retained its outline.");
            if (_dialogs.PlaylistPickerMessage.IsVisible || _dialogs.PlaylistPickerClose.Background.R != 255 || _dialogs.PlaylistPickerClose.Background.A >= 100)
                throw new InvalidOperationException("The normal picker retained its subtitle or a dark close-button tint.");
            var privateRow = _dialogs.PlaylistChoices.Children.OfType<Button>().Last();
            Image? privacy = null;
            VisualTree.Visit(privateRow, element =>
            {
                if (element is TextBlock text && text.Text.Contains("Приватный")) throw new InvalidOperationException("Playlist privacy remained a text label.");
                if (element is Image image && ReferenceEquals(image.Source, Icons.Source("lock-simple", ShellAppearance.MutedIcon))) privacy = image;
            });
            if (privacy?.IsVisible != true || privateRow.CornerRadius != 10 || _dialogs.PlaylistDialogContent.BodyBounds.Right - _dialogs.PlaylistPickerLoading.Root.Bounds.Right > 10)
                throw new InvalidOperationException("Playlist row lost its lock, compact highlight shape or edge-aligned scrollbar.");
            MoveActionPointer(SettingsCenter(privateRow));
            await WaitForLikedLayoutAsync(() => privateRow.Background == Color.FromArgb(22, 255, 255, 255));
            CaptureUiPreview("dialog-playlist-hover");
            MoveActionPointer(new(2, 2));
            VerifyDialogScrim();
            if (opening.Count < 3 || _dialogsView.PlaylistDialog.Pose != 1 || _dialogsView.PlaylistDialog.BackdropReveal != 1)
                throw new InvalidOperationException("Dialog skipped its progressive backdrop/content entrance.");
            var close = Window.FocusManager.FocusedElement;
            var tab = new KeyEventArgs(Key.Tab, 0);
            if (!_dialogsView.PlaylistDialog.HandleKey(tab) || !tab.Handled || !_dialogsView.PlaylistDialog.IsFocusWithin || Window.FocusManager.FocusedElement == close)
                throw new InvalidOperationException("Tab did not move within the dialog.");
            for (var index = 0; index < 6; index++) _dialogsView.PlaylistDialog.HandleKey(new(Key.Tab, 0));
            if (!_dialogsView.PlaylistDialog.IsFocusWithin) throw new InvalidOperationException("Tab escaped the modal focus trap.");
            CaptureUiPreview("dialog-open");
            await VerifyPlaylistCreationAsync(track, transport);
            await VerifyPlaylistDialogPolishAsync(track, transport);
            foreach (var count in new[] { 0, 30, 2 })
            {
                transport.PickerCount = count; await _dialogs.OpenPlaylistPickerAsync(track);
                await WaitForLikedLayoutAsync(() => _dialogs.PlaylistChoices.Children.Count == count && !_dialogs.PlaylistPickerLoading.Skeleton.IsVisible && !_dialogs.PlaylistDialogContent.Resizing);
                var expected = count == 0 ? 168 : count == 2 ? compactHeight : PlaylistDialogContent.MaximumBodyHeight;
                if (Math.Abs(_dialogs.PlaylistDialogContent.BodyBounds.Height - expected) > .5)
                    throw new InvalidOperationException("Playlist count did not determine the dialog height.");
                CaptureUiPreview("dialog-count-" + count);
            }
            transport.PickerFails = true; await _dialogs.OpenPlaylistPickerAsync(track); transport.PickerFails = false;
            await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistDialogContent.Resizing);
            if (Math.Abs(_dialogs.PlaylistDialogContent.BodyBounds.Height - 168) > .5) throw new InvalidOperationException("The error state did not fit its message.");
            await _dialogs.OpenPlaylistPickerAsync(track);
            await WaitForLikedLayoutAsync(() => _dialogs.PlaylistDialogContent.TrackReveal == 1 && !_dialogs.PlaylistDialogContent.Animating);
            // Native resize probes can deactivate the window. Focus restoration
            // is conditional on activation, so establish that precondition.
            Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            RouteChatEscape();
            if (!_dialogsView.PlaylistDialog.IsOpen || _dialogsView.PlaylistDialog.Reveal != 1 || !_dialogs.PlaylistPickerClosing)
                throw new InvalidOperationException("The dialog started closing before its track preview hid.");
            await WaitForDialogFrameAsync(() => _dialogs.PlaylistDialogContent.TrackReveal is > .15 and < .85);
            CaptureUiPreview("dialog-track-hiding");
            var trackAmount = _dialogs.PlaylistDialogContent.TrackReveal;
            await _dialogs.OpenPlaylistPickerAsync(track);
            if (Math.Abs(_dialogs.PlaylistDialogContent.TrackReveal - trackAmount) > .001 || _dialogsView.PlaylistDialog.Reveal != 1)
                throw new InvalidOperationException("Reopening interrupted the staged track animation discontinuously.");
            await WaitForLikedLayoutAsync(() => _dialogs.PlaylistDialogContent.TrackReveal == 1 && !_dialogs.PlaylistDialogContent.Animating);
            _dialogs.ClosePlaylistPicker();
            await WaitForLikedLayoutAsync(() => !_dialogsView.PlaylistDialog.IsOpen);
            if (_dialogs.PlaylistDialogContent.TrackReveal != 0)
                throw new InvalidOperationException("The modal closed while its track preview was still visible.");
            CaptureUiPreview("dialog-close-start");
            if (_dialogsView.PlaylistDialog.IsOpen || !_dialogsView.PlaylistDialog.IsVisible || _dialogsView.PlaylistDialog.HitTest(new(10, 100)) != null)
                throw new InvalidOperationException("Closing hid the dialog before exit or kept blocking pointer input.");
            await WaitForDialogFrameAsync(() => _dialogsView.PlaylistDialog.Reveal is > .05 and < .9);
            CaptureUiPreview("dialog-closing");
            var amount = _dialogsView.PlaylistDialog.Reveal; var pose = _dialogsView.PlaylistDialog.Pose;
            await _dialogs.OpenPlaylistPickerAsync(track);
            if (Math.Abs(_dialogsView.PlaylistDialog.Reveal - amount) > .001 || Math.Abs(_dialogsView.PlaylistDialog.Pose - pose) > .001)
                throw new InvalidOperationException("Reopening during exit reset the dialog's presentation.");
            await WaitForLikedLayoutAsync(() => !_dialogsView.PlaylistDialog.Running);
            _dialogs.ClosePlaylistPicker();
            await WaitForDialogFrameAsync(() => _dialogsView.PlaylistDialog.Reveal == 0 && _dialogsView.PlaylistDialog.BackdropReveal > 0);
            if (!_dialogsView.PlaylistDialog.IsVisible) throw new InvalidOperationException("Overlay left before its slower fade completed.");
            await WaitForLikedLayoutAsync(() => !_dialogsView.PlaylistDialog.IsVisible);
            if (closing.Count < 3 || _dialogsView.PlaylistDialog.Running || _dialogsView.PlaylistDialog.HasSnapshots || Window.FocusManager.FocusedElement != _collection.CollectionFilter)
                throw new InvalidOperationException($"Dialog exit retained rendering resources or lost its trigger focus: frames={closing.Count}, running={_dialogsView.PlaylistDialog.Running}, snapshots={_dialogsView.PlaylistDialog.HasSnapshots}, active={Window.IsActive}, expectedFocus={Window.FocusManager.FocusedElement == _collection.CollectionFilter}.");

            await _dialogs.OpenPlaylistPickerAsync(track);
            await WaitForLikedLayoutAsync(() => !_dialogsView.PlaylistDialog.Running);
            RouteWaveformClick(new(10, 100));
            await WaitForLikedLayoutAsync(() => !_dialogsView.PlaylistDialog.IsOpen);
            if (_dialogsView.PlaylistDialog.IsOpen) throw new InvalidOperationException("Clicking outside did not dismiss the dialog.");
            _social.CollectionRepost.Focus();
            await WaitForLikedLayoutAsync(() => !_dialogsView.PlaylistDialog.IsVisible);
            if (Window.FocusManager.FocusedElement != _social.CollectionRepost)
                throw new InvalidOperationException("Dialog exit stole focus after the user moved elsewhere.");
            await _dialogs.OpenPlaylistPickerAsync(track);
            _dialogs.ClosePlaylistPicker(); _dialogsView.PlaylistDialog.Close(true);
            if (_dialogsView.PlaylistDialog.Running || _dialogsView.PlaylistDialog.HasSnapshots || _dialogsView.PlaylistDialog.IsVisible)
                throw new InvalidOperationException("Immediate dialog teardown retained clocks or surfaces.");
            Console.WriteLine("MODAL_DIALOG_UI_OK: shared video scrim and bounded matte glass, perspective entrance, quicker content exit, retained overlay, continuous reversal, immediate focus, Tab trap, Escape/outside dismissal, click-through exit, conditional focus restoration and snapshot/clock cleanup");
        }
        finally { Window.FrameRendered -= Sample; _dialogs.ClosePlaylistPicker(); _dialogsView.PlaylistDialog.Close(true); }
    }

    private async Task VerifyPlaylistCreationAsync(SoundCloudTrack track, CollectionFixtureTransport transport)
    {
        var bounds = _dialogsView.PlaylistDialog.Bounds;
        var expectedClose = LayoutRounding.SnapRectEdgesToPixels(new Rect(bounds.Right - 64, bounds.Y + 12, 40, 40), Window.DpiScale);
        if (_dialogs.PlaylistPickerClose.Bounds != expectedClose ||
            _dialogs.PlaylistDialogContent.Bounds.Contains(_dialogs.PlaylistPickerClose.Bounds.Center) || _chat.Page.Viewer.CloseButton.StyleName != TrackButtons.Glass)
            throw new InvalidOperationException($"Dialog/media close button is not glass or aligned to the overlay corner: actual={_dialogs.PlaylistPickerClose.Bounds}, expected={expectedClose}, overlaps={_dialogs.PlaylistDialogContent.Bounds.Contains(_dialogs.PlaylistPickerClose.Bounds.Center)}, mediaStyle={_chat.Page.Viewer.CloseButton.StyleName}.");
        RouteWaveformClick(SettingsCenter(_dialogs.PlaylistPickerCreate));
        if (!_dialogs.PlaylistCreateName.IsFocused || !_dialogs.PlaylistDialogPages.Creating || _dialogs.PlaylistCreateSave.IsEnabled || _dialogs.PlaylistCreateAction.IsVisible)
            throw new InvalidOperationException("Creation did not focus its empty title or allowed a blank write.");
        await WaitForLikedLayoutAsync(() => _dialogs.PlaylistDialogPages.Animating && _dialogs.PlaylistDialogContent.Resizing);
        CaptureUiPreview("dialog-create-transition");
        await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistDialogPages.Animating && !_dialogs.PlaylistDialogContent.Resizing);
        _dialogs.PlaylistCreateName.Text = "Новый 🎵"; _dialogs.SetPlaylistPrivacy(true);
        if (!_dialogs.PlaylistCreateSave.IsEnabled) throw new InvalidOperationException("A valid playlist title did not enable creation.");
        await WaitForDialogFrameAsync(() => _dialogs.PlaylistCreateAction.Progress is > .1 and < .9 && _dialogs.PlaylistCreateAction.Animating);
        CaptureUiPreview("dialog-create-button-entering");
        await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistCreateAction.Animating && !_dialogs.PlaylistDialogContent.Resizing);
        if (_dialogs.PlaylistCreateAction.Progress != 1 || _dialogs.PlaylistCreateSave.Opacity != 1 ||
            Math.Abs(_dialogs.PlaylistDialogContent.BodyBounds.Bottom - _dialogs.PlaylistCreateSave.Bounds.Bottom - 24) > 1)
            throw new InvalidOperationException("Typing a title did not reveal its action and grow the card smoothly.");
        if (_dialogs.PlaylistCreateSave.StyleName != TrackButtons.Glass || ((MaterialTrackButton)_dialogs.PlaylistCreateSave).GlassAccentSurface != TrackButtons.BlueGlassAccent ||
            _dialogs.PlaylistPickerCreate.Background.A >= 100)
            throw new InvalidOperationException("Playlist creation lost its translucent light glass surface.");
        CaptureUiPreview("dialog-create-form");
        _dialogs.ShowPlaylistCreation(false);
        await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistDialogPages.Animating);
        _dialogs.ShowPlaylistCreation(true);
        await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistDialogPages.Animating);
        if (_dialogs.PlaylistCreateName.Text != "Новый 🎵" || !_dialogs.PlaylistCreateIsPrivate)
            throw new InvalidOperationException("Returning to creation lost the title or privacy.");
        var count = _dialogs.PlaylistChoices.Count;
        var writes = transport.CreateWrites;
        transport.CreateHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var saving = _dialogs.CreatePickerPlaylistAsync();
        await _dialogs.CreatePickerPlaylistAsync();
        if (transport.CreateWrites != writes + 1 || _dialogs.PlaylistCreateName.IsEnabled || _dialogs.PlaylistCreateSave.IsEnabled)
            throw new InvalidOperationException("Playlist creation allowed a duplicate or editable pending request.");
        transport.CreateHold.SetResult(); await saving; transport.CreateHold = null;
        await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistDialogPages.Animating && !_dialogs.PlaylistDialogContent.Resizing);
        if (_dialogs.PlaylistDialogPages.Creating || _dialogs.PlaylistChoices.Count != count + 1 || transport.LastCreate is not { TrackId: > 0, Sharing: "private", Title: "Новый 🎵" } ||
            transport.LastCreate.TrackId != track.Id || _dialogs.PlaylistChoices.Children.OfType<Button>().Last().IsEnabled)
            throw new InvalidOperationException("Created playlist was not added once as a confirmed seeded row.");
        CaptureUiPreview("dialog-created");
        var created = _dialogs.PlaylistChoices.Children.OfType<Button>().Last();
        if (created.StyleName != TrackButtons.Text) throw new InvalidOperationException("Created playlist retained a green confirmation surface.");
        VisualTree.Visit(created, child =>
        { if (child is TextBlock { Text: "Добавлено" }) throw new InvalidOperationException("Created playlist retained an added label."); });
        _dialogs.ShowPlaylistCreation(true); _dialogs.PlaylistCreateName.Text = "Следующий"; transport.CreateFails = true;
        await _dialogs.CreatePickerPlaylistAsync();
        if (!_dialogs.PlaylistCreateUnconfirmed || _dialogs.PlaylistCreateSave.IsEnabled || _dialogs.PlaylistCreateMessage.Text.Length == 0 || transport.CreateWrites != writes + 2)
            throw new InvalidOperationException("An uncertain creation was automatically retried or allowed another POST.");
        await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistDialogContent.Resizing);
        if (Math.Abs(_dialogs.PlaylistDialogContent.BodyBounds.Bottom - _dialogs.PlaylistCreateSave.Bounds.Bottom - 24) > 1)
            throw new InvalidOperationException("The creation error message left a fixed empty footer.");
        await _dialogs.CreatePickerPlaylistAsync();
        if (transport.CreateWrites != writes + 2) throw new InvalidOperationException("An unconfirmed write was replayed.");
        transport.CreateFails = false;
        await _dialogs.OpenPlaylistPickerAsync(track);
        await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistDialogContent.Resizing);
        Console.WriteLine("PLAYLIST_CREATE_UI_OK: overlay glass close, animated form/height, retained draft/privacy, single seeded write, confirmed row and no replay after lost response");
    }

    private async Task VerifyPlaylistMoreFocusAsync()
    {
        var row = _rowState.CompactTrackRows.First(row => row.CollectionRow && row.Track != null && row.Root.ActualWidth > 450 &&
            Window.HitTest(row.Cover.Bounds.Center) is { } hit && row.Root.IsAncestorOf(hit));
        MoveActionPointer(row.Cover.Bounds.Center);
        await WaitForLikedLayoutAsync(() => row.More != null && row.Actions.Strength > .999);
        var origin = row.More!.TranslatePoint(default, Window);
        var trigger = new Point(origin.X + row.More.ActualWidth / 2, origin.Y + row.More.ActualHeight / 2);
        RouteWaveformClick(trigger);
        var menu = PopupAppearance.MenuFor(row.Root);
        await WaitForLikedLayoutAsync(() => menu.IsOpen && menu.Reveal == 1);
        VerifyContextMenuIcons(menu);
        await VerifyMoreClosesMenuAsync(row.More, menu);
        RouteWaveformClick(trigger);
        await WaitForLikedLayoutAsync(() => menu.IsOpen && menu.Reveal == 1);
        var command = menu.Buttons.Single(button =>
        {
            var match = false;
            VisualTree.Visit(button, element => { if (element is TextBlock { Text: "Добавить в плейлист" }) match = true; });
            return match;
        });
        RouteWaveformClick(SettingsCenter(command));
        await WaitForLikedLayoutAsync(() => _dialogsView.PlaylistDialog.IsOpen && !_dialogsView.PlaylistDialog.Running && _dialogs.PlaylistDialogContent.TrackReveal == 1);
        MoveActionPointer(new(2, 2)); _dialogs.ClosePlaylistPicker();
        await WaitForLikedLayoutAsync(() => !_dialogsView.PlaylistDialog.IsVisible);
        MoveActionPointer(row.Cover.Bounds.Center);
        await WaitForLikedLayoutAsync(() => row.Actions.Strength > .999);
        MoveActionPointer(new(2, 2));
        await WaitForLikedLayoutAsync(() => row.Actions.Strength < .001 && !row.Actions.IsHitTestVisible);
        if (KeyboardFocusFeedback.IsVisible(row.More)) throw new InvalidOperationException("Returning from the playlist dialog invented keyboard focus on More.");
        row.More.Focus(); MoveActionPointer(new(2, 2));
        await WaitForLikedLayoutAsync(() => row.Actions.Strength > .999);
        Window.FocusManager.ClearFocus();
        await WaitForLikedLayoutAsync(() => row.Actions.Strength < .001);
        Console.WriteLine("PLAYLIST_MORE_FOCUS_OK: real More/menu/dialog round trip does not latch hover actions; deliberate keyboard focus still reveals them");
    }

    private static void VerifyContextMenuIcons(AnimatedContextMenu menu)
    {
        foreach (var button in menu.Buttons)
        {
            if (button.Content is not StackPanel line || line.Children.Count != 2 ||
                line.Children[0] is not Image { IsHitTestVisible: false } icon || line.Children[1] is not TextBlock label ||
                icon.Source == null || Math.Abs(label.Bounds.X - icon.Bounds.Right - 12) > 1)
                throw new InvalidOperationException("An action menu row lost its leading icon or its label alignment.");
        }
    }

    private async Task VerifyMoreClosesMenuAsync(Button trigger, AnimatedContextMenu menu)
    {
        var origin = trigger.TranslatePoint(default, Window);
        var bounds = new Rect(origin, trigger.Bounds.Size);
        if (menu.Card.Bounds.IntersectsWith(bounds))
            throw new InvalidOperationException("The menu covers the button used to close it.");
        MoveActionPointer(bounds.Center);
        PressActionPointer(bounds.Center, true);
        await WaitForLoginFrameAsync();
        PressActionPointer(bounds.Center, false);
        await WaitForLikedLayoutAsync(() => !menu.IsOpen && !menu.IsVisible);
    }

    private void VerifyDialogScrim()
    {
        VerifyChatVideoDirtyClip();
        using var scope = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(8, 8, 1));
        using var context = Window.GraphicsFactory.CreateContext(surface);
        context.BeginFrame(surface); context.Clear(Color.FromRgb(180, 140, 100));
        using var viewport = WindowPresentation.CaptureViewport(surface);
        context.Translate(-8, -96); _dialogsView.PlaylistDialog.Render(context); context.EndFrame();
        var pixels = ((ICpuPixelSurface)surface).CopyPixels();
        var factor = (255 - ChatVideoSurface.NormalBackdropAlpha) / 255d;
        for (var channel = 0; channel < 3; channel++)
            if (Math.Abs(pixels[channel] - new[] { 100, 140, 180 }[channel] * factor) > 2)
                throw new InvalidOperationException("Dialog replaced or blurred the page instead of using the video preview's black scrim.");
    }
}
