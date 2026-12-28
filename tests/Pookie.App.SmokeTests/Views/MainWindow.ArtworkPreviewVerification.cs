using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyArtworkPreviewUiAsync()
    {
        Window.Activate();
        await WaitForLikedLayoutAsync(() => Window.IsActive);
        Button Trigger(Image cover, FrameworkElement root)
        {
            Button? result = null;
            VisualTree.Visit(root, child => { if (child is Button button && button.IsAncestorOf(cover)) result = button; });
            return result ?? throw new InvalidOperationException("Artwork is not a keyboard-accessible button.");
        }
        async Task Open(Image cover, FrameworkElement root, string title)
        {
            var source = cover.Source;
            var trigger = Trigger(cover, root);
            var audio = (_playbackState.Paused, _playback.VideoMusicGain, _playback.VideoMusicPaused, _playback.VideoMusicGeneration);
            trigger.Focus();
            RouteWaveformClick(trigger.Bounds.Center);
            await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Open.Value && _chat.Page.Viewer.Surface.Reveal > .999);
            if (!_chat.Page.Viewer.ShowingImage || !_chat.Page.Viewer.Layout.ImageMode || !ReferenceEquals(_chat.Page.Viewer.Image.Source, source) ||
                _chat.Page.Viewer.Title.Text != title || _chat.Page.Viewer.Controls.IsVisible || _chat.Page.Viewer.Previous.IsVisible || _chat.Page.Viewer.Next.IsVisible ||
                _chat.Page.Viewer.Session != null || _chat.Page.Viewer.SpeedMenu.IsVisible || _chat.Page.Viewer.SpeedOpen || _chat.Page.Viewer.Expanded.Value ||
                audio != (_playbackState.Paused, _playback.VideoMusicGain, _playback.VideoMusicPaused, _playback.VideoMusicGeneration))
                throw new InvalidOperationException("Cover preview changed audio, showed video controls, or displayed the wrong artwork.");
            var picture = _chat.Page.Viewer.PictureBounds();
            if (picture.Width < 200 || picture.Height < 200 || !_chat.Page.Viewer.Surface.Bounds.Contains(picture.Center))
                throw new InvalidOperationException("Artwork preview did not fit the overlay.");
            RouteShareKey(Key.Tab);
            if (Window.FocusManager.FocusedElement != _chat.Page.Viewer.CloseButton)
                throw new InvalidOperationException("Tab escaped the artwork preview.");
            CaptureUiPreview("cover-preview-" + (_navigation.CurrentPage.Value == Page.Track ? "track" : "playlist"), _chat.Page.Viewer.Surface);
            if (_chat.Page.Viewer.PreviewArtwork?.Link is { } link)
                await VerifyArtworkMenuActionsAsync(_chat.Page.Viewer.ArtworkMenu, _chat.Page.Viewer.PictureBounds().Center, (ImageSource)source!, link);
            RouteContextRightClick(new(_chat.Page.Viewer.Surface.Bounds.X + 4, _chat.Page.Viewer.Surface.Bounds.Y + 4));
            if (_chat.Page.Viewer.ArtworkMenu.IsOpen) throw new InvalidOperationException("Right-click outside the picture opened its menu.");
        }
        async Task Closed(Image cover, FrameworkElement root, bool keyboard = false)
        {
            await _chat.Page.Viewer.Closing;
            var trigger = Trigger(cover, root);
            if (_chat.Page.Viewer.Open.Value || _chat.Page.Viewer.Image.Source != null || _chat.Page.Viewer.Surface.IsVisible ||
                Window.FocusManager.FocusedElement != trigger)
                throw new InvalidOperationException("Cover preview did not close or restore focus to its trigger.");
            MoveActionPointer(new(4, 4));
            await Task.Delay(MaterialTooltipLayer.HoverDelayMs + 200);
            await WaitForLoginFrameAsync();
            var hints = Window.OverlayLayer.GetService<MaterialTooltipLayer>()!;
            if (KeyboardFocusFeedback.IsVisible(trigger) != keyboard ||
                !keyboard && hints.IsOpen && hints.Owner == trigger)
                throw new InvalidOperationException("Pointer-opened cover returned as keyboard focus and displayed a tooltip under a distant pointer.");
        }

        var trackTrigger = Trigger(_track.Details.Cover, _track.Details.Scroll);
        var source = _track.Details.Cover.Source;
        _track.Details.Cover.Source = Icons.Source(Icons.MissingTrackArtwork);
        RouteWaveformClick(trackTrigger.Bounds.Center);
        if (_chat.Page.Viewer.Open.Value) throw new InvalidOperationException("Placeholder cover opened a preview.");
        _track.Details.Cover.Source = source;
        RouteContextRightClick(trackTrigger.Bounds.Center);
        await WaitForLikedLayoutAsync(() => _artwork.CoverMenu.Reveal > .999);
        if (_chat.Page.Viewer.Open.Value) throw new InvalidOperationException("Right-click opened both the image and its menu.");
        _artwork.CoverMenu.Close(true);
        await VerifyArtworkMenuActionsAsync(_artwork.CoverMenu, trackTrigger.Bounds.Center, (ImageSource)source!,
            new Uri(_track.Details.State!.Track.ArtworkUrl!));
        if (OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("POOKIE_FONT_LEASE_PROBE") == "1")
        {
            // Move only this test process's cache entry, then request a new
            // size immediately after opening the viewer, even if its own fonts
            // happened to be measured earlier in the test.
            var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Aprillz", "MewUI", "FontCache");
            var file = Directory.GetFiles(cache, $"Google Sans-{Environment.ProcessId}-*.ttf").Single();
            var moved = file + ".probe";
            File.Move(file, moved);
            try
            {
                await Open(_track.Details.Cover, _track.Details.Scroll, _track.Details.State!.Track.Title);
                using var sample = new TextBlock().Text("Шрифт").FontSize(73).Bold();
                sample.Measure(new Size(650, 200));
                if (sample.DesiredSize.Width < 100) throw new InvalidOperationException("Font measurement failed.");
                Console.WriteLine("FONT_LEASE_OK: cover opened and new text size measured without cached file");
            }
            finally { File.Move(moved, file); }
        }
        else await Open(_track.Details.Cover, _track.Details.Scroll, _track.Details.State!.Track.Title);
        RouteShareKey(Key.Escape);
        await Closed(_track.Details.Cover, _track.Details.Scroll);
        await Open(_track.Details.Cover, _track.Details.Scroll, _track.Details.State!.Track.Title);
        RouteWaveformClick(_chat.Page.Viewer.CloseButton.Bounds.Center);
        await Closed(_track.Details.Cover, _track.Details.Scroll);
        // A fresh pointer hover still works after the restored focus is cleared.
        MoveActionPointer(trackTrigger.Bounds.Center);
        var coverHints = Window.OverlayLayer.GetService<MaterialTooltipLayer>()!;
        await WaitForLikedLayoutAsync(() => coverHints.IsOpen && coverHints.Owner == trackTrigger);
        MoveActionPointer(new(4, 4));
        await WaitForLikedLayoutAsync(() => !coverHints.IsOpen);
        // A genuine keyboard opening must retain its keyboard focus feedback.
        trackTrigger.Focus();
        RouteSettingsKey(Key.Enter);
        await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Open.Value && _chat.Page.Viewer.Surface.Reveal > .999);
        RouteShareKey(Key.Escape);
        await Closed(_track.Details.Cover, _track.Details.Scroll, keyboard: true);

        var transport = new CollectionFixtureTransport();
        _runtime.Api.BrowserTransport = transport;
        var item = LibraryData.FromPlaylist(transport.Playlist);
        _artwork.Loader.CollectionImages[ArtworkLoader.CollectionArtworkUrl(item)!] = (ImageSource)source!;
        await _library.OpenLibraryItemAsync(item);
        await WaitForLikedLayoutAsync(() => _collection.CollectionCover.Source is ImageSource && _collection.CollectionCover.ActualWidth > 100);
        var collectionTrigger = Trigger(_collection.CollectionCover, _collection.CollectionHero);
        await VerifyArtworkMenuActionsAsync(_artwork.CollectionCoverMenu, collectionTrigger.Bounds.Center,
            (ImageSource)_collection.CollectionCover.Source!, new Uri(ArtworkLoader.CollectionArtworkUrl(item)!));
        await Open(_collection.CollectionCover, _collection.CollectionHero, transport.Playlist.Title);
        // Clicking the image itself keeps it open; clicking outside dismisses it.
        RouteWaveformClick(_chat.Page.Viewer.PictureBounds().Center);
        if (!_chat.Page.Viewer.Open.Value) throw new InvalidOperationException("Clicking the picture dismissed the cover.");
        RouteWaveformClick(new(_chat.Page.Viewer.Surface.Bounds.X + 4, _chat.Page.Viewer.Surface.Bounds.Y + 4));
        await Closed(_collection.CollectionCover, _collection.CollectionHero);

        // Exercise the same decoder/overlay path used by chat, after image mode.
        using var fixture = typeof(MainWindow).Assembly.GetManifestResourceStream("Pookie.TestFixtures.Media.chat-video.mp4")!;
        using var video = new MemoryStream();
        await fixture.CopyToAsync(video);
        await _chat.Page.Viewer.OpenVideoAsync(new ChatAttachment("clip.mp4", "video/mp4", video.ToArray()), "cover-preview-fixture", 0);
        await WaitForLikedLayoutAsync(() => _chat.Page.Viewer.Version > 0 && _chat.Page.Viewer.Surface.Reveal > .999);
        if (_chat.Page.Viewer.ShowingImage || _chat.Page.Viewer.Layout.ImageMode || !_chat.Page.Viewer.Controls.IsVisible ||
            !_chat.Page.Viewer.SpeedMenu.IsVisible || _chat.Page.Viewer.Session == null)
            throw new InvalidOperationException("Opening video after a cover did not restore the decoder and controls.");
        // Replace an active video with a cover; the decoder must be released.
        _chat.Page.Viewer.OpenArtwork((ImageSource)_collection.CollectionCover.Source!, item.Title, Trigger(_collection.CollectionCover, _collection.CollectionHero));
        await _chat.Page.Viewer.Closing;
        if (!_chat.Page.Viewer.ShowingImage || _chat.Page.Viewer.Session != null || _chat.Page.Viewer.Controls.IsVisible)
            throw new InvalidOperationException("Replacing video with artwork retained the decoder or video controls.");
        RouteShareKey(Key.Escape);
        await Closed(_collection.CollectionCover, _collection.CollectionHero);
        Console.WriteLine("ARTWORK_PREVIEW_OK: track/playlist clicks, placeholders, context menu, image fit, unchanged audio, Tab/Escape/close/backdrop, focus restoration and video/image switching");
    }
}
