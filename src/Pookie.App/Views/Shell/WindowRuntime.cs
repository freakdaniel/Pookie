using System.Net;
using Aprillz.MewUI;
using Pookie.App.Hosting;
using Pookie.App.Playback;
using Pookie.App.Storage;
using Pookie.Logging;
using Pookie.SoundCloud;
using Serilog.Events;

namespace Pookie.App;

internal sealed partial class WindowRuntime
{
    internal sealed record Dependencies(
        WindowAccount Identity,
        WindowNavigation Navigation,
        LibraryControls LibraryView,
        Action<string> ShowUserProfileError,
        DisconnectSoundCloudHandler DisconnectSoundCloudAsync,
        Func<bool> ChatsClosing);

    private readonly Dependencies Ui;

    internal WindowRuntime(Dependencies dependencies) => Ui = dependencies;

    internal Window Window { get; set; } = null!;

    internal bool Demo { get; private set; }
    internal bool IsolatedRun { get; private set; }
    internal bool RequireSignIn { get; private set; }
    internal ApplicationLifetime AppLifetime { get; private set; } = null!;
    internal CancellationTokenSource Lifetime => AppLifetime.Cancellation;
    internal HttpClient Http { get; private set; } = null!;
    internal SoundCloudWebClient Api { get; private set; } = null!;
    internal RegionalPlaybackPool? RegionalPlayback { get; private set; }
    internal bool IsDisposed => AppLifetime.Stopped;

    internal async void Run(Func<Task> action)
    {
        var startedBrowser = Ui.Identity.BrowserSession;
        var startedSession = Api?.Session;
        try { await action(); }
        catch (OperationCanceledException) { AppLog.For("Pookie.UI").Debug("Операция отменена"); }
        catch (SoundCloudException error) when (error.SessionRejected && Ui.Identity.SignedIn.Value)
        {
            if (IsDisposed || Ui.ChatsClosing() || Ui.Identity.BrowserSession != startedBrowser || Api?.Session != startedSession) return;
            AppLog.For("Pookie.Session").Warning("SoundCloud не подтвердил восстановление входа");
            try { await Ui.DisconnectSoundCloudAsync(forgetAccount: false); }
            catch (OperationCanceledException) when (IsDisposed || Lifetime.IsCancellationRequested)
            { AppLog.For("Pookie.Session").Debug("Отключение сессии отменено при закрытии"); }
            catch (Exception disconnectError)
            {
                AppLog.Failure("Pookie.Session", "Не удалось отключить сессию SoundCloud", disconnectError);
                if (!IsDisposed) Ui.Navigation.Status.Value = WindowFeedback.FriendlyError(disconnectError);
            }
        }
        catch (Exception error)
        {
            AppLog.Failure("Pookie.UI", "Операция не выполнена", error,
                error is SoundCloudException or HttpRequestException ? LogEventLevel.Warning : LogEventLevel.Error,
                (error as SoundCloudException)?.StatusCode);
            if (!IsDisposed)
            {
                Ui.Navigation.Status.Value = WindowFeedback.FriendlyError(error);
                if (Ui.Navigation.CurrentPage.Value == Page.LibraryTracks) Ui.LibraryView.State.LikesError.Value = Ui.Navigation.Status.Value;
                else if (NavigationRoute.IsCollectionPage(Ui.Navigation.CurrentPage.Value)) Ui.LibraryView.State.Status.Value = Ui.Navigation.Status.Value;
                else if (Ui.Navigation.CurrentPage.Value == Page.UserProfile) Ui.ShowUserProfileError(Ui.Navigation.Status.Value);
            }
        }
    }

    internal void RunSync(Action action)
    {
        try { action(); }
        catch (Exception error) { AppLog.Failure("Pookie.UI", "Операция не выполнена", error); Ui.Navigation.Status.Value = WindowFeedback.FriendlyError(error); }
    }

    internal AppDataPaths DataPaths { get; private set; } = null!;
    internal ImageDiskCache ImageDiskCache { get; private set; } = null!;

    internal void Configure(AppRunOptions options)
    {
        Demo = options.Preview;
        RequireSignIn = options.RequireSignIn;
        IsolatedRun = options.IsolatedData || Demo;
    }

    internal void Start()
    {
        AppLifetime = new(IsolatedRun);
        AppLifetime.InitializeRuntime();
        DataPaths = AppLifetime.Paths;
    }

    internal void OpenImageCache()
    {
        ImageDiskCache = new ImageDiskCache(DataPaths);
        _ = Task.Run(() =>
        {
            try { ImageDiskCache.Prune(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                AppLog.Failure("Pookie.Storage", "Не удалось очистить кеш обложек", error, LogEventLevel.Debug);
            }
        });
    }

    internal void CreateHttpClient()
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli };
        if (Environment.GetEnvironmentVariable("POOKIE_PROXY") is { Length: > 0 } proxy) handler.Proxy = new WebProxy(proxy);
        Http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
    }

    internal void CreateApi()
    {
        Api = new(Http) { RequireSessionTransport = true, GoPlusCacheDirectory = IsolatedRun ? null : DataPaths.Cache };
    }

    internal void StartRegionalPlayback(AppRunOptions options)
    {
        RegionalPlayback = RegionalPlaybackPool.FromEnvironment(enabledByDefault: !IsolatedRun,
            cacheDirectory: !IsolatedRun && options.AudioEnabled ? DataPaths.Cache : null);
        if (RegionalPlayback != null)
        {
            Api.RegionalGoPlusLookup = RegionalPlayback.CheckGoPlusAsync;
            Api.RegionalProfileLookup = RegionalPlayback.GetProfilePageAsync;
        }
        if (!IsolatedRun && options.AudioEnabled && RegionalPlayback != null)
            _ = Task.Run(() => RegionalPlayback.VideoSearch.MonitorAsync(Http, DataPaths.Cache));
    }

    internal void DisposeNetwork()
    {
        RegionalPlayback?.Dispose();
        Http.Dispose();
    }
}
