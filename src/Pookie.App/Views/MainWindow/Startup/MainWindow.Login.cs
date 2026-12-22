using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly string brandFontFamily;
    private PlayerWorkspace workspace = null!;
    private LoginView loginView = null!;
    private bool CanUseWorkspace => signedIn.Value || (demo && !requireSignIn);

    private FrameworkElement LoginScreen()
    {
        loginView = new(brandFontFamily, Surface, () => Run(LoginAsync));
        return loginView.Root;
    }

    private async Task ShowLoginScreenAsync()
    {
        if (disposed) return;
        workspace.IsEnabled = false;
        workspace.IsHitTestVisible = false;
        if (loginView.Root.IsVisible && loginView.Root.Opacity >= 1 && !startupSplash.IsVisible && !workspace.IsVisible) return;
        var fromStartup = startupSplash.IsVisible;
        if (fromStartup) await startupMinimumDisplay;
        loginView.BeginReveal(fromStartup);
        if (fromStartup)
        {
            await AnimateStartupAsync(StartupBrandFadeDurationMs, Easing.CubicBezier(0.2, 0, 0, 1),
                progress => startupBrand.Opacity = 1 - progress);
            startupBrandLayer.IsVisible = false;
            startupSpinner.IsActive = false;
        }
        await AnimateStartupAsync(720, Easing.CubicBezier(0.16, 1, 0.3, 1), progress =>
        {
            loginView.Reveal(progress, fromStartup);
            if (fromStartup) startupSplash.Opacity = 1 - progress;
        });
        startupSplash.IsVisible = false;
        workspace.IsVisible = false;
        workspace.Opacity = 1;
        loginView.Root.IsHitTestVisible = true;
        loginView.Button.Focus();
    }

    private async Task ShowWorkspaceAsync()
    {
        if (disposed || !CanUseWorkspace) return;
        workspace.IsVisible = true;
        workspace.Opacity = 1;
        startupHeader.Opacity = startupContent.Opacity = 1;
        startupHeader.IsHitTestVisible = startupContent.IsHitTestVisible = true;
        startupBackdrop.Background = HeaderSurface;
        loginView.Root.IsHitTestVisible = false;
        await AnimateStartupAsync(420, Easing.CubicBezier(0.2, 0, 0, 1), progress =>
        {
            loginView.Root.Opacity = 1 - progress;
        });
        loginView.Root.IsVisible = false;
        loginView.Spinner.IsActive = false;
        workspace.IsEnabled = true;
        workspace.IsHitTestVisible = true;
    }

    private Task LoginAsync() => RunLoginAttemptAsync(ConnectSoundCloudAsync);

    private async Task RunLoginAttemptAsync(Func<Task> connect)
    {
        if (disposed || loginView.Busy.Value || signedIn.Value) return;
        loginView.Busy.Value = true;
        loginView.SetError(null);
        loginView.SetState(LoginButtonState.Waiting);
        try { await connect(); }
        catch (Exception error)
        {
            if (!disposed && !signedIn.Value && error is not OperationCanceledException)
                loginView.SetError(FriendlyError(error));
            throw;
        }
        finally
        {
            if (!disposed && !signedIn.Value) loginView.SetState(LoginButtonState.Idle);
            loginView.Busy.Value = false;
            if (!disposed && loginView.Root.IsVisible)
            {
                loginView.Button.Focus();
            }
        }
    }
}
