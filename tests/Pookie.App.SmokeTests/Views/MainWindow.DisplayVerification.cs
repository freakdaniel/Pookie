using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyDisplayAsync(SoundCloudTrack[] fixtures)
    {
        _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
        _likes.ReplaceTracks(new(fixtures, null));
        _pages.RestoreNavigationScroll(0);
        await WaitForLikedLayoutAsync(() => _pages.NavigationScroll() != null && SmoothScroll.Maximum(_shellControls.ShellScroll) > 1000 &&
            _navigation.SmoothScrolls.ContainsKey(_shellControls.ShellScroll));
        var motion = _navigation.SmoothScrolls[_shellControls.ShellScroll];
        await _playback.PlayAsync(fixtures[0]);
        await WaitForLikedLayoutAsync(() => Math.Abs(_shellControls.PlayerChrome.ActualHeight - PlayerAppearance.BarHeight) < 1 / Window.DpiScale &&
            !_playbackState.Loading.Value && _shellControls.ShellPageScroll.IsReady);
        var scale = Window.DpiScale;
        var inner = _pages.PageContentScroll()!;
        _shellControls.ShellScroll.SetScrollOffsets(0, 410.19);
        await WaitForLikedLayoutAsync(() => inner.VerticalOffset > 0 && _shellControls.ShellPageScroll.IsReady);
        var start = _shellControls.ShellScroll.VerticalOffset;
        motion.ScrollWheel(-.37);
        await WaitForLikedLayoutAsync(() => !motion.IsRunning && _shellControls.ShellPageScroll.IsReady);
        var target = start + .37 * ThemeManager.DefaultMetrics.ScrollWheelStep;
        if (Math.Abs(_shellControls.ShellScroll.VerticalOffset - target) > .01)
            throw new InvalidOperationException("Wheel input lost its fractional destination.");
        double RenderedY() => Math.Round(inner.Bounds.Y * scale) - LayoutRounding.RoundToPixelInt(inner.VerticalOffset, scale);
        var before = RenderedY();
        var row = _rowState.LikedRows.Values.First(item => item.Track != null && item.Cover.Bounds.Center.Y > ShellHeader.HeaderHeight &&
            item.Cover.Bounds.Center.Y < _shellControls.ShellScroll.Bounds.Bottom);
        var rowBounds = row.Cover.Bounds;
        var rowMoved = false;
        var samples = new List<double>();
        void Observe()
        {
            samples.Add(RenderedY());
            rowMoved |= row.Cover.Bounds != rowBounds;
        }
        Window.FrameRendered += Observe;
        try
        {
            foreach (var track in fixtures.Skip(1).Take(3))
            {
                await _playback.PlayAsync(track);
                for (var i = 0; i < 10; i++) await WaitForLoginFrameAsync();
            }
        }
        finally { Window.FrameRendered -= Observe; }
        Console.WriteLine($"DPI_SWITCH scale={scale} frames={samples.Count} start={before} range={samples.Min()}..{samples.Max()} running={motion.IsRunning}");
        if (rowMoved || samples.Any(y => y != before) || motion.IsRunning || Math.Abs(_shellControls.ShellScroll.VerticalOffset - target) > .01)
            throw new InvalidOperationException("Track changes moved the resting page.");
        // Straddle the rounding threshold in both directions. The inner list
        // must always follow the same physical pixel as the outer viewport.
        var origin = LayoutRounding.RoundToPixel(target, scale);
        var errors = 0;
        var startPixel = LayoutRounding.RoundToPixelInt(target, scale);
        foreach (var shift in new[] { .49, .51, .49, 1.49, 1.51, 2.49, 2.51, 1.49, .49 })
        {
            var next = origin + shift / scale;
            _shellControls.ShellScroll.SetScrollOffsets(0, next);
            await WaitForLoginFrameAsync();
            var error = RenderedY() - before + LayoutRounding.RoundToPixelInt(next, scale) - startPixel;
            if (error != 0) errors++;
        }
        if (errors != 0) throw new InvalidOperationException($"Nested viewport missed {errors} physical pixel steps.");
        Console.WriteLine("DPI_UI_OK: fractional wheel, resting playlist across track changes and exact pixel steps");
    }
}
