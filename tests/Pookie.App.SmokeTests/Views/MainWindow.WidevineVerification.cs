using System.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Audio;
using Pookie.App.Diagnostics;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    internal void VerifyWidevineConsentUi(WidevineConsent consent, Func<int> calls, TaskCompletionSource<string> ready, Func<bool> preparationBusy) => _runtime.Run(async () =>
    {
        var perf = Environment.GetEnvironmentVariable("POOKIE_WIDEVINE_PERF") == "1";
        var openingIntervals = new List<double>();
        var hoverIntervals = new List<double>();
        var spinnerIntervals = new List<double>();
        var beforeCardIntervals = new List<double>();
        var afterCardIntervals = new List<double>();
        var busySpinnerPhases = new HashSet<double>();
        var lastSpinnerFrame = 0L;
        var hovering = false;
        var lastPaint = 0L;
        var previousStage = "";
        Rect? lateLicenseBounds = null;
        string? transitionFailure = null;
        var capturedTransition = false;
        var initialLoaderSeen = false;
        var continuePressed = false;
        void ObserveTransition()
        {
            var stage = hovering ? "hover" : _splash.WidevineDialog.IsOpen && _splash.WidevineDialog.Running ? "opening" : "";
            var now = Stopwatch.GetTimestamp();
            if (_startupView.StartupSpinner.Running && _startupView.StartupBrand.Opacity == 1)
            {
                if (perf && lastSpinnerFrame != 0)
                {
                    var gap = Stopwatch.GetElapsedTime(lastSpinnerFrame, now).TotalMilliseconds;
                    spinnerIntervals.Add(gap);
                    if (!continuePressed && (!_splash.WidevineDialog.IsVisible || _splash.WidevineDialog.Running)) beforeCardIntervals.Add(gap);
                    if (continuePressed && (!_splash.WidevineDialog.IsVisible || !_splash.WidevineDialog.IsOpen) && !_splash.WidevineStartupFailure.IsVisible) afterCardIntervals.Add(gap);
                }
                lastSpinnerFrame = now;
                if (preparationBusy()) busySpinnerPhases.Add(_startupView.StartupSpinner.Phase);
            }
            else lastSpinnerFrame = 0;
            if (perf && stage.Length != 0)
            {
                var intervals = hovering ? hoverIntervals : openingIntervals;
                if (lastPaint != 0 && previousStage == stage) intervals.Add(Stopwatch.GetElapsedTime(lastPaint, now).TotalMilliseconds);
            }
            previousStage = stage; lastPaint = now;
            if (_splash.WidevineDialog.IsVisible && (!_startupView.StartupBrandLayer.IsVisible || _startupView.StartupBrand.Opacity != 1 || !_startupView.StartupSpinner.IsActive))
                transitionFailure ??= "Loader was hidden or faded while the matte consent card was visible.";
            if (!continuePressed && !_splash.WidevineDialog.IsVisible && _startupView.StartupBrandLayer.IsVisible)
            {
                if (!initialLoaderSeen && _splash.StartupLogo.Opacity == 1 && _startupView.StartupBrand.Opacity == 1 && _startupView.StartupSpinner.Running)
                {
                    initialLoaderSeen = true;
                    CaptureUiPreview("widevine-startup-initial");
                }
            }
            if (_splash.WidevineBrand.Opacity != 1) transitionFailure ??= "Widevine logo animated independently of the card.";
            if (_splash.WidevineDialog.IsOpen && _splash.WidevineDialog.Running && _splash.WidevineDialog.Pose > .97 && _splash.WidevineDialog.HasSnapshots)
            {
                lateLicenseBounds = _splash.WidevineLicense.Bounds;
                if (!capturedTransition) { capturedTransition = true; CaptureUiPreview("widevine-opening-final-frame"); }
            }
        }
        Window.FrameRendered += ObserveTransition;
        try
        {
            Window.Activate();
            Window.WindowSize = WindowSize.Resizable(1000, 680, minWidth: 1000, minHeight: 680);
            await WaitWidevineAsync(() => _splash.WidevineStartupFailure.IsVisible && _splash.WidevineStartupRetry.ActualWidth > 0);
            if (_splash.WidevineDialog.IsVisible || _splash.WidevineLicense.Text.Length != 0 || calls() != 0 || consent.IsAccepted(WidevineConsentUiSmokeTest.LicenseText))
                throw new InvalidOperationException("Failed license fetch showed stale terms or bypassed consent.");
            RouteWaveformClick(SettingsCenter(_splash.WidevineStartupRetry));
            await WaitWidevineAsync(() => _splash.WidevineDialog.IsOpen && !_splash.WidevineDialog.Running);
            if (transitionFailure != null) throw new InvalidOperationException(transitionFailure);
            if (!_splash.WidevineDialog.UsesCachedTransition || _splash.WidevineDialog.SnapshotCaptures is < 1 or > 2)
                throw new InvalidOperationException($"Standard card animation did not reuse its capture: {_splash.WidevineDialog.SnapshotCaptures} captures.");
            if (lateLicenseBounds is { } before && before != _splash.WidevineLicense.Bounds)
                throw new InvalidOperationException("License layout moved during the final animation handoff.");
            if (_splash.WidevineBrand.Bounds.Bottom > _splash.WidevineHeading.Bounds.Y || _splash.WidevineLicenseScroll.Bounds.X < _splash.WidevineHeading.Bounds.Right)
                throw new InvalidOperationException("Branded two-column layout or its reserved reveal slot was lost.");
            if (_splash.WidevineExit.Bounds.Size != _splash.WidevineContinue.Bounds.Size || _splash.WidevineExit.CornerRadius != _splash.WidevineContinue.CornerRadius)
                throw new InvalidOperationException("Dialog action backgrounds have different sizes.");
            if (_splash.WidevineContinueLabel.Foreground != Color.White || ((MaterialTrackButton)_splash.WidevineContinue).GlassAccentSurface is not { } accent || accent.B <= accent.R || accent.A == 255)
                throw new InvalidOperationException("Primary action lost its blue glass tint or white label.");
            var surface = _splash.WidevineDialog.SurfaceBounds;
            if (surface.X < 15 || surface.Right > Window.ClientSize.Width - 15 || surface.Y < 15 || surface.Bottom > Window.ClientSize.Height - 15)
                throw new InvalidOperationException("Consent card exceeds the minimum-size viewport.");
            if (consent.IsAccepted(WidevineConsentUiSmokeTest.LicenseText) || calls() != 0 || !_splash.WidevineContinue.IsEnabled) throw new InvalidOperationException("Consent was assumed or continue requires an extra action.");
            if (Math.Abs(_splash.WidevineContinue.Bounds.Bottom - (surface.Bottom - 40)) > 1)
                throw new InvalidOperationException("License footer retained extra space for module progress.");
            await WaitWidevineAsync(() => _splash.WidevineDialog.HasGlassBackdrop);
            if (!initialLoaderSeen || !_startupView.StartupBrandLayer.IsVisible || _startupView.StartupBrand.Opacity != 1 || !_startupView.StartupSpinner.IsActive)
                throw new InvalidOperationException("Initial loader was not preserved behind the matte consent card.");
            void VerifyLicenseColumn()
            {
                var license = _splash.WidevineLicenseScroll.Bounds;
                if (Math.Abs(license.Width - StartupPresentation.WidevineLicenseWidth) > 1 || Math.Abs(_splash.WidevineExit.Bounds.X - license.X) > 1 ||
                    Math.Abs(_splash.WidevineContinue.Bounds.Right - license.Right) > 1)
                    throw new InvalidOperationException("Fixed-width license column and action edges no longer align.");
                if (Math.Abs(license.Y - _splash.WidevineBrand.Bounds.Y) > 1)
                    throw new InvalidOperationException("License retained unnecessary top spacing.");
            }
            VerifyLicenseColumn();
            var introduction = (FrameworkElement)_splash.WidevineBrand.Parent!;
            var narrowWidth = introduction.ActualWidth;
            Window.WindowSize = WindowSize.Resizable(1280, 840, minWidth: 1000, minHeight: 680);
            await WaitWidevineAsync(() => introduction.ActualWidth > narrowWidth + 20 && _splash.WidevineDialog.HasGlassBackdrop);
            VerifyLicenseColumn();
            Window.WindowSize = WindowSize.Resizable(1000, 680, minWidth: 1000, minHeight: 680);
            await WaitWidevineAsync(() => Math.Abs(introduction.ActualWidth - narrowWidth) < 1 && _splash.WidevineDialog.HasGlassBackdrop);
            VerifyLicenseColumn();
            if (perf)
            {
                var backdropVersion = _splash.WidevineDialog.BackdropVersion;
                var rimBuilds = ((MaterialTrackButton)_splash.WidevineContinue).AccentRasterizations;
                foreach (var button in new[] { _splash.WidevineExit, _splash.WidevineContinue, _splash.WidevineExit, _splash.WidevineContinue })
                {
                    hovering = true; previousStage = ""; lastPaint = 0;
                    MoveActionPointer(SettingsCenter(button));
                    await Task.Delay(320, _runtime.Lifetime.Token);
                    hovering = false;
                }
                MoveActionPointer(new Point(8, 8));
                if (_splash.WidevineDialog.BackdropVersion != backdropVersion || ((MaterialTrackButton)_splash.WidevineContinue).AccentRasterizations != rimBuilds)
                    throw new InvalidOperationException("Hover rebuilt the static backdrop or blue glass rim.");
            }
            RouteSettingsKey(Key.Escape);
            RouteWaveformClick(new Point(8, 8));
            await Task.Delay(150);
            if (!_splash.WidevineDialog.IsOpen || calls() != 0 || _account.LoginView.Root.IsVisible || _identity.Workspace.IsEnabled) throw new InvalidOperationException("Mandatory consent could be bypassed.");
            CaptureUiPreview("widevine-consent-1000");
            var opened = new List<Uri>();
            _splash.WidevineLicenseLinks.OpenLink = opened.Add;
            static string Words(string value) => string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (Words(_splash.WidevineLicense.Text) != Words(WidevineConsentUiSmokeTest.LicenseText) || _splash.WidevineLicenseLinks.Inlines.Length != 0)
                throw new InvalidOperationException("Link decoration changed the displayed vendor license.");
            var link = _splash.WidevineLicenseLinks.Links.Single();
            if (link.Uri.AbsoluteUri != "https://www.widevine.com/") throw new InvalidOperationException("Vendor URL was not normalized to HTTPS.");
            _splash.WidevineLicenseScroll.SetScrollOffsets(0, SmoothScroll.Maximum(_splash.WidevineLicenseScroll));
            await WaitForLoginFrameAsync();
            var linkBounds = _splash.WidevineLicenseLinks.BoundsFor(link).Last();
            var linkPoint = new Point(linkBounds.X + Math.Min(20, linkBounds.Width / 2), linkBounds.Y + linkBounds.Height / 2);
            MoveActionPointer(linkPoint);
            await WaitWidevineAsync(() => _splash.WidevineLicense.Cursor == CursorType.Hand);
            RouteWaveformClick(linkPoint);
            if (opened.Count != 1 || opened[0] != link.Uri || consent.IsAccepted(WidevineConsentUiSmokeTest.LicenseText) || calls() != 0 || !_splash.WidevineDialog.IsOpen)
                throw new InvalidOperationException("License link did not activate independently of acceptance.");
            CaptureUiPreview("widevine-license-link");
            continuePressed = true;
            RouteWaveformClick(SettingsCenter(_splash.WidevineContinue));
            await WaitWidevineAsync(() => calls() == 1 && _splash.WidevineStartupFailure.IsVisible && _splash.WidevineStartupRetry.ActualWidth > 0);
            if (!consent.IsAccepted(WidevineConsentUiSmokeTest.LicenseText) || _splash.WidevineDialog.IsVisible || _account.LoginView.Root.IsVisible || !_startupView.StartupBrandLayer.IsVisible || _startupView.StartupSpinner.IsActive)
                throw new InvalidOperationException("Failed download reopened the consent card or lost acceptance.");
            CaptureUiPreview("widevine-download-retry");
            Window.WindowSize = WindowSize.Resizable(1280, 840, minWidth: 1000, minHeight: 680);
            await Task.Delay(200);
            RouteWaveformClick(SettingsCenter(_splash.WidevineStartupRetry));
            await WaitWidevineAsync(() => calls() == 2);
            await WaitWidevineAsync(() => !preparationBusy());
            if (busySpinnerPhases.Count < 3)
                throw new InvalidOperationException("Synchronous component initialization blocked the spinner.");
            if (_splash.WidevineDialog.IsVisible || !_startupView.StartupBrandLayer.IsVisible || _startupView.StartupBrand.Opacity != 1 || !_startupView.StartupSpinner.Running || _account.LoginView.Root.IsVisible)
                throw new InvalidOperationException("Pending installation did not return to the standalone loader.");
            if (transitionFailure != null) throw new InvalidOperationException(transitionFailure);
            CaptureUiPreview("widevine-downloading-1280");
            ready.TrySetResult("fixture-installed-library");
            await WaitWidevineAsync(() => _account.LoginView.Root.IsVisible && !_splash.WidevineDialog.IsOpen && !_startupView.StartupSpinner.IsActive);
            if (!new WidevineConsent(Path.GetDirectoryName(consent.FilePath)!).IsAccepted(WidevineConsentUiSmokeTest.LicenseText)) throw new InvalidOperationException("Acceptance did not survive reopening the store.");
            if (perf)
            {
                static double P95(List<double> values) => values.Count == 0 ? 0 : values.Order().ElementAt(Math.Min(values.Count - 1, (int)(values.Count * .95)));
                Console.WriteLine($"WIDEVINE_PERF opening: frames={openingIntervals.Count}, interval_p95={P95(openingIntervals):F1}ms");
                Console.WriteLine($"WIDEVINE_PERF hover: frames={hoverIntervals.Count}, interval_p95={P95(hoverIntervals):F1}ms");
                Console.WriteLine($"WIDEVINE_PERF spinner: frames={spinnerIntervals.Count}, interval_p95={P95(spinnerIntervals):F1}ms, max={spinnerIntervals.DefaultIfEmpty().Max():F1}ms, worker_busy_phases={busySpinnerPhases.Count}");
                Console.WriteLine($"WIDEVINE_PERF spinner boundaries: before_max={beforeCardIntervals.DefaultIfEmpty().Max():F1}ms, after_max={afterCardIntervals.DefaultIfEmpty().Max():F1}ms");
            }
            Console.WriteLine($"WIDEVINE_CONSENT_UI_OK: continuous loader behind dense matte glass, fixed right column/responsive left, aligned actions and license top edge, standard cached animation, static brand, license links, retry on the loader and responsive spinner during synchronous preparation");
        }
        catch (Exception error) { VerificationFailure = error; Console.Error.WriteLine(error); }
        finally { Window.FrameRendered -= ObserveTransition; Window.Close(); }
    });

    private async Task WaitWidevineAsync(Func<bool> ready)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            Window.PerformLayout();
            if (ready()) return;
            await Task.Delay(50, _runtime.Lifetime.Token);
        }
        throw new TimeoutException("Widevine consent UI did not reach the expected state.");
    }
}
