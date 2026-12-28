using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Text;
using Aprillz.MewUI;
using Pookie.App.Diagnostics;

namespace Pookie.App;

internal sealed partial class StartupPresentation
{
    internal async Task HoldStartupSplashAsync()
    {
        await Ui.DialogsView.ShareDialog.WarmAsync();
        await Ui.Dialogs.WarmPlaylistDialogAsync();
        if (Widevine != null)
            await WidevineDialog.WarmTransitionAsync(Ui.Runtime.Lifetime.Token);
        var sizeEasing = Easing.CubicBezier(0.16, 1, 0.3, 1);
        var fadeEasing = Easing.CubicBezier(0.2, 0, 0, 1);
        await AnimateStartupAsync(560, Easing.Linear, progress =>
        {
            var sizeProgress = sizeEasing(progress);
            StartupLogo.Width = 132 * sizeProgress;
            StartupLogo.Height = 124 * sizeProgress;
            StartupLogo.Opacity = fadeEasing(Math.Clamp(progress * 560 / 360, 0, 1));
            Ui.StartupView.StartupSpinner.Opacity = fadeEasing(Math.Clamp(progress * 560 / 300, 0, 1));
        });
        await HoldVisibleStartupAsync();
    }

    private async Task HoldVisibleStartupAsync()
    {
        var presented = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnRendered()
        {
            if (Ui.StartupView.StartupBrandLayer.IsVisible && Ui.StartupView.StartupBrand.Opacity == 1 &&
                StartupLogo.Width == 132 && StartupLogo.Height == 124 &&
                StartupLogo.Opacity == 1 && Ui.StartupView.StartupSpinner.Opacity == 1 &&
                Math.Abs(StartupLogo.ActualWidth - 132) < 1 && Math.Abs(StartupLogo.ActualHeight - 124) < 1)
                presented.TrySetResult();
        }
        Ui.Runtime.Window.FrameRendered += OnRendered;
        try
        {
            // Start the dwell time on a fully appeared frame, independently of session restoration.
            Ui.Runtime.Window.InvalidateVisual();
            await presented.Task.WaitAsync(Ui.Runtime.Lifetime.Token);
        }
        finally { Ui.Runtime.Window.FrameRendered -= OnRendered; }
        // GTK settings and the cover's fixed-size shadow are cold on the first reveal.
        // Prepare them inside the existing splash dwell, after the logo has settled.
        var minimum = Task.Delay(StartupTiming.MinimumVisibleDurationMs, Ui.Runtime.Lifetime.Token);
        Ui.PlayerControls.Expanded.Layout.ReduceMotion = DesktopMotion.PrefersReducedMotion();
        Ui.PlayerControls.Expanded.CoverShadow.PrepareShadow(Ui.Runtime.Window.DpiScale);
        if (OperatingSystem.IsLinux())
        {
            WarmTrackRowFallbackFonts();
            Ui.Player.PrepareHiddenPlayerBackdrop();
            Ui.PlayerControls.Lyrics.PrepareViewport(initialize: true);
        }
        await minimum;
    }

    private void WarmTrackRowFallbackFonts()
    {
        // The first title outside the bundled font can resolve system fonts
        // during a recycled row's arrange. Prime that lookup within the splash dwell.
        var engine = Ui.Runtime.Window.GraphicsFactory.TextEngine;
        var family = ThemeManager.DefaultMetrics.FontFamily;
        var request = new TextLayoutRequest
        {
            Text = "漢字 🎧 𝕎".AsMemory(),
            Dpi = Ui.Runtime.Window.Dpi,
            DefaultStyle = new TextRunStyle(family, TrackRowLayout.TitleFontSize, FontWeight.SemiBold)
        };
        engine.CreateLayout(request);
        engine.CreateLayout(request with { DefaultStyle = request.DefaultStyle with { FontSize = TrackRowLayout.AuthorFontSize } });
    }

    internal async Task HideStartupSplashAsync()
    {
        if (Ui.Runtime.IsDisposed) return;
        await StartupLog.RunAsync("startup.splash-minimum-wait", () => Ui.StartupView.StartupMinimumDisplay);
        if (!Ui.Identity.CanUseWorkspace)
        {
            if (connectionNotice.IsVisible) await DismissConnectionNoticeAsync();
            await Ui.Account.ShowLoginScreenAsync();
            return;
        }
        Ui.Identity.Workspace.IsVisible = true;
        try
        {
            if (connectionNotice.IsVisible)
            {
                await DismissConnectionNoticeAsync();
                Ui.ShellControls.StartupBackdrop.Background = ShellAppearance.HeaderSurface;
            }
            else await DismissStartupBrandAsync();

            Ui.ShellControls.StartupHeader.IsHitTestVisible = true;
            Ui.ShellControls.StartupContent.IsHitTestVisible = true;
            Ui.StartupView.Splash.IsHitTestVisible = false;
            await AnimateStartupAsync(420, Easing.CubicBezier(0.2, 0, 0, 1), progress =>
            {
                Ui.ShellControls.StartupHeader.Opacity = progress;
                Ui.ShellControls.StartupContent.Opacity = progress;
                Ui.StartupView.Splash.Opacity = 1 - progress;
            });
            Ui.Hooks.OnStartupTransitionCompleted();
            Ui.StartupView.Splash.IsVisible = false;
            Ui.Identity.Workspace.IsEnabled = true;
            Ui.Identity.Workspace.IsHitTestVisible = true;
        }
        catch (OperationCanceledException) { Ui.StartupView.Splash.IsVisible = false; }
    }

    private async Task DismissStartupBrandAsync()
    {
        // Wait for actual rendered animation completion before changing any curtain geometry.
        await AnimateStartupAsync(StartupTiming.BrandFadeDurationMs, Easing.CubicBezier(0.2, 0, 0, 1),
            progress => Ui.StartupView.StartupBrand.Opacity = 1 - progress);
        Ui.StartupView.StartupBrandLayer.IsVisible = false;
        Ui.StartupView.StartupSpinner.IsActive = false;

        StartupCurtain.Height = Ui.StartupView.Splash.ActualHeight;
        StartupCurtain.Bottom();
        StartupCurtainOffset = 0;
        // A single clock drives position and color on every frame.
        await AnimateStartupAsync(StartupCurtainSlideDurationMs, Easing.CubicBezier(0.65, 0, 0.35, 1), progress =>
        {
            StartupCurtainOffset = 64 * progress;
            StartupCurtain.Height = Math.Max(0, Ui.StartupView.Splash.ActualHeight - StartupCurtainOffset);
            Ui.ShellControls.StartupBackdrop.Background = ShellAppearance.Surface.Lerp(ShellAppearance.HeaderSurface, progress);
        });
    }

    internal async Task AnimateStartupAsync(int durationMs, Func<double, double> easing, Action<double> frame)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new AnimationClock(TimeSpan.FromMilliseconds(durationMs), easing)
        {
            TickCallback = frame,
            CompletedCallback = () => completed.TrySetResult()
        };
        frame(0);
        clock.Start();
        try { await completed.Task.WaitAsync(Ui.Runtime.Lifetime.Token); }
        finally { clock.Stop(); }
    }
}
