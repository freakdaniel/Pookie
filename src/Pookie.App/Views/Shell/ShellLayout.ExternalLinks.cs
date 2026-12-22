using Pookie.App.Platform;

namespace Pookie.App;

internal sealed partial class ShellLayout
{
    internal void OpenExternalUrl(string url, Action failed) => Ui.Runtime.Run(async () =>
    {
        try { await ExternalBrowser.OpenAsync(url, Ui.Runtime.Lifetime.Token); }
        catch (OperationCanceledException) when (Ui.Runtime.Lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            if (!Ui.Runtime.IsDisposed) failed();
            Pookie.Logging.AppLog.Failure("Pookie.Links", "Не удалось открыть ссылку в системном браузере", error);
        }
    });
}
