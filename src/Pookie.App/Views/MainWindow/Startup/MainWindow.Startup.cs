using Pookie.App.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Text;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private const int StartupMinimumVisibleDurationMs = 1000;
    private Task startupMinimumDisplay = Task.CompletedTask;

    private async Task HoldStartupSplashAsync()
    {
        await sharing.WarmAsync();
        await WarmPlaylistDialogAsync();
        if (widevineSetup != null)
            await widevineDialog.WarmTransitionAsync(lifetime.Token);
        var sizeEasing = Easing.CubicBezier(0.16, 1, 0.3, 1);
        var fadeEasing = Easing.CubicBezier(0.2, 0, 0, 1);
        await AnimateStartupAsync(560, Easing.Linear, progress =>
        {
            var sizeProgress = sizeEasing(progress);
            startupLogo.Width = 132 * sizeProgress;
            startupLogo.Height = 124 * sizeProgress;
            startupLogo.Opacity = fadeEasing(Math.Clamp(progress * 560 / 360, 0, 1));
            startupSpinner.Opacity = fadeEasing(Math.Clamp(progress * 560 / 300, 0, 1));
        });
        await HoldVisibleStartupAsync();
    }

    private async Task HoldVisibleStartupAsync()
    {
        var presented = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnRendered()
        {
            if (startupBrandLayer.IsVisible && startupBrand.Opacity == 1 &&
                startupLogo.Width == 132 && startupLogo.Height == 124 &&
                startupLogo.Opacity == 1 && startupSpinner.Opacity == 1 &&
                Math.Abs(startupLogo.ActualWidth - 132) < 1 && Math.Abs(startupLogo.ActualHeight - 124) < 1)
                presented.TrySetResult();
        }
        Window.FrameRendered += OnRendered;
        try
        {
            // Start the dwell time on a fully appeared frame, independently of session restoration.
            Window.InvalidateVisual();
            await presented.Task.WaitAsync(lifetime.Token);
        }
        finally { Window.FrameRendered -= OnRendered; }
        // GTK settings and the cover's fixed-size shadow are cold on the first reveal.
        // Prepare them inside the existing splash dwell, after the logo has settled.
        var minimum = Task.Delay(StartupMinimumVisibleDurationMs, lifetime.Token);
        fullPlayer.Layout.ReduceMotion = DesktopMotion.PrefersReducedMotion();
        fullPlayer.CoverShadow.PrepareShadow(Window.DpiScale);
        if (OperatingSystem.IsLinux())
        {
            WarmTrackRowFallbackFonts();
            PrepareHiddenPlayerBackdrop();
        }
        await minimum;
    }

    private void WarmTrackRowFallbackFonts()
    {
        // The first title outside the bundled font can resolve system fonts
        // during a recycled row's arrange. Prime that lookup within the splash dwell.
        var engine = Window.GraphicsFactory.TextEngine;
        var family = ThemeManager.DefaultMetrics.FontFamily;
        var request = new TextLayoutRequest
        {
            Text = "漢字 🎧 𝕎".AsMemory(),
            Dpi = Window.Dpi,
            DefaultStyle = new TextRunStyle(family, TrackRowLayout.TitleFontSize, FontWeight.SemiBold)
        };
        engine.CreateLayout(request);
        engine.CreateLayout(request with { DefaultStyle = request.DefaultStyle with { FontSize = TrackRowLayout.AuthorFontSize } });
    }

    private async Task HideStartupSplashAsync()
    {
        if (disposed) return;
        await StartupLog.RunAsync("startup.splash-minimum-wait", () => startupMinimumDisplay);
        if (!CanUseWorkspace)
        {
            await ShowLoginScreenAsync();
            return;
        }
        workspace.IsVisible = true;
        try
        {
            // Wait for actual rendered animation completion before changing any curtain geometry.
            await AnimateStartupAsync(StartupBrandFadeDurationMs, Easing.CubicBezier(0.2, 0, 0, 1),
                progress => startupBrand.Opacity = 1 - progress);
            startupBrandLayer.IsVisible = false;
            startupSpinner.IsActive = false;

            startupCurtain.Height = startupSplash.ActualHeight;
            startupCurtain.Bottom();
            startupCurtainOffset = 0;
            // A single clock drives position and color on every frame.
            await AnimateStartupAsync(StartupCurtainSlideDurationMs, Easing.CubicBezier(0.65, 0, 0.35, 1), progress =>
            {
                startupCurtainOffset = 64 * progress;
                startupCurtain.Height = Math.Max(0, startupSplash.ActualHeight - startupCurtainOffset);
                startupBackdrop.Background = Surface.Lerp(HeaderSurface, progress);
            });

            startupHeader.IsHitTestVisible = true;
            startupContent.IsHitTestVisible = true;
            startupSplash.IsHitTestVisible = false;
            await AnimateStartupAsync(420, Easing.CubicBezier(0.2, 0, 0, 1), progress =>
            {
                startupHeader.Opacity = progress;
                startupContent.Opacity = progress;
                startupSplash.Opacity = 1 - progress;
            });
            OnStartupTransitionCompleted();
            startupSplash.IsVisible = false;
            workspace.IsEnabled = true;
            workspace.IsHitTestVisible = true;
        }
        catch (OperationCanceledException) { startupSplash.IsVisible = false; }
    }

    private async Task AnimateStartupAsync(int durationMs, Func<double, double> easing, Action<double> frame)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new AnimationClock(TimeSpan.FromMilliseconds(durationMs), easing)
        {
            TickCallback = frame,
            CompletedCallback = () => completed.TrySetResult()
        };
        frame(0);
        clock.Start();
        try { await completed.Task.WaitAsync(lifetime.Token); }
        finally { clock.Stop(); }
    }
}
