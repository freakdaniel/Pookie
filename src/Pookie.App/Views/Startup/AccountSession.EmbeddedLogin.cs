using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.App.Browser;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class AccountSession
{
    internal ModalDialog EmbeddedLoginDialog { get; private set; } = null!;

    internal ContentControl EmbeddedLoginContent { get; private set; } = null!;

    internal EmbeddedLoginView? EmbeddedLogin { get; private set; }

    internal EmbeddedLoginSurface? EmbeddedLoginSurface { get; private set; }

    internal CancellationTokenSource? EmbeddedChallenge { get; private set; }

    internal void CancelEmbeddedBrowser()
    {
        if (EmbeddedChallenge != null) EmbeddedChallenge.Cancel();
        else LoginRequest?.Cancel();
    }

    private async Task ShowEmbeddedChallengeAsync(EmbeddedWebWorker worker)
    {
        if (Ui.Runtime.IsDisposed || EmbeddedChallenge != null || worker.Challenge.IsCompleted) return;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ui.Runtime.Lifetime.Token);
        EmbeddedChallenge = cancel;
        var view = worker.View;
        var surface = new EmbeddedLoginSurface(view);
        EmbeddedLogin = view; EmbeddedLoginSurface = surface;
        EmbeddedLoginContent.Content = surface;
        FitEmbeddedLogin(Ui.Runtime.Window.ClientSize); Ui.Runtime.Window.ClientSizeChanged += FitEmbeddedLogin;
        try
        {
            var width = EmbeddedLoginContent.Width; var height = EmbeddedLoginContent.Height;
            var preparing = view.PrepareExistingAsync(Ui.Runtime.Window, new((Ui.Runtime.Window.ClientSize.Width - width) / 2,
                (Ui.Runtime.Window.ClientSize.Height - height) / 2, width, height), cancel.Token);
            EmbeddedLoginDialog.Opened = surface.Opened; EmbeddedLoginDialog.Show();
            await preparing;
            if (!worker.Challenge.IsCompleted) await surface.RevealAsync(cancel.Token);
            await worker.Challenge.WaitAsync(cancel.Token);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            await worker.ResetAsync();
            if (!Ui.Runtime.IsDisposed) Ui.Navigation.Status.Value = UiText.Get("auth.verification.canceled");
        }
        catch { await worker.ResetAsync(); throw; }
        finally
        {
            await surface.FreezeAsync();
            Ui.Runtime.Window.ClientSizeChanged -= FitEmbeddedLogin; EmbeddedLoginDialog.Opened = null;
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            EmbeddedLoginDialog.Closed = () => closed.TrySetResult();
            EmbeddedLoginDialog.Close(Ui.Runtime.IsDisposed);
            try { await closed.Task.WaitAsync(Ui.Runtime.Lifetime.Token); }
            catch (OperationCanceledException) when (Ui.Runtime.Lifetime.IsCancellationRequested) { EmbeddedLoginDialog.Close(true); }
            EmbeddedLoginDialog.Closed = null;
            surface.Remove(view);
            if (view.Stopped) view.Dispose();
            EmbeddedLoginContent.Content = null; surface.Dispose();
            EmbeddedLogin = null; EmbeddedLoginSurface = null; EmbeddedChallenge = null;
        }
    }

    internal FrameworkElement EmbeddedLoginPanel()
    {
        var cancel = TrackButtons.Icon(Icons.View("x", 20), CancelEmbeddedBrowser, TrackButtons.Glass).Top();
        ((MaterialTrackButton)cancel).UseLightGlassFinish();
        EmbeddedLoginContent = new ContentControl().Width(900).Height(700);
        EmbeddedLoginDialog = new ModalDialog(EmbeddedLoginContent, cancel, cancel) { DismissRequested = CancelEmbeddedBrowser };
        // Programmatic resizing can update layout before a native size event.
        EmbeddedLoginDialog.SizeChanged += e => FitEmbeddedLogin(e.NewSize);
        ((MaterialTrackButton)cancel).UseOverlayBackdrop(EmbeddedLoginDialog, EmbeddedLoginDialog.RenderGlassBackdrop);
        return EmbeddedLoginDialog;
    }

    internal async Task<object> AuthorizeEmbeddedAsync(CancellationToken token, string? fixture = null, string? profilePath = null,
        TimeSpan? preparationTimeout = null)
    {
        token.ThrowIfCancellationRequested();
        var path = profilePath ?? BrowserProfile.DefaultPath();
        var view = new EmbeddedLoginView(path, fixture) { PreparationTimeout = preparationTimeout ?? TimeSpan.FromSeconds(30) };
        var surface = new EmbeddedLoginSurface(view);
        EmbeddedLogin = view;
        EmbeddedLoginSurface = surface;
        EmbeddedLoginContent.Content = surface;
        FitEmbeddedLogin(Ui.Runtime.Window.ClientSize);
        Ui.Runtime.Window.ClientSizeChanged += FitEmbeddedLogin;
        try
        {
            var width = EmbeddedLoginContent.Width;
            var height = EmbeddedLoginContent.Height;
            // Show the opaque loading surface immediately, while the native engine loads offscreen.
            var preparing = view.PrepareAsync(Ui.Runtime.Window, new((Ui.Runtime.Window.ClientSize.Width - width) / 2, (Ui.Runtime.Window.ClientSize.Height - height) / 2, width, height), token);
            EmbeddedLoginDialog.Opened = surface.Opened;
            EmbeddedLoginDialog.Show();
            await preparing;
            if (!view.Completion.IsCompleted)
                await surface.RevealAsync(token);
            return await view.Completion.WaitAsync(token);
        }
        finally
        {
            // Release the native controller and profile lease before the API worker
            // opens the same durable browser profile, also on cancellation/shutdown.
            await surface.FreezeAsync();
            if (EmbeddedLogin == view)
            {
                Ui.Runtime.Window.ClientSizeChanged -= FitEmbeddedLogin;
                EmbeddedLoginDialog.Opened = null;
                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                EmbeddedLoginDialog.Closed = () => closed.TrySetResult();
                EmbeddedLoginDialog.Close(Ui.Runtime.IsDisposed);
                try { await closed.Task.WaitAsync(Ui.Runtime.Lifetime.Token); }
                catch (OperationCanceledException) when (Ui.Runtime.Lifetime.IsCancellationRequested) { EmbeddedLoginDialog.Close(true); }
                EmbeddedLoginDialog.Closed = null;
                EmbeddedLogin = null; EmbeddedLoginSurface = null;
                EmbeddedLoginContent.Content = null;
            }
            await view.StopAsync();
            surface.Dispose();
        }
    }

    private void FitEmbeddedLogin(Size size)
    {
        // Keep the existing overlay's close button outside the native browser,
        // including at the minimum window size: HWND/NSView surfaces draw above MewUI.
        EmbeddedLoginContent.Width = Math.Min(900, Math.Max(1, size.Width - 128));
        EmbeddedLoginContent.Height = Math.Min(700, Math.Max(1, size.Height - 128));
    }
}
