using System.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private int loginTransitionFrames;
    private string? loginTransitionFailure;
    private long startupPresentedAt;
    private double startupFullyVisibleMs;
    private int startupPreviewStep;

    private void SampleLoginTransition()
    {
        if (_identity.SignedIn.Value) return;
        if (_startupView.Splash.IsVisible && _startupView.StartupBrandLayer.IsVisible)
        {
            if (startupPresentedAt == 0 && _splash.StartupLogo.Width == 132 && _splash.StartupLogo.Height == 124 &&
                _splash.StartupLogo.Opacity == 1 && _startupView.StartupSpinner.Opacity == 1 &&
                Math.Abs(_splash.StartupLogo.ActualWidth - 132) < 1 && Math.Abs(_splash.StartupLogo.ActualHeight - 124) < 1)
            {
                startupPresentedAt = Stopwatch.GetTimestamp();
                CaptureUiPreview("startup-presented");
            }
            if (_startupView.StartupBrand.Opacity < 1 && startupFullyVisibleMs == 0)
            {
                startupFullyVisibleMs = Stopwatch.GetElapsedTime(startupPresentedAt).TotalMilliseconds;
                if (startupPresentedAt == 0 || startupFullyVisibleMs < StartupTiming.MinimumVisibleDurationMs)
                    loginTransitionFailure ??= "Startup disappeared before its fully visible minimum duration";
            }
        }
        if (_identity.Workspace.IsEnabled || _identity.Workspace.IsHitTestVisible)
            loginTransitionFailure ??= "Unauthenticated workspace accepted input";
        if (_startupView.Splash.IsVisible && _identity.Workspace.IsVisible)
            loginTransitionFailure ??= "Workspace appeared during unauthenticated startup";
        if (_account.LoginView.Root.IsVisible && (_account.LoginView.Root.Opacity is > 0 and < 1 || _startupView.Splash.Opacity is > 0 and < 1))
        {
            loginTransitionFrames++;
            if (_startupView.Splash.IsVisible)
            {
                if (_account.LoginView.Root.Opacity != 1)
                    loginTransitionFailure ??= "Startup handoff exposed a translucent background";
                if (startupPreviewStep < 4 && 1 - _startupView.Splash.Opacity >= startupPreviewStep / 4.0)
                    CaptureUiPreview($"startup-handoff-{startupPreviewStep++}");
            }
        }
    }

    private async Task WaitForLoginFrameAsync()
    {
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnRendered() => rendered.TrySetResult();
        Window.FrameRendered += OnRendered;
        try
        {
            Window.InvalidateVisual();
            await rendered.Task.WaitAsync(TimeSpan.FromSeconds(5), _runtime.Lifetime.Token);
        }
        finally { Window.FrameRendered -= OnRendered; }
    }

    private async Task VerifyLoginUiAsync()
    {
        try
        {
            await WaitForLoginFrameAsync();
            if (loginTransitionFailure != null) throw new InvalidOperationException(loginTransitionFailure);
            if (loginTransitionFrames < 3) throw new InvalidOperationException("Login entrance did not render intermediate frames");
            if (startupFullyVisibleMs < StartupTiming.MinimumVisibleDurationMs)
                throw new InvalidOperationException("Startup did not render a complete one-second hold");
            if (_startupView.Splash.IsVisible || !_account.LoginView.Root.IsVisible || _identity.Workspace.IsVisible)
                throw new InvalidOperationException("Unauthenticated startup did not finish on the login screen");
            var client = Window.ClientSize;
            var bounds = _account.LoginView.Root.Bounds;
            if (Math.Abs(bounds.Width - client.Width) > 1 || Math.Abs(bounds.Height - client.Height) > 1)
                throw new InvalidOperationException("Login screen did not cover the client area");
            if (_account.LoginView.Button.ActualWidth < 300 || _account.LoginView.Button.ActualHeight < 50)
                throw new InvalidOperationException("Login action was not arranged at its intended size");
            if (_account.LoginView.Button.StyleName != TrackButtons.Glass || _account.LoginView.Button.CornerRadius != _account.LoginView.Button.Height / 2)
                throw new InvalidOperationException("Login action lost its pill glass styling.");
            VerifyLoginComposition();
            await VerifyLoadingSpinnerAsync();
            CaptureUiPreview("login");
            Window.WindowSize = WindowSize.Resizable(1000, 680, minWidth: 1000, minHeight: 680);
            await WaitForLoginFrameAsync();
            if (Math.Abs(_account.LoginView.Root.ActualWidth - Window.ClientSize.Width) > 1 ||
                Math.Abs(_account.LoginView.Root.ActualHeight - Window.ClientSize.Height) > 1 ||
                _account.LoginView.Content.Bounds.Y < 0 || _account.LoginView.Content.Bounds.Bottom > _account.LoginView.Root.Bounds.Bottom)
                throw new InvalidOperationException("Login layout escaped the viewport after resize");
            VerifyLoginComposition();
            CaptureUiPreview("login-narrow");

            _account.LoginView.Busy.Value = true;
            await VerifyLoginButtonStateAsync(LoginButtonState.Waiting, "login-waiting");
            await VerifyLoginButtonStateAsync(LoginButtonState.Connecting, "login-connecting");
            _account.LoginView.Busy.Value = false;
            await VerifyLoginButtonStateAsync(LoginButtonState.Idle, null);

            await _navigation.PageCoordinator.OpenAsync(Page.Feed);
            _searchState.Query.Value = "fixture search";
            await _search.SearchAsync();
            await _playback.PlayAsync(new SoundCloudTrack { Id = 42, Title = "fixture" });
            if (_navigation.CurrentPage.Value != Page.Home || _likesState.Tracks.Count != 0 || _playbackState.CurrentTrack != null)
                throw new InvalidOperationException("Unauthenticated navigation, search or playback was allowed");
            await _account.LoginAsync(); // Demo transport cannot connect; the screen must remain usable for retry.
            if (_account.LoginView.Busy.Value || !_account.LoginView.Button.IsEnabled || !_account.LoginView.Root.IsVisible || _identity.Workspace.IsVisible)
                throw new InvalidOperationException("Unsuccessful login did not restore the login action");
            if (_account.LoginView.State != LoginButtonState.Idle || _account.LoginView.Spinner.IsActive)
                throw new InvalidOperationException("Unsuccessful login did not restore the ordinary sign-in state");

            // Exercise the accepted-account handoff without creating or saving a real account.
            _identity.SignedIn.Value = true;
            await _account.ShowWorkspaceAsync();
            await WaitForLoginFrameAsync();
            if (!_identity.Workspace.IsVisible || !_identity.Workspace.IsEnabled || _account.LoginView.Root.IsVisible)
                throw new InvalidOperationException("Accepted account did not reveal the workspace");
            if (_account.LoginView.Spinner.IsActive)
                throw new InvalidOperationException("Hidden login screen kept its animations active");
            await _account.LogoutAsync();
            await WaitForLoginFrameAsync();
            if (_identity.SignedIn.Value || _identity.Workspace.IsVisible || _identity.Workspace.IsEnabled || !_account.LoginView.Root.IsVisible || _account.LoginView.Busy.Value)
                throw new InvalidOperationException("Logout did not return to the login screen");
            if (_account.LoginView.State != LoginButtonState.Idle)
                throw new InvalidOperationException("Logout did not reset the login action");
            if (loginTransitionFailure != null) throw new InvalidOperationException(loginTransitionFailure);
            Console.WriteLine($"LOGIN_UI_SMOKE_OK: fully appeared loader held for {startupFullyVisibleMs:F0} ms; {loginTransitionFrames} transition frames; opaque startup handoff, clipped sign-in/waiting/connecting animation, centered form, blocked unauthenticated actions, retry, accepted-account transition and logout");
        }
        catch (Exception error)
        {
            Environment.ExitCode = 1;
            Console.Error.WriteLine($"LOGIN_UI_SMOKE_FAILED: {error.GetType().Name}: {error.Message}");
        }
        finally { Window.Close(); }
    }

    private async Task VerifyLoginButtonStateAsync(LoginButtonState state, string? previewName)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var surroundings = CaptureLoginButtonSurroundings();
        var frames = 0;
        var previewCaptured = false;
        string? overflowFailure = null;
        void OnRendered()
        {
            if (_account.LoginView.LabelHost.ContentOpacity is <= 0 or >= 1) return;
            frames++;
            if (!surroundings.AsSpan().SequenceEqual(CaptureLoginButtonSurroundings()))
                overflowFailure ??= "Animated login label painted outside the button";
            if (!previewCaptured && _account.LoginView.LabelHost.ContentOpacity >= 0.4)
            {
                previewCaptured = true;
                CaptureUiPreview($"login-label-{state.ToString().ToLowerInvariant()}-transition");
            }
        }
        void OnCompleted() => completed.TrySetResult();
        _account.LoginView.LabelHost.TransitionCompleted += OnCompleted;
        Window.FrameRendered += OnRendered;
        try
        {
            _account.LoginView.SetState(state);
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(5), _runtime.Lifetime.Token);
            if (overflowFailure != null) throw new InvalidOperationException(overflowFailure);
            if (frames < 3) throw new InvalidOperationException("Login label did not render intermediate frames");
            await WaitForLoginFrameAsync();
            VerifyLoginComposition();
            var waiting = state != LoginButtonState.Idle;
            if (_account.LoginView.Spinner.IsActive != waiting || _account.LoginView.Button.IsEnabled == waiting)
                throw new InvalidOperationException("Login button activity disagreed with its state");
            if (previewName != null) CaptureUiPreview(previewName);
        }
        finally
        {
            _account.LoginView.LabelHost.TransitionCompleted -= OnCompleted;
            Window.FrameRendered -= OnRendered;
        }
    }

    private byte[] CaptureLoginButtonSurroundings()
    {
        var scale = Window.DpiScale;
        var width = (int)Math.Ceiling(Window.ClientSize.Width * scale);
        var height = (int)Math.Ceiling(Window.ClientSize.Height * scale);
        using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(Aprillz.MewUI.Rendering.RenderSurfaceDescriptor.CpuPixels(width, height, scale));
        using var context = Window.GraphicsFactory.CreateContext(surface);
        context.BeginFrame(surface);
        Window.Content?.Render(context);
        context.EndFrame();
        if (surface is not Aprillz.MewUI.Rendering.ICpuPixelSurface cpu)
            throw new InvalidOperationException("Button verification surface is not readable");
        var pixels = cpu.GetReadOnlyPixelSpan();
        var left = (int)Math.Ceiling(_account.LoginView.Button.Bounds.X * scale);
        var right = (int)Math.Floor(_account.LoginView.Button.Bounds.Right * scale);
        var top = (int)Math.Floor(_account.LoginView.Button.Bounds.Y * scale) - 1;
        var bottom = (int)Math.Ceiling(_account.LoginView.Button.Bounds.Bottom * scale) + 1;
        var stripHeight = (int)Math.Ceiling(20 * scale);
        var rowBytes = (right - left) * 4;
        var result = new byte[rowBytes * stripHeight * 2];
        for (var row = 0; row < stripHeight; row++)
        {
            pixels.Slice((top - stripHeight + row) * cpu.StrideBytes + left * 4, rowBytes)
                .CopyTo(result.AsSpan(row * rowBytes));
            pixels.Slice((bottom + row) * cpu.StrideBytes + left * 4, rowBytes)
                .CopyTo(result.AsSpan((stripHeight + row) * rowBytes));
        }
        return result;
    }

    private void VerifyLoginComposition()
    {
        var client = Window.ClientSize;
        foreach (var element in new Aprillz.MewUI.Controls.FrameworkElement[] { _account.LoginView.Brand, _account.LoginView.Content, _account.LoginView.Button })
        {
            var bounds = element.Bounds;
            if (bounds.X < 0 || bounds.Y < 0 || bounds.Right > client.Width || bounds.Bottom > client.Height)
                throw new InvalidOperationException("Login branding or action was clipped by the viewport");
        }
        if (Math.Abs(_account.LoginView.Root.ActualWidth - client.Width) > 1 ||
            Math.Abs(_account.LoginView.Root.ActualHeight - client.Height) > 1)
            throw new InvalidOperationException("Login backdrop did not fill the viewport");
        if (Math.Abs(_account.LoginView.Content.Bounds.X + _account.LoginView.Content.ActualWidth / 2 - client.Width / 2) > 1 ||
            Math.Abs(_account.LoginView.Content.Bounds.Y + _account.LoginView.Content.ActualHeight / 2 - client.Height / 2) > 1 ||
            Math.Abs(_account.LoginView.Brand.Bounds.X + _account.LoginView.Brand.ActualWidth / 2 - client.Width / 2) > 1)
            throw new InvalidOperationException("Login form or branding was not centered");
        var labelCenter = _account.LoginView.Label.Bounds.X + _account.LoginView.Label.ActualWidth / 2;
        var buttonCenter = _account.LoginView.Button.Bounds.X + _account.LoginView.Button.ActualWidth / 2;
        if (Math.Abs(labelCenter - buttonCenter) > 1)
            throw new InvalidOperationException("Login label was not centered inside the button");
    }
}
