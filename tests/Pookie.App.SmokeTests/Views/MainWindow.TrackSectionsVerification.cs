using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyTrackSectionsUiAsync()
    {
        if (trackDetails.Comments.Title.Text != "273 комментария" || trackDetails.State?.Sidebar is not { HasMorePlaylists: true })
            throw new InvalidOperationException("Comment declension or playlist continuation is missing.");
        var labels = new List<string>();
        VisualTree.Visit(trackDetails.Overview, element => { if (element is TextBlock text) labels.Add(text.Text); });
        if (!labels.Contains("Фанаты") || !labels.Contains("210 воспроизведений") || !labels.Contains("Прослушиваний"))
            throw new InvalidOperationException("Sidebar labels do not match the requested wording.");
        var fan = (Button)trackDetails.Fans.Children[0];
        var fanContent = (Grid)fan.Content!;
        if (Math.Abs(fanContent.Children[0].Bounds.X - trackDetails.Fans.Bounds.X) > 1)
            throw new InvalidOperationException("Fan artwork is indented relative to its heading.");
        if (Math.Abs(fan.Bounds.X - fanContent.Children[0].Bounds.X) > 1)
            throw new InvalidOperationException("Fan background extends beyond its avatar.");
        if (Math.Abs(fan.Bounds.Right - fanContent.Children[2].Bounds.Right - 16) > 1)
            throw new InvalidOperationException("Fan playback count lost its right padding.");
        LogicalTree.Visit(trackDetails.Comments.Rows, element =>
        {
            if (element is TextBlock { Text: "Этот момент особенно хорош 🎧" } body && body.FontWeight != FontWeight.Normal)
                throw new InvalidOperationException("Comment body inherited a medium font weight.");
        });
        var related = trackDetails.RelatedRows.First(row => row.Root.IsVisible);
        if (Math.Abs(related.Cover.Bounds.X - trackDetails.Fans.Bounds.X) > 1 ||
            related.Duration.Bounds.X - related.Like.Bounds.Right > 10)
            throw new InvalidOperationException("Related artwork alignment or like/duration spacing is incorrect.");
        Window.FocusManager.ClearFocus();
        MoveActionPointer(new Point(1, 1));
        timer.Stop();
        var enabled = trackDetails.LikeButton.IsEnabled; var style = trackDetails.LikeButton.StyleName;
        trackDetails.LikeButton.IsEnabled = true; trackDetails.LikeButton.StyleName = TrackButtons.Glass;
        MoveActionPointer(new Point(trackDetails.LikeButton.Bounds.X + 10, trackDetails.LikeButton.Bounds.Y + 10));
        await WaitForLikedLayoutAsync(() => trackDetails.LikeButton.IsMouseOver && trackDetails.LikeButton.Background == TrackButtons.HoverColor(TrackButtons.GlassSurface, TrackButtons.OnSurface));
        MoveActionPointer(new Point(1, 1)); trackDetails.LikeButton.Focus();
        await WaitForLikedLayoutAsync(() => trackDetails.LikeButton.IsFocused && trackDetails.LikeButton.Background == TrackButtons.GlassSurface);
        TrackButtons.SetLiked(trackDetails.LikeButton, true, TrackButtons.Glass);
        await WaitForLikedLayoutAsync(() => trackDetails.LikeButton.Background == TrackButtons.SelectedSurface);
        Window.FocusManager.ClearFocus(); trackDetails.LikeButton.StyleName = style; trackDetails.LikeButton.IsEnabled = enabled;
        timer.Start();
        // Resize every displayed frame in both directions, rather than checking only
        // the settled endpoint after a delay.
        foreach (var width in new[] { 1040, 1120, 1240, 1360, 1440, 1320, 1200, 1080, 1000 })
        {
            Window.WindowSize = WindowSize.Resizable(width, 900, minWidth: 1000, minHeight: 680);
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => Math.Abs(contentSurface.ActualWidth - Window.ClientSize.Width) < 2 &&
                Math.Abs(contentFrame.ActualWidth - Math.Min(1440, Window.ClientSize.Width)) < 2);
            if (trackDetails.Fans.Bounds.Right > Window.ClientSize.Width - 30 ||
                trackDetails.Cover.Bounds.Right > Window.ClientSize.Width - 30 ||
                Math.Abs(trackDetails.Fans.Bounds.X - trackDetails.Cover.Bounds.X) > 1)
                throw new InvalidOperationException($"Sidebar moved outside its column during resize to {width}: {trackDetails.Fans.Bounds}.");
        }
        CaptureUiPreview("track-sections-overview");
        await trackDetails.OpenTrackSectionAsync(TrackSection.Playlists);
        await WaitForLikedLayoutAsync(() => trackDetails.BoundTrackSectionCards.Count() >= 3 && trackDetails.SectionCards.ActualHeight > 100);
        if (trackDetails.Overview.IsVisible || !trackDetails.SectionContent.IsVisible)
            throw new InvalidOperationException("Track tabs do not switch the body below the hero.");
        var generation = navigationGeneration;
        await trackDetails.OpenTrackSectionAsync(TrackSection.Playlists);
        if (generation != navigationGeneration) throw new InvalidOperationException("The active tab reloaded itself.");
        trackDetails.Scroll.SetScrollOffsets(0, SmoothScroll.Maximum(trackDetails.Scroll));
        await WaitForLikedLayoutAsync(() => trackDetails.State is { SectionLoading: false } state && state.Sections[TrackSection.Playlists].Items.Length == 4);
        CaptureUiPreview("track-sections-playlists");
        await trackDetails.OpenTrackSectionAsync(TrackSection.Reposts);
        if (trackDetails.State!.Sections[TrackSection.Reposts].Items.Single().User?.Username != "Репостер")
            throw new InvalidOperationException("Reposts do not display the reposting users.");
        await WaitForLikedLayoutAsync(() => trackDetails.BoundTrackSectionCards.Any(card => card.Item?.User?.Username == "Репостер" && card.Root.ActualHeight > 100));
        var profile = trackDetails.BoundTrackSectionCards.Single(card => card.Item?.User?.Username == "Репостер").Root;
        var profileName = FindTrackDetailText(profile, "Репостер");
        if (profileName.TextAlignment != TextAlignment.Center || profile.Background.A != 0)
            throw new InvalidOperationException("Reposts did not reuse the library profile card style.");
        CaptureUiPreview("track-sections-reposts");
        await pageCoordinator.MoveAsync(-1);
        if (trackDetails.Section.Value != TrackSection.Playlists || trackDetails.State!.Sections[TrackSection.Playlists].Items.Length != 4)
            throw new InvalidOperationException("Back lost the selected tab or its appended playlists.");
        await pageCoordinator.MoveAsync(1);
        if (trackDetails.Section.Value != TrackSection.Reposts) throw new InvalidOperationException("Forward lost the track subsection.");
        await trackDetails.OpenTrackSectionAsync(TrackSection.Albums);
        if (!trackDetails.State!.Sections[TrackSection.Albums].Items.Single().IsAlbum)
            throw new InvalidOperationException("Albums were mixed with ordinary playlists.");
        await trackDetails.OpenTrackSectionAsync(TrackSection.Related);
        await WaitForLikedLayoutAsync(() => trackDetails.SectionRows.Count == 1 &&
            Math.Abs(trackDetails.SectionRows[0].Root.ActualHeight - TrackRowLayout.Height) < 1 / Window.DpiScale &&
            Math.Abs(trackDetails.SectionRows[0].Waveform.ActualHeight - TrackRowLayout.WaveformHeight) < 1 / Window.DpiScale &&
            Math.Abs(trackDetails.SectionRows[0].Cover.ActualWidth - TrackRowLayout.CoverSize) < 1 / Window.DpiScale);
        CaptureUiPreview("track-sections-related");
        await trackDetails.OpenTrackSectionAsync(TrackSection.Overview);
        await WaitForLikedLayoutAsync(() => trackDetails.Playlists.ActualHeight > 200 &&
            SmoothScroll.Maximum(trackDetails.Scroll) > 400);
        trackDetails.Scroll.SetScrollOffsets(0, SmoothScroll.Maximum(trackDetails.Scroll));
        await WaitForLikedLayoutAsync(() => trackDetails.Scroll.VerticalOffset > 200);
        await WaitForLoginFrameAsync(); CaptureUiPreview("track-sections-sidebar");
        var tiles = trackDetails.Playlists.Children;
        if (tiles.Count != 4) throw new InvalidOperationException("The overview playlist preview is incomplete.");
        for (var i = 0; i < tiles.Count; i++)
        {
            if (Math.Abs(tiles[i].Bounds.X - tiles[i % 2].Bounds.X) > 1 ||
                Math.Abs(tiles[i].Bounds.Y - tiles[i / 2 * 2].Bounds.Y) > 1 ||
                i >= 2 && tiles[i].Bounds.Y <= tiles[i - 2].Bounds.Bottom)
                throw new InvalidOperationException("The sidebar playlist tiles do not form a 2x2 grid.");
            if (tiles[i] is not Button { Background.A: 0 })
                throw new InvalidOperationException("Playlist cards introduced a background highlight.");
        }
        Console.WriteLine("TRACK_SECTIONS_UI_OK: live resize, labels, shared library rows and compact alignment, focus reset, 2x2 playlist preview, subsection data, append/dedup and back/forward");
    }

    private static TextBlock FindTrackDetailText(FrameworkElement root, string value)
    {
        TextBlock? result = null;
        VisualTree.Visit(root, element => { if (element is TextBlock text && text.Text == value) result = text; });
        return result ?? throw new InvalidOperationException("Missing track detail text: " + value);
    }
}
