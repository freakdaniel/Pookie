using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyLibraryLoadingAsync()
    {
        foreach (var listView in new[] { false, true })
        {
            _libraryView.State.LikesMode.Value = listView ? TrackViewMode.Waveform : TrackViewMode.Cards;
            await WaitForLikedLayoutAsync(() => (listView ? _likes.LikedList : _likes.LikedGrid).ActualWidth > 100);
            var bounds = _library.LikesLoadingView.Root.Bounds;
            _library.SetLikesLoading(true);
            await WaitForLikedLayoutAsync(() => _library.LikesLoadingView.Skeleton.ActualWidth > 100);
            if (_libraryView.State.LikesEmpty.Value || _library.LikesLoadingView.Root.Bounds != bounds || ((FrameworkElement)_library.LikesLoadingView.Root.Children[0]).IsHitTestVisible)
                throw new InvalidOperationException("Library loading moved its viewport or exposed empty content.");
            CaptureUiPreview(listView ? "skeleton-list" : "skeleton-grid");
            _library.SetLikesLoading(false);
            await WaitForLikedLayoutAsync(() => _library.LikesLoadingView.Skeleton.Opacity is > 0 and < 1);
            CaptureUiPreview(listView ? "reveal-list" : "reveal-grid");
            await WaitForLikedLayoutAsync(() => !_library.LikesLoadingView.Skeleton.IsVisible);
            if (_library.LikesLoadingView.Root.Bounds != bounds || ((FrameworkElement)_library.LikesLoadingView.Root.Children[0]).Opacity != 1)
                throw new InvalidOperationException("Skeleton reveal changed the viewport or left content faded.");
        }
        _libraryView.State.LikesMode.Value = TrackViewMode.Cards;
        await WaitForLikedLayoutAsync(() => _likes.LikedTiles.Values.Count(tile => tile.Track != null && tile.Root.ActualWidth > 100) >= 12);
        Console.WriteLine("UI_LIBRARY_LOADING_OK: shimmer and crossfade in grid/list views, stable viewport, no empty label or invisible input targets");
    }

    private async Task VerifyPlayerHoverAsync()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (!GetLikedActionCursor(out var originalCursor)) throw new InvalidOperationException("Could not save cursor position.");
        Window.Activate();
        var originalPosition = await ExposeBottomEdgeAsync();
        _playback.PollTimer.Stop();
        try
        {
            foreach (var slider in new[] { _playerControls.Progress, _playerControls.VolumeSlider })
            {
                var center = new Point(slider.Bounds.X + slider.Bounds.Width / 2, slider.Bounds.Y + slider.Bounds.Height / 2);
                MoveLikedActionCursor(center); SendLikedActionMouse(0x200, 0, center);
                // The thumb can round to 255 before the label's last opacity tick.
                await WaitForLikedLayoutAsync(() => slider.IsMouseOver && slider.ThumbBrush.A == 255 &&
                    (slider != _playerControls.Progress || _playerControls.Timeline.Position.Opacity == 1 && _playerControls.Timeline.Duration.Opacity == 1));
                var outside = new Point(1, 1);
                MoveLikedActionCursor(outside); SendLikedActionMouse(0x200, 0, outside);
                await WaitForLikedLayoutAsync(() => !slider.IsMouseOver);
                if (slider.ThumbBrush.A != 255 || slider == _playerControls.Progress && _playerControls.Timeline.Position.Opacity != 1)
                    throw new InvalidOperationException($"Slider details disappeared before the hover debounce elapsed, " +
                        $"progress={slider == _playerControls.Progress}, alpha={slider.ThumbBrush.A}, position={_playerControls.Timeline.Position.Opacity}.");
                // A quick return cancels the pending hide rather than flashing the thumb off.
                MoveLikedActionCursor(center); SendLikedActionMouse(0x200, 0, center);
                await WaitForLikedLayoutAsync(() => slider.IsMouseOver && slider.ThumbBrush.A == 255);
                var savedValue = slider.Value;
                var savedUpdating = _playerControls.Timeline.Updating;
                try
                {
                    _playerControls.Timeline.Updating = true;
                    SendLikedActionMouse(0x201, 1, center);
                    await WaitForLikedLayoutAsync(() => slider.IsMouseCaptured);
                    MoveLikedActionCursor(outside); SendLikedActionMouse(0x200, 1, outside);
                    var held = System.Diagnostics.Stopwatch.StartNew();
                    // Stay outside longer than the hide delay and fade combined.
                    while (held.ElapsedMilliseconds < 520)
                    {
                        await WaitForLoginFrameAsync();
                        if (slider.ThumbBrush.A != 255 || slider == _playerControls.Progress && _playerControls.Timeline.Position.Opacity != 1)
                            throw new InvalidOperationException("Hover details faded during an active slider drag.");
                    }
                    SendLikedActionMouse(0x202, 0, outside);
                    await WaitForLikedLayoutAsync(() => !slider.IsMouseCaptured);
                }
                finally { slider.Value = savedValue; _playerControls.Timeline.Updating = savedUpdating; Window.ReleaseMouseCapture(); }
                await WaitForLikedLayoutAsync(() => slider.ThumbBrush.A is > 0 and < 255);
                await WaitForLikedLayoutAsync(() => slider.ThumbBrush.A == 0);
                if (slider == _playerControls.Progress)
                    await WaitForLikedLayoutAsync(() => _playerControls.Timeline.Position.Opacity == 0 && _playerControls.Timeline.Duration.Opacity == 0);
            }
            Console.WriteLine("UI_PLAYER_HOVER_OK: native pointer hover, fade in/out, delayed hide, canceled hide on reentry, drag outside bounds and matching time-label behavior");
        }
        finally
        {
            _playback.PollTimer.Start();
            if (originalPosition is { } restore) Window.Position = restore;
            if (!SetLikedActionCursor(originalCursor.X, originalCursor.Y)) throw new InvalidOperationException("Could not restore cursor position.");
        }
    }
}
