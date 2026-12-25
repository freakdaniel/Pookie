using System.Net.NetworkInformation;
using System.Numerics;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class StartupPresentation
{
    private TransformDecorator connectionNotice = null!;
    private Button retryConnection = null!;
    private BusyButtonContent retryBusy = null!;
    private TaskCompletionSource? connectionRetry;
    private Task retryMinimumDisplay = Task.CompletedTask;

    private TransformDecorator ConnectionRetryView()
    {
        var offlineIcon = new Image().Source(ImageSource.FromResource<StartupPresentation>("Pookie.App.Assets.Stickle.pixel-globe.png"))
            .Width(100).Height(100).StretchMode(Stretch.Uniform).CenterHorizontal();
        var heading = new TextBlock().Text(UiText.Get("startup.connectionHeading")).FontSize(22).SemiBold()
            .TextWrapping(TextWrapping.Wrap).TextAlignment(TextAlignment.Center);
        var message = new TextBlock().Text(UiText.Get("startup.connectionRetry")).FontSize(15)
            .Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap).TextAlignment(TextAlignment.Center);
        var label = new TextBlock().Text(UiText.Get("common.retry")).FontSize(14).SemiBold().Foreground(Color.White);
        retryBusy = new BusyButtonContent(label).Initialize();
        retryConnection = TrackButtons.Action(retryBusy, () => connectionRetry?.TrySetResult(), TrackButtons.Glass, 44)
            .Width(180).CenterHorizontal();
        ((MaterialTrackButton)retryConnection).GlassAccent(TrackButtons.BlueGlassAccent, Color.White);
        ((MaterialTrackButton)retryConnection).UseGlassAccentStateLayer();
        var content = new StackPanel().Vertical().Spacing(20).MaxWidth(420)
            .Children(offlineIcon, new StackPanel().Vertical().Spacing(8).Children(heading, message), retryConnection);
        connectionNotice = new TransformDecorator { Child = content, IsVisible = false, IsHitTestVisible = false };
        return connectionNotice.CenterHorizontal().CenterVertical();
    }

    internal async Task WaitForConnectionRetryAsync(TimeSpan delay)
    {
        var token = Ui.Runtime.Lifetime.Token;
        await Ui.StartupView.StartupMinimumDisplay.WaitAsync(token);
        if (!connectionNotice.IsVisible) await RevealConnectionNoticeAsync();
        else await retryMinimumDisplay;
        token.ThrowIfCancellationRequested();

        var retry = connectionRetry = new(TaskCreationOptions.RunContinuationsAsynchronously);
        retryBusy.UpdateButton(retryConnection, available: true, busy: false);
        connectionNotice.IsHitTestVisible = true;
        retryConnection.Focus();
        void OnAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs args)
        {
            if (args.IsAvailable) retry.TrySetResult();
        }

        var subscribed = false;
        try
        {
            try
            {
                NetworkChange.NetworkAvailabilityChanged += OnAvailabilityChanged;
                subscribed = true;
            }
            catch (Exception error) when (error is NetworkInformationException or PlatformNotSupportedException or System.Net.Sockets.SocketException)
            {
                // Manual and timed retries also cover platforms without network notifications.
            }
            try { await retry.Task.WaitAsync(delay, token); }
            catch (TimeoutException) { }
        }
        finally
        {
            if (subscribed) NetworkChange.NetworkAvailabilityChanged -= OnAvailabilityChanged;
            connectionRetry = null;
        }

        token.ThrowIfCancellationRequested();
        retryBusy.UpdateButton(retryConnection, available: false, busy: true);
        // Start the request immediately. Keep very fast failures from flashing the spinner.
        retryMinimumDisplay = Task.Delay(400, token);
    }

    private async Task RevealConnectionNoticeAsync()
    {
        var ease = Easing.CubicBezier(.2, 0, 0, 1);
        var distance = Ui.PlayerControls.Expanded.Layout.ReduceMotion ? 0 : 14;
        connectionNotice.IsVisible = true;
        await AnimateStartupAsync(540, Easing.Linear, progress =>
        {
            Ui.StartupView.StartupBrand.Opacity = 1 - ease(Math.Min(1, progress / .42));
            var reveal = ease(Math.Clamp((progress - .30) / .70, 0, 1));
            connectionNotice.Opacity = reveal;
            connectionNotice.Transform = Matrix3x2.CreateTranslation(0, (float)(distance * (1 - reveal)));
        });
        Ui.StartupView.StartupSpinner.IsActive = false;
        Ui.StartupView.StartupBrand.IsVisible = false;
    }

    private async Task DismissConnectionNoticeAsync()
    {
        await retryMinimumDisplay;
        connectionNotice.IsHitTestVisible = false;
        await AnimateStartupAsync(260, Easing.CubicBezier(.4, 0, 1, 1),
            progress => connectionNotice.Opacity = 1 - progress);
        connectionNotice.IsVisible = false;
        retryBusy.UpdateButton(retryConnection, available: false, busy: false, snap: true);
        Ui.StartupView.StartupBrandLayer.IsVisible = false;
    }
}
