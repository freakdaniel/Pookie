using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyPlaylistDialogPolishAsync(SoundCloudTrack track, CollectionFixtureTransport transport)
    {
        transport.PickerCount = 4; await _dialogs.OpenPlaylistPickerAsync(track);
        await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistDialogContent.Resizing && !_dialogs.PlaylistPickerLoading.Skeleton.IsVisible);
        ScrollViewer? scroll = null;
        VisualTree.Visit(_dialogs.PlaylistPickerLoading.Root, child => { if (child is ScrollViewer viewer) scroll = viewer; });
        if (scroll == null || SmoothScroll.Maximum(scroll) > .5) throw new InvalidOperationException("Four playlists have an unexpected resting scrollbar.");
        var viewport = scroll.ViewportHeight; var sampled = 0;
        void CheckViewport()
        {
            if (!_dialogs.PlaylistDialogPages.Animating) return;
            sampled++;
            if (_dialogs.PlaylistDialogPages.ContentOverlaps)
                throw new InvalidOperationException("The two dialog pages painted text/buttons simultaneously.");
            if (Math.Abs(scroll.ViewportHeight - viewport) > .5 || SmoothScroll.Maximum(scroll) > .5)
                throw new InvalidOperationException("Switching dialog pages created a transient playlist scrollbar.");
        }
        Window.FrameRendered += CheckViewport;
        try
        {
            _dialogs.ShowPlaylistCreation(true);
            await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistDialogPages.Animating && !_dialogs.PlaylistDialogContent.Resizing);
            if (sampled < 3 || _dialogs.PlaylistCreateAction.IsVisible || _dialogs.PlaylistCreateAction.Progress != 0)
                throw new InvalidOperationException("Empty creation did not animate or retained its hidden submit action.");
            var header = new List<string>();
            VisualTree.Visit(_dialogs.PlaylistDialogContent, child => { if (child is TextBlock text) header.Add(text.Text); });
            if (!header.Contains("Добавить") || !header.Contains("Создать") || header.Contains("Создать плейлист") || header.Contains("Добавить в плейлист"))
                throw new InvalidOperationException("Playlist dialog retained its old heading or lost its shared section tabs.");
            VisualTree.Visit(_dialogs.PlaylistCreateForm, child =>
            { if (child is TextBlock { Text: "Доступ" }) throw new InvalidOperationException("The redundant privacy heading remains."); });
            var icons = new HashSet<object>();
            VisualTree.Visit(_dialogs.PlaylistCreatePrivacy, child => { if (child is Image { Source: { } source }) icons.Add(source); });
            bool HasIcon(string name) => icons.Contains(Icons.Source(name, Color.White)) || icons.Contains(Icons.Source(name, Color.FromRgb(166, 166, 173)));
            if (!HasIcon("globe") || !HasIcon("lock-simple"))
                throw new InvalidOperationException("The privacy selector lost its globe/lock icons.");
            var left = _dialogs.PlaylistCreatePrivacy.SelectionBounds.X;
            var reflections = _dialogs.PlaylistCreatePrivacy.ReflectionRasterizations;
            if (reflections == 0) throw new InvalidOperationException("Playlist privacy lost its glass pill.");
            _dialogs.SetPlaylistPrivacy(true);
            await WaitForLikedLayoutAsync(() => _dialogs.PlaylistCreatePrivacy.Animating && _dialogs.PlaylistCreatePrivacy.SelectionBounds.X > left + 1 && _dialogs.PlaylistCreatePrivacy.SelectionBounds.Height < 40);
            CaptureUiPreview("dialog-privacy-moving");
            await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistCreatePrivacy.Animating);
            if (_dialogs.PlaylistCreatePrivacy.SelectionBounds.X <= left || _dialogs.PlaylistCreatePublic.StyleName != TrackButtons.Text || _dialogs.PlaylistCreatePrivate.StyleName != TrackButtons.Text ||
                _dialogs.PlaylistCreatePrivacy.ReflectionRasterizations != reflections)
                throw new InvalidOperationException("Privacy lost its liquid glass pill or rebuilt its optics during switching.");
            CaptureUiPreview("dialog-create-compact");
            _dialogs.ShowPlaylistCreation(false);
            await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistDialogPages.Animating && !_dialogs.PlaylistDialogContent.Resizing);
        }
        finally { Window.FrameRendered -= CheckViewport; }
        if (!_dialogsView.PlaylistDialog.HasCloseBlur || ((MaterialTrackButton)_dialogs.PlaylistPickerClose).HasOverlayBlur || _dialogs.PlaylistPickerClose.StyleName != TrackButtons.Glass ||
            _dialogs.PlaylistPickerClose.Background.R != 255 || _dialogs.PlaylistPickerClose.Background.A >= 100)
            throw new InvalidOperationException("Playlist close button lost its blurred light glass finish or restored CPU backdrop captures.");
        transport.PickerCount = 2; await _dialogs.OpenPlaylistPickerAsync(track);
        await WaitForLikedLayoutAsync(() => !_dialogs.PlaylistDialogContent.Resizing);
        Console.WriteLine("PLAYLIST_DIALOG_POLISH_OK: stable viewport through both transitions, measured compact form, no privacy heading, moving neutral pill/icons and light glass close without CPU backdrop captures");
    }

}
