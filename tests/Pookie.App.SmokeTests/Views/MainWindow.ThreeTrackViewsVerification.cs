using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyThreeLikedViewsAsync()
    {
        var original = _libraryView.State.LikesMode.Value; var cursor = _likesState.NextHref; var version = _queue.State.SourceVersion;
        var controls = new[] { _likes.LikedGrid, _likes.LikedList, _likes.LikedCompactList };
        foreach (var mode in Enum.GetValues<TrackViewMode>())
        {
            _libraryView.State.LikesMode.Value = mode;
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _likes.LikedTrackView.ActualHeight > 100 && !_likes.LikedTrackView.IsArrangeDirty);
            if (controls.Count(control => control.IsVisible) != 1 || _lists.PageItems[_likes.LikedTrackView].DataCount != _likesState.Tracks.Count ||
                !ReferenceEquals(_pages.PageContentScroll(), _likes.LikedTrackView.FindVisualChild<ScrollViewer>()) || _likesState.NextHref != cursor || _queue.State.SourceVersion != version)
                throw new InvalidOperationException("Library view switching lost its source, viewport, pagination cursor or queue.");
            CaptureUiPreview("likes-view-" + mode.ToString().ToLowerInvariant());
        }
        _libraryView.State.LikesMode.Value = original;
        Console.WriteLine("THREE_LIKES_VIEWS_OK: square cards, waveform cards and compact list share loaded likes, pagination, active scroll routing and queue");
    }

    private async Task VerifyTrendingActionsAsync(CompactTrackRow row)
    {
        Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
        MoveActionPointer(new(row.Cover.Bounds.X + 4, row.Cover.Bounds.Y + 4));
        await WaitForLikedLayoutAsync(() => row.Trailing.Reveal > .999);
        if (row.Root.ActualWidth >= CompactTrackTail.FullActionsThreshold &&
            (row.ExtraActions is not { IsVisible: true } || row.ActionButtons.Length != 3 || row.Repost is not { ActualWidth: > 20 }))
            throw new InvalidOperationException("Trending row collapsed its actions despite having room for the complete strip.");
        MoveActionPointer(row.Cover.Bounds.Center);
        await WaitForLikedLayoutAsync(() => row.Overlay.Opacity > .999 && row.PlaybackButton.IsHitTestVisible);
        if (!row.PlaybackButton.Focus()) throw new InvalidOperationException("The visible trends play button cannot take focus.");
        var chart = _home.HomeChartDetail!;
        var refreshed = chart.Tracks.Tracks.ToArray();
        refreshed[0] = refreshed[0] with { PlaybackCount = (refreshed[0].PlaybackCount ?? 0) + 1 };
        _home.SetHomeChartDetail(chart with { Tracks = chart.Tracks with { Tracks = refreshed } });
        await WaitForLoginFrameAsync();
        if (!ReferenceEquals(_home.HomeChartRows[0], row) || !row.PlaybackButton.IsFocused || !row.Root.IsMouseOver ||
            row.Overlay.Opacity < .99 || row.Track?.PlaybackCount != refreshed[0].PlaybackCount)
            throw new InvalidOperationException("Refreshing a trends track lost its play button or keyboard focus.");
        var cover = (ImageSource)row.Cover.Source!;
        var refreshedCover = ImageSource.FromBgraPixels(1, 1, [48, 60, 180, 255]);
        _artwork.Covers.SetCardArtwork(row.Cover, refreshedCover, refreshed[0].ArtworkUrl, finished: true);
        await WaitForLoginFrameAsync();
        if (row.Overlay.Opacity < .99 || !row.PlaybackButton.IsFocused)
            throw new InvalidOperationException("Replacing the trends cover hid the focused play button.");
        _artwork.Covers.SetCardArtwork(row.Cover, cover, refreshed[0].ArtworkUrl, finished: true);
        VerifyCompactCoverDimming(row);
        if (OperatingSystem.IsWindows()) await VerifyTrendingActionPixelsAsync(row);
        CaptureUiPreview("home-trending-actions");
        await VerifyCompactMenuAnchorAsync(row);
        _home.SetHomeChartDetail(chart);
        MoveActionPointer(new Point(1, 1));
        Window.FocusManager.ClearFocus();
        await WaitForLikedLayoutAsync(() => row.Trailing.Reveal < .001 && row.Overlay.Opacity < .001);
    }

    private async Task VerifyCompactMenuAnchorAsync(CompactTrackRow row)
    {
        var more = row.More!;
        var menu = PopupAppearance.MenuFor(row.Root);
        var trigger = more.TranslateRect(new Rect(Point.Zero, more.Bounds.Size), Window);
        var drift = 0d;
        void Sample()
        {
            if (!menu.IsVisible || menu.Reveal <= 0 || menu.Card.Bounds.IsEmpty) return;
            var x = Math.Min(trigger.X, Window.ClientSize.Width - menu.Card.ActualWidth - 8);
            drift = Math.Max(drift, Math.Abs(menu.Card.Bounds.X - x));
        }

        Window.FrameRendered += Sample;
        try
        {
            MoveActionPointer(trigger.Center);
            RouteWaveformClick(trigger.Center);
            MoveActionPointer(new Point(2, 2));
            await WaitForLikedLayoutAsync(() => menu.IsOpen && menu.Reveal == 1 && row.Trailing.Reveal == 0);
            Sample();
            MoveActionPointer(trigger.Center);
            menu.Close();
            await WaitForLikedLayoutAsync(() => !menu.IsVisible && row.Trailing.Reveal == 1);
        }
        finally { Window.FrameRendered -= Sample; }
        if (drift > 1 / Window.DpiScale)
            throw new InvalidOperationException($"Compact menu moved {drift:0.##} DIPs with the hover animation.");
        Console.WriteLine($"COMPACT_MENU_ANCHOR_OK: maximum drift {drift:0.##} DIPs during pointer exit, return and dismissal");
    }

    private async Task VerifyTrendingActionPixelsAsync(CompactTrackRow row)
    {
        MoveActionPointer(new Point(1, 1));
        Window.FocusManager.ClearFocus();
        await WaitForLikedLayoutAsync(() => !row.Trailing.Animating && row.Trailing.Reveal == 0);
        var movingFrames = 0;
        var blankFrames = 0;
        void SampleMotion()
        {
            if (row.Trailing.Reveal is <= .12 or >= .88) return;
            movingFrames++;
            if (!ReadTrendingGlyph(row.Heart)) blankFrames++;
        }

        WindowPresentation.FramePresented(Window) += SampleMotion;
        try
        {
            MoveActionPointer(row.Cover.Bounds.Center);
            await WaitForLikedLayoutAsync(() => !row.Trailing.Animating && row.Trailing.Reveal == 1);
        }
        finally { WindowPresentation.FramePresented(Window) -= SampleMotion; }
        if (movingFrames == 0 || blankFrames != 0)
            throw new InvalidOperationException($"Trending heart was missing during action motion in {blankFrames} of {movingFrames} presented frames.");

        var offset = _shellControls.ShellScroll.VerticalOffset;
        try
        {
            // Keep the pointer over the row and exercise partial paints at
            // different physical pixel alignments of the same moving strip.
            foreach (var step in new[] { 0, 6, 19, 12, 0 })
            {
                _shellControls.ShellScroll.SetScrollOffsets(0, offset + step);
                await WaitForLoginFrameAsync();
                if (!row.Root.IsMouseOver || row.Actions.Strength < .99)
                    throw new InvalidOperationException("Scrolling inside a hovered trends row interrupted its actions.");
                if (!ReadTrendingGlyph(row.Heart) || row.Repost is { IsVisible: true } && row.ExtraActions!.IsVisible && !ReadTrendingGlyph(row.RepostIcon!))
                    throw new InvalidOperationException($"A trends action disappeared from the presented frame at scroll step {step}.");
            }
        }
        finally { _shellControls.ShellScroll.SetScrollOffsets(0, offset); }
        Console.WriteLine("TRENDING_ACTION_PIXELS_OK: native frames keep glyphs through hover animation and partial scroll paints");
    }

    private async Task VerifyLiveTrendingActionPixelsAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsWindows() || !ProbeSetWindowPos(Window.Handle, -1, 0, 0, 0, 0, 0x53))
            throw new InvalidOperationException("Could not expose the native trends window.");
        Window.WindowSize = WindowSize.Resizable(1400, 980, minWidth: 1000, minHeight: 680);
        await _home.NavigateHomeAsync().WaitAsync(token);
        await WaitForTrackPageLiveAsync(() => _home.HomeChartRows.Count == 10 && !_home.HomeChartLeftLoading.Loading);
        await ShowTrendsInViewportAsync();
        MoveActionPointer(new Point(1, 1));
        await WaitForLoginFrameAsync();
        var blank = _home.HomeChartRows.Select((row, index) => (row, index))
            .Where(entry => !ReadTrendingGlyph(entry.row.Heart)).Select(entry => entry.index).ToArray();
        if (blank.Length != 0)
            throw new InvalidOperationException($"Live trends did not paint idle hearts on rows {string.Join(", ", blank)}.");
        foreach (var row in new[] { _home.HomeChartRows[0], _home.HomeChartRows[5] })
            await VerifyTrendingActionPixelsAsync(row);
        Console.WriteLine("LIVE_TRENDS_ACTION_PIXELS_OK");
    }

    private bool ReadTrendingGlyph(Image glyph)
    {
        if (ProbeDwmFlush() < 0) throw new InvalidOperationException("Could not sample presented trends actions.");
        var dc = ProbeGetDC(0);
        try
        {
            var center = glyph.TranslatePoint(new Point(glyph.ActualWidth / 2, glyph.ActualHeight / 2), Window);
            var screen = Window.ClientToScreen(center);
            for (var y = -6; y <= 6; y++)
            for (var x = -7; x <= 7; x++)
            {
                var pixel = ProbeGetPixel(dc, (int)Math.Round(screen.X) + x, (int)Math.Round(screen.Y) + y);
                if (pixel != uint.MaxValue && Math.Max(pixel & 255, Math.Max((pixel >> 8) & 255, (pixel >> 16) & 255)) > 80)
                    return true;
            }
            return false;
        }
        finally { _ = ProbeReleaseDC(0, dc); }
    }
}
