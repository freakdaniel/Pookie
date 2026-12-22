using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class TrackDetailController
{
    private long firstWheelAfterResize;
    private bool resizePaintPending;
    private TaskCompletionSource? trackResizePaint;
    private readonly DispatcherTimer resizeCoalescer = new(TimeSpan.FromMilliseconds(1));

    internal (bool Immediate, bool Released) BeginWheel()
    {
        var immediate = app.Page.Value == Page.Track && firstWheelAfterResize != 0 &&
            System.Diagnostics.Stopwatch.GetElapsedTime(firstWheelAfterResize).TotalMilliseconds < 120;
        firstWheelAfterResize = 0;
        return (immediate, ReleaseTrackResizeCoalescing(invalidate: false));
    }

    internal void EndWheel(bool moved, bool immediate, bool released)
    {
        if (moved && immediate && resizePaintPending) PaintResizedTrackWindow();
        else if (released) shell.Window().InvalidateVisual();
    }

    internal void BeginTrackResize()
    {
        firstWheelAfterResize = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!OperatingSystem.IsWindows() || shell.Window().WindowState == WindowState.Minimized)
        {
            CompleteTrackResizePaint();
            return;
        }
        resizePaintPending = true;
        if (resizeCoalescer.IsEnabled) return;
        // WM_PAINT can arrive before the first wheel message. Give input one
        // native message-loop turn to join the resized frame. With no wheel,
        // the low-priority Win32 timer releases the paint on its own.
        trackResizeCoalescingStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        resizeCoalescer.Start();
    }

    internal bool HoldTrackResizeFrame() => resizeCoalescer.IsEnabled && app.Page.Value == Page.Track &&
        System.Diagnostics.Stopwatch.GetElapsedTime(trackResizeCoalescingStarted).TotalMilliseconds < 32;

    internal void EndTrackResizeCoalescing() => ReleaseTrackResizeCoalescing(invalidate: true);

    private bool ReleaseTrackResizeCoalescing(bool invalidate)
    {
        if (!resizeCoalescer.IsEnabled) return false;
        resizeCoalescer.Stop();
        if (invalidate) shell.Window().InvalidateVisual();
        // Repost the native wake for work that remained queued during resize.
        Application.Current.Dispatcher!.BeginInvoke(DispatcherPriority.Background, static () => { });
        return true;
    }

    private void PaintResizedTrackWindow()
    {
        // The wheel has updated the offset. Present it before another native
        // message can spend the same frame on layout or loading work.
        shell.Window().PerformLayout();
        const uint invalidate = 0x0001, noErase = 0x0020, noChildren = 0x0040, updateNow = 0x0100;
        var header = shell.Header() as ShellHeader;
        var reuse = !audio.Player().Host.IsVisible && !InAppPopup.IsPresenting(shell.Window()) &&
            !shell.Menus.Entries.Any(menu => menu.Layer.Reveal > 0) &&
            header?.ReuseBlurForResizedFrame() == true;
        var previousPlayerRasterReuse = shell.PlayerBackdrop.ReuseRasterForResize;
        var renderLoop = Application.Current.RenderLoopSettings;
        var vsync = renderLoop.VSyncEnabled;
        shell.PlayerBackdrop.ReuseRasterForResize |= reuse;
        // This synchronous input frame goes through the composited swap chain.
        // Let the compositor pick it up without making the UI wait for vblank.
        if (reuse) renderLoop.VSyncEnabled = false;
        try { _ = RedrawTrackWindow(shell.Window().Handle, 0, 0, invalidate | noErase | noChildren | updateNow); }
        finally
        {
            renderLoop.VSyncEnabled = vsync;
            shell.PlayerBackdrop.ReuseRasterForResize = previousPlayerRasterReuse;
            if (reuse) header!.ResumeBlurCapture();
        }
        if (reuse)
        {
            header!.InvalidateVisual();
            shell.PlayerBackdrop.InvalidateVisual();
            shell.PlayButton().InvalidateVisual();
        }
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll", EntryPoint = "RedrawWindow")]
    private static partial int RedrawTrackWindow(nint window, nint updateRect, nint updateRegion, uint flags);

    private void CompleteTrackResizePaint()
    {
        resizePaintPending = false;
        trackResizePaint?.TrySetResult();
        trackResizePaint = null;
    }

    internal void TrackWindowFramePresented()
    {
        CompleteTrackResizePaint();
        if (!OperatingSystem.IsWindows() || app.Disposed() || app.Page.Value != Page.Track || trackPageWorkQueued ||
            shell.Window().WindowState == WindowState.Minimized || !shell.Workspace().IsVisible) return;
        var glass = audio.Player().Host.IsVisible ? null : Glass;
        glass?.RefreshArtwork(keepCurrent: shell.Scrolling());
        if (!Comments.HasPendingRows && !CanPrepareTrackGlass(glass)) return;
        trackPageWorkQueued = true;
        Application.Current.Dispatcher!.BeginInvoke(DispatcherPriority.Background, () =>
        {
            trackPageWorkQueued = false;
            if (app.Disposed() || app.Page.Value != Page.Track || resizePaintPending) return;
            // One potentially expensive update per presented frame. The
            // current blur stays visible while the next sample is pending.
            if (!audio.Player().Host.IsVisible && CanPrepareTrackGlass(glass) && glass!.Prepare()) return;
            if (Comments.HasPendingRows) Comments.AppendBatch();
        });
    }

    private bool CanPrepareTrackGlass(CoverGlassBackdrop? glass) => glass is { NeedsPrepare: true } &&
        !(glass.CanReuseWhileScrolling && shell.Scrolling());

    // Network results can arrive between WM_SIZE and the new frame. Keep
    // creating comment rows and sidebar controls off that first paint's path.
    private Task WaitForTrackResizePaintAsync(CancellationToken token) =>
        resizePaintPending && shell.Window().WindowState != WindowState.Minimized
            ? (trackResizePaint ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task.WaitAsync(token)
            : Task.CompletedTask;

    internal bool IsResizeCoalescing => resizeCoalescer.IsEnabled;
}
