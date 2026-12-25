using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.App.Hosting;
using Pookie.Audio;

namespace Pookie.App;

internal sealed partial class StartupPresentation
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        PlayerControls PlayerControls,
        ShellControls ShellControls,
        PlaylistDialogState DialogsView,
        StartupControls StartupView,
        PlaylistDialogs Dialogs,
        AccountSession Account,
        PlayerPresentation Player,
        WindowHooks Hooks,
        Action<string, Action> OpenExternalUrl);

    private readonly Dependencies Ui;

    internal StartupPresentation(Dependencies dependencies) => Ui = dependencies;

    internal WidevineSetup? Widevine { get; private set; }
    private const int StartupCurtainSlideDurationMs = 760;
    internal Border StartupCurtain { get; private set; } = null!;
    internal PathShape StartupLogo { get; private set; } = null!;
    internal double StartupCurtainOffset { get; private set; } = -1;

    internal FrameworkElement StartupSplash()
    {
        StartupLogo = Icons.LogoMark(0, 0);
        StartupLogo.Opacity = 0;
        Ui.StartupView.StartupSpinner = new LoadingSpinner().Width(34).Height(34).IsActive(true).CenterHorizontal();
        Ui.StartupView.StartupSpinner.Opacity = 0;
        var logoSlot = new Border().Width(138).Height(130).CenterHorizontal().CenterVertical()
            .Child(StartupLogo.CenterHorizontal().CenterVertical());
        Ui.StartupView.StartupBrand = new StackPanel().Vertical().Spacing(22).CenterHorizontal().CenterVertical().Children(
            logoSlot, Ui.StartupView.StartupSpinner);
        StartupCurtain = new Border().Background(ShellAppearance.Surface).ClipToBounds();
        // Loader content belongs to the viewport, never to the moving curtain.
        Ui.StartupView.StartupBrandLayer = new Grid().Columns("*").Rows("*").Children(Ui.StartupView.StartupBrand,
            ConnectionRetryView().Margin(32),
            WidevineStartupFailureView().Bottom().Margin(32, 0, 32, 32));
        Ui.StartupView.Splash = new Grid().Columns("*").Rows("*").Children(StartupCurtain, Ui.StartupView.StartupBrandLayer);
        Ui.StartupView.Splash.SizeChanged += e =>
        {
            if (StartupCurtainOffset >= 0) StartupCurtain.Height = Math.Max(0, e.NewSize.Height - StartupCurtainOffset);
        };
        return Ui.StartupView.Splash;
    }

    internal void Configure(AppRunOptions options)
    {
        Widevine = options.RequireWidevineSetup ? options.WidevineSetupOverride ?? WidevineSetup.Default() : null;
    }

    internal void CloseWidevine()
    {
        if (Widevine != null)
        {
            WidevineDialog.Close(immediate: true);
            WidevineLicenseLinks.Dispose();
        }
    }
}
