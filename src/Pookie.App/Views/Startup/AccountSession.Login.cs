using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class AccountSession
{
    private string brandFontFamily = null!;

    internal LoginView LoginView { get; private set; } = null!;

    internal FrameworkElement LoginScreen()
    {
        LoginView = new(brandFontFamily, ShellAppearance.Surface, () => Ui.Runtime.Run(LoginAsync));
        return LoginView.Root;
    }

    internal async Task ShowLoginScreenAsync()
    {
        if (Ui.Runtime.IsDisposed) return;
        Ui.Identity.Workspace.IsEnabled = false;
        Ui.Identity.Workspace.IsHitTestVisible = false;
        if (LoginView.Root.IsVisible && LoginView.Root.Opacity >= 1 && !Ui.StartupView.Splash.IsVisible && !Ui.Identity.Workspace.IsVisible) return;
        var fromStartup = Ui.StartupView.Splash.IsVisible;
        if (fromStartup) await Ui.StartupView.StartupMinimumDisplay;
        LoginView.BeginReveal(fromStartup);
        if (fromStartup && Ui.StartupView.StartupBrandLayer.IsVisible)
        {
            await Ui.AnimateStartupAsync(StartupTiming.BrandFadeDurationMs, Easing.CubicBezier(0.2, 0, 0, 1),
                progress => Ui.StartupView.StartupBrand.Opacity = 1 - progress);
            Ui.StartupView.StartupBrandLayer.IsVisible = false;
            Ui.StartupView.StartupSpinner.IsActive = false;
        }
        await Ui.AnimateStartupAsync(720, Easing.CubicBezier(0.16, 1, 0.3, 1), progress =>
        {
            LoginView.Reveal(progress, fromStartup);
            if (fromStartup) Ui.StartupView.Splash.Opacity = 1 - progress;
        });
        Ui.StartupView.Splash.IsVisible = false;
        Ui.Identity.Workspace.IsVisible = false;
        Ui.Identity.Workspace.Opacity = 1;
        LoginView.Root.IsHitTestVisible = true;
        LoginView.Button.Focus();
    }

    internal async Task ShowWorkspaceAsync()
    {
        if (Ui.Runtime.IsDisposed || !Ui.Identity.CanUseWorkspace) return;
        Ui.Identity.Workspace.IsVisible = true;
        Ui.Identity.Workspace.Opacity = 1;
        Ui.ShellControls.StartupHeader.Opacity = Ui.ShellControls.StartupContent.Opacity = 1;
        Ui.ShellControls.StartupHeader.IsHitTestVisible = Ui.ShellControls.StartupContent.IsHitTestVisible = true;
        Ui.ShellControls.StartupBackdrop.Background = ShellAppearance.HeaderSurface;
        LoginView.Root.IsHitTestVisible = false;
        await Ui.AnimateStartupAsync(420, Easing.CubicBezier(0.2, 0, 0, 1), progress =>
        {
            LoginView.Root.Opacity = 1 - progress;
        });
        LoginView.Root.IsVisible = false;
        LoginView.Spinner.IsActive = false;
        Ui.Identity.Workspace.IsEnabled = true;
        Ui.Identity.Workspace.IsHitTestVisible = true;
    }

    internal Task LoginAsync() => RunLoginAttemptAsync(ConnectSoundCloudAsync);

    internal async Task RunLoginAttemptAsync(Func<Task> connect)
    {
        if (Ui.Runtime.IsDisposed || LoginView.Busy.Value || Ui.Identity.SignedIn.Value) return;
        LoginView.Busy.Value = true;
        LoginView.SetError(null);
        LoginView.SetState(LoginButtonState.Waiting);
        try { await connect(); }
        catch (Exception error)
        {
            if (!Ui.Runtime.IsDisposed && !Ui.Identity.SignedIn.Value && error is not OperationCanceledException)
                LoginView.SetError(WindowFeedback.FriendlyError(error));
            throw;
        }
        finally
        {
            if (!Ui.Runtime.IsDisposed && !Ui.Identity.SignedIn.Value) LoginView.SetState(LoginButtonState.Idle);
            LoginView.Busy.Value = false;
            if (!Ui.Runtime.IsDisposed && LoginView.Root.IsVisible)
            {
                LoginView.Button.Focus();
            }
        }
    }
}
