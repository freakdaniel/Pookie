using System.Diagnostics;
using System.Text;
using Aprillz.MewUI.Controls;
using Pookie.App.Platform;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyTrackClipboardAsync(Button button, SoundCloudTrack track)
    {
        if (!OperatingSystem.IsLinux()) return;
        var previous = _shellControls.NativeClipboard;
        var previousWriter = _shellControls.WindowClipboard;
        var previousShareClipboard = _dialogsView.ShareDialog.Clipboard;
        var selection = "POOKIE_COPY_TEST_" + Guid.NewGuid().ToString("N");
        _shellControls.NativeClipboard = null;
        _shellControls.WindowClipboard = previousWriter!.ForSelection(null, selection);
        try
        {
            using var oldOwner = previousWriter.ForSelection(null, selection);
            oldOwner.TrySetText("Previous clipboard content");
            _dialogsView.ShareDialog.Clipboard = _shellControls.WindowClipboard;
            RouteWaveformClick(new(button.Bounds.X + button.ActualWidth / 2, button.Bounds.Y + button.ActualHeight / 2));
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.Dialog.IsOpen && !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Resizing &&
                _dialogsView.ShareDialog.Preview.Opacity == 1 && _dialogsView.ShareDialog.Copy.IsEnabled && _dialogsView.ShareDialog.LinkUri != null && _dialogsView.ShareDialog.Copy.ActualWidth > 0);
            RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.Copy));
            if (TooltipHints.TextFor(_dialogsView.ShareDialog.Copy) != "Скопировано") throw new InvalidOperationException("Share copy action was not invoked.");
            var start = new ProcessStartInfo(Environment.ProcessPath!)
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            if (Path.GetFileNameWithoutExtension(start.FileName) == "dotnet") start.ArgumentList.Add(typeof(MainWindow).Assembly.Location);
            start.Environment["GDK_BACKEND"] = "x11";
            start.ArgumentList.Add("--clipboard-read-fixture"); start.ArgumentList.Add(selection);
            using var reader = Process.Start(start)!;
            var output = await reader.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
            if (output != "CLIPBOARD_TEXT:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(track.PermalinkUrl!)))
                throw new InvalidOperationException($"Track copy did not reach another Linux application: {output}; {await reader.StandardError.ReadToEndAsync()}");
            await reader.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { _dialogsView.ShareDialog.Close(true); _dialogsView.ShareDialog.Clipboard = previousShareClipboard; _shellControls.WindowClipboard.Dispose(); _shellControls.WindowClipboard = previousWriter; _shellControls.NativeClipboard = previous; }
        Console.WriteLine("TRACK_COPY_OK: Share exports a SoundCloud URL to an external Linux process");
    }
}
