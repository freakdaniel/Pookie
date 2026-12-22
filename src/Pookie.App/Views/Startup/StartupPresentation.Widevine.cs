using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Audio;
using Pookie.Localization;
using Pookie.Logging;

namespace Pookie.App;

internal sealed partial class StartupPresentation
{
    private const int WidevineActionWidth = 220, WidevineActionGap = 12;

    internal const int WidevineLicenseWidth = WidevineActionWidth * 2 + WidevineActionGap;

    internal ModalDialog WidevineDialog { get; private set; } = null!;

    internal DescriptionTextBlock WidevineLicense { get; private set; } = null!;

    internal DescriptionLinks WidevineLicenseLinks { get; private set; } = null!;
    private TextBlock widevineConsentError = null!, widevineStartupError = null!;

    internal StackPanel WidevineStartupFailure { get; private set; } = null!;

    internal Button WidevineStartupRetry { get; private set; } = null!;
    private TaskCompletionSource? widevineRetryAction;

    internal ScrollViewer WidevineLicenseScroll { get; private set; } = null!;

    internal Button WidevineContinue { get; private set; } = null!;
    internal Button WidevineExit { get; private set; } = null!;

    internal WidevineBrand WidevineBrand { get; private set; } = null!;

    internal TextBlock WidevineHeading { get; private set; } = null!;

    internal TextBlock WidevineContinueLabel { get; private set; } = null!;
    private TaskCompletionSource? widevineAction;

    private bool widevineBusy;

    internal FrameworkElement WidevineSetupView()
    {
        if (Widevine == null) return new Grid().IsVisible(false);
        WidevineContinueLabel = new TextBlock().Text(UiText.Get("drm.consent.accept")).FontSize(14).SemiBold().Foreground(Color.White);
        WidevineContinue = TrackButtons.Action(WidevineContinueLabel,
            () => { if (!widevineBusy) widevineAction?.TrySetResult(); },
            TrackButtons.Glass, 44).Width(WidevineActionWidth);
        ((MaterialTrackButton)WidevineContinue).GlassAccent(TrackButtons.BlueGlassAccent, Color.White);
        ((MaterialTrackButton)WidevineContinue).UseGlassAccentStateLayer();
        // BuildWindow assigns Runtime.Window only after this layout has been built.
        WidevineExit = TrackButtons.Action(new TextBlock().Text(UiText.Get("account.signOut")).FontSize(14).SemiBold().Foreground(Color.White),
            () => Ui.Runtime.Window.Close(), TrackButtons.Glass, 44).Width(WidevineActionWidth);
        ((MaterialTrackButton)WidevineExit).UseLightGlassFinish();
        widevineConsentError = new TextBlock().FontSize(13).Foreground(Color.FromRgb(255, 177, 193)).TextWrapping(TextWrapping.Wrap).IsVisible(false);
        WidevineLicense = new DescriptionTextBlock { Text = "", FontSize = 14, Foreground = TrackButtons.OnSurface };
        WidevineLicenseLinks = new DescriptionLinks(WidevineLicense, uri => Ui.OpenExternalUrl(uri.AbsoluteUri, () =>
        {
            widevineConsentError.Text = UiText.Get("links.system.openFailed");
            widevineConsentError.IsVisible = true;
        }), showIcons: false);
        WidevineLicenseScroll = new ScrollViewer().Height(250).Padding(18).Background(Color.FromArgb(100, 10, 10, 14)).BorderThickness(0)
            .Content(WidevineLicense);
        WidevineBrand = new WidevineBrand().Left();
        WidevineHeading = new TextBlock().Text(UiText.Get("drm.consent.heading")).FontSize(32).Foreground(Color.White).TextWrapping(TextWrapping.Wrap);
        var introduction = new StackPanel().Vertical().Spacing(24).Children(
            WidevineBrand,
            WidevineHeading,
            new TextBlock().Text(UiText.Get("drm.consent.description"))
                .FontSize(15).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap), widevineConsentError);
        var buttons = new StackPanel().Horizontal().Spacing(WidevineActionGap).Children(WidevineExit, WidevineContinue);
        var licenseColumn = new StackPanel().Vertical().Spacing(28).Children(WidevineLicenseScroll, buttons);
        // Preserve the license/action width; only the introduction flexes on resize.
        var body = new Grid().Columns($"*,{WidevineLicenseWidth}").Rows("Auto").Spacing(48).Children(
            introduction.Column(0), licenseColumn.Column(1));
        var card = new GlassCard { HoverEnabled = false }.CornerRadius(28).Padding(40).MaxWidth(1040).Child(body);
        WidevineDialog = new ModalDialog(card, WidevineContinue, staticBackdrop: true, cacheTransition: true,
            backdropTint: Color.FromArgb(252, 24, 24, 28))
        {
            DismissRequested = () => { }
        };
        return WidevineDialog;
    }

    private FrameworkElement WidevineStartupFailureView()
    {
        if (Widevine == null) return new Grid().IsVisible(false);
        widevineStartupError = new TextBlock().FontSize(14).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap).TextAlignment(TextAlignment.Center);
        WidevineStartupRetry = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.retryDownload")).FontSize(14).SemiBold(),
            () => widevineRetryAction?.TrySetResult(), TrackButtons.Glass, 44).Width(220).CenterHorizontal();
        WidevineStartupFailure = new StackPanel().Vertical().Spacing(16).MaxWidth(480).CenterHorizontal().IsVisible(false)
            .Children(widevineStartupError, WidevineStartupRetry);
        return WidevineStartupFailure;
    }

    private async Task ShowWidevineSetupAsync()
    {
        await Ui.StartupView.StartupMinimumDisplay.WaitAsync(Ui.Runtime.Lifetime.Token);
        // Keep the loader in place. Dense matte glass obscures it without a
        // second fade-out/fade-in sequence or repeated backdrop captures.
        WidevineDialog.Show();
    }

    private async Task ResumeWidevineStartupAsync()
    {
        if (WidevineDialog.IsVisible)
        {
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnClosed() => closed.TrySetResult();
            WidevineDialog.Closed += OnClosed;
            try
            {
                WidevineDialog.Close();
                await closed.Task.WaitAsync(Ui.Runtime.Lifetime.Token);
            }
            finally { WidevineDialog.Closed -= OnClosed; }
            // Retain a readable loading frame after the card closes, without
            // animating the logo itself a second time.
            Ui.StartupView.StartupMinimumDisplay = HoldVisibleStartupAsync();
        }
    }

    private void RefreshWidevineAction()
    {
        WidevineContinue.IsEnabled = !widevineBusy;
    }

    internal async Task PrepareWidevineAtStartupAsync()
    {
        var setup = Widevine!;
        var token = Ui.Runtime.Lifetime.Token;
        while (true)
        {
            try { await setup.ResolveAsync(token); break; }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                await RetryWidevineStartupAsync(error, UiText.Get("drm.consent.fetchFailed"));
            }
        }
        // Reflow vendor line wraps without changing words or paragraph boundaries.
        WidevineLicense.Text = string.Join("\n\n", setup.LicenseText.Replace("\r\n", "\n").Trim().Split("\n\n")
            .Select(paragraph => paragraph.Replace('\n', ' ')));
        WidevineDialog.InvalidateTransitionSnapshot();
        while (!setup.IsAccepted)
        {
            widevineAction = new(TaskCreationOptions.RunContinuationsAsynchronously);
            widevineBusy = false;
            RefreshWidevineAction();
            await ShowWidevineSetupAsync();
            await widevineAction.Task.WaitAsync(token);
            widevineBusy = true;
            RefreshWidevineAction();
            widevineConsentError.IsVisible = false;
            try { await setup.AcceptAsync(token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                AppLog.Failure("Pookie.UI", "Не удалось сохранить принятие условий Widevine", error);
                widevineConsentError.Text = UiText.Get("drm.consent.persistFailed");
                widevineConsentError.IsVisible = true;
            }
        }
        await ResumeWidevineStartupAsync();
        while (true)
        {
            try
            {
                await setup.PrepareAsync(token);
                return;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                await RetryWidevineStartupAsync(error, UiText.Get("drm.widevine.downloadFailed"));
            }
        }
    }

    private async Task RetryWidevineStartupAsync(Exception error, string message)
    {
        AppLog.Failure("Pookie.UI", "Не удалось подготовить Widevine при запуске", error);
        widevineRetryAction = new(TaskCreationOptions.RunContinuationsAsynchronously);
        widevineStartupError.Text = error is DrmPlaybackException ? error.Message : message;
        Ui.StartupView.StartupSpinner.IsActive = false;
        WidevineStartupFailure.IsVisible = true;
        WidevineStartupRetry.Focus();
        await widevineRetryAction.Task.WaitAsync(Ui.Runtime.Lifetime.Token);
        WidevineStartupFailure.IsVisible = false;
        Ui.StartupView.StartupSpinner.IsActive = true;
    }
}
