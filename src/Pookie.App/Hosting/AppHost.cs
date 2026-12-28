using Pookie.Localization;
using Pookie.App.Diagnostics;
using Pookie.App.Messages;
using Aprillz.MewUI;
using Pookie.Logging;

namespace Pookie.App.Hosting;

internal static class AppHost
{
    internal static async Task RunAsync(AppRunOptions options, Action<MainWindow>? configureWindow = null)
    {
        StartupLog.Event("app.host-start");
        using var graphicsPreference = RenderAdapterPreference.Apply();
        // D3DCompile only needs the shader source. Start it while the UI thread
        // is registering fonts, before the loading screen needs any glass.
        if (OperatingSystem.IsWindows()) _ = Task.Run(() =>
        {
            GlassShader.Prepare();
            GlassRimRaster.Prepare();
            LiquidGlassLens.Prepare();
        });
        KlipyClient.LoadDevelopmentApiKey();
        MetalStorageCompatibility.Install();
        // Intel's Windows OpenGL presentation can stop updating after a driver
        // reset while input/audio remain alive. Use Direct2D for Windows.
#if POOKIE_LINUX
        X11Platform.Register(); MewVGX11Backend.Register();
#elif POOKIE_WINDOWS
        Win32Platform.Register(); Direct2DBackend.Register();
#elif POOKIE_MACOS
        MacOSPlatform.Register(); MewVGMacOSBackend.Register();
#else
        if (OperatingSystem.IsLinux()) { X11Platform.Register(); MewVGX11Backend.Register(); }
        else if (OperatingSystem.IsWindows()) { Win32Platform.Register(); Direct2DBackend.Register(); }
        else if (OperatingSystem.IsMacOS()) { MacOSPlatform.Register(); MewVGMacOSBackend.Register(); }
        else throw new PlatformNotSupportedException("Unsupported desktop platform.");
#endif
        ApplicationEmojiText.InstallCompatibility();

        Application.DispatcherUnhandledException += eventArgs =>
        {
            if (OperatingSystem.IsLinux()) LinuxFontLease.LogFailure(eventArgs.Exception.GetBaseException());
            AppLog.Failure("Pookie.UI", "Ошибка потока интерфейса", eventArgs.Exception);
            Environment.ExitCode = 1;
            Application.Shutdown();
            eventArgs.Handled = true;
        };
        // MewUI removes cached fonts on process-local release, including when
        // another ordinary instance or a different build is still running.
        var fontSuffix = OperatingSystem.IsLinux() ? $"-{Environment.ProcessId}" : "";
        using var fontStream = typeof(AppHost).Assembly.GetManifestResourceStream("Pookie.App.Assets.Fonts.GoogleSans.ttf")
            ?? throw new InvalidOperationException(UiText.Get("startup.font.googleSansMissing"));
        using var appFont = FontResources.Register(fontStream, ".ttf", "Google Sans" + fontSuffix);
        using var brandStream = typeof(AppHost).Assembly.GetManifestResourceStream("Pookie.App.Assets.Fonts.Bungee-Regular.ttf")
            ?? throw new InvalidOperationException(UiText.Get("startup.font.bungeeMissing"));
        using var brandFont = FontResources.Register(brandStream, ".ttf", "Bungee" + fontSuffix);
        using var appFace = LinuxFontLease.Acquire(appFont);
        using var brandFace = LinuxFontLease.Acquire(brandFont);
        ThemeManager.DefaultDarkSeed = ThemeSeed.DefaultDark with
        {
            WindowBackground = PopupAppearance.AppBackground,
            WindowText = Color.FromRgb(236, 236, 236),
            ControlBackground = PopupAppearance.AppBackground,
            ButtonFace = Color.FromRgb(43, 43, 43),
            ButtonDisabledBackground = Color.FromRgb(35, 35, 35)
        };
        ThemeManager.DefaultAccentColor = Color.FromRgb(180, 180, 180);
        ThemeManager.DefaultMetrics = ThemeMetrics.Default with { ControlCornerRadius = 10, FontFamily = appFont.FontFamily };
        using var native = StartupLog.Run("app.main-window-create", () => new MainWindow(options, brandFont.FontFamily));
        LiveGlassBackdrop.WarmWindow(native.Window);
        configureWindow?.Invoke(native);
        try { Application.Create().UseTheme(ThemeVariant.Dark).UseAccent(Color.FromRgb(180, 180, 180)).Run(native.Window); }
        finally
        {
            try { await native.FinishShutdownAsync().ConfigureAwait(false); }
            finally
            {
                AppLog.For("Pookie").Information("Приложение закрыто");
                Icons.ReleaseRasters();
                AppLog.Shutdown();
                native.CleanupIsolatedData();
            }
        }
    }
}
