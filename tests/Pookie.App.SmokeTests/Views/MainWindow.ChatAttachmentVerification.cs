using System.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;
using Pookie.App.Diagnostics;
using Pookie.App.Platform;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatAttachmentInputAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), "pookie входящее " + Guid.NewGuid().ToString("N") + ".png");
        using (var input = typeof(MainWindow).Assembly.GetManifestResourceStream("Pookie.TestFixtures.Media.chat-small.png")!)
        using (var output = File.Create(path)) input.CopyTo(output);
        var oldRead = _chat.Page.Composer.ClipboardRead; var oldClipboard = _chat.Page.Composer.Input.ClipboardService;
        try
        {
            _chat.Page.Composer.Input.Text = "Подпись остаётся";
            if (_chat.Page.Composer.Input.Padding.Left < 10) throw new InvalidOperationException("Composer text and placeholder need an inset.");
            Window.FocusManager.ClearFocus(); _chat.Page.Composer.RefreshSurface();
            var restingSurface = _chat.Page.Composer.Card.Background;
            _chat.Page.Composer.Input.Focus(); _chat.Page.Composer.RefreshSurface();
            if (_chat.Page.Composer.Card.BorderThickness != 0 || _chat.Page.Composer.Card.Background != restingSurface)
                throw new InvalidOperationException("Focusing the composer added an outline or changed its surface.");
            await _chat.Page.Composer.AddFilesAsync([path]);
            await _chat.Page.Composer.AddFilesAsync([path]);
            if (_chat.Page.Composer.AttachmentDraft.Files.Length != 1 || _chat.Page.Composer.Input.Text != "Подпись остаётся") throw new InvalidOperationException("Attachment imports duplicate paths or overwrite text.");
            await _chat.Page.Composer.AddFilesAsync([Path.GetTempPath()]);
            if (_chat.Page.Composer.AttachmentDraft.Files.Length != 1) throw new InvalidOperationException("A directory replaced valid attachments.");
            var excess = Enumerable.Range(0, 4).Select(i => path + i).ToArray();
            try
            {
                foreach (var file in excess) await File.WriteAllBytesAsync(file, [1]);
                await _chat.Page.Composer.AddFilesAsync(excess);
                if (_chat.Page.Composer.AttachmentDraft.Files.Length != 1 || !_chat.Page.ThreadStatus.Value.Contains("четырёх"))
                    throw new InvalidOperationException("Attachment count limit replaced the existing draft.");
                using (var large = new FileStream(excess[0], FileMode.Open)) large.SetLength(17 * 1024 * 1024);
                await _chat.Page.Composer.AddFilesAsync([excess[0]]);
                if (_chat.Page.Composer.AttachmentDraft.Files.Length != 1 || !_chat.Page.ThreadStatus.Value.Contains("16 МБ"))
                    throw new InvalidOperationException("Oversized attachment bypassed the limit.");
            }
            finally { foreach (var file in excess) File.Delete(file); }
            _chat.Page.Composer.ClearAttachments();
            _chat.Page.ThreadStatus.Value = "";
            await Task.Delay(120);

            var point = new Point(_chat.Page.Composer.Card.Bounds.X + _chat.Page.Composer.Card.ActualWidth / 2, _chat.Page.Composer.Card.Bounds.Y + 20);
            var data = new DataObject(); data.SetStorageItems([path]);
            var args = new DragEventArgs(data, point, point);
            var router = typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowDragDropRouter")!;
            router.GetMethod("OnExternalDragEnter")!.Invoke(null, [Window, args]);
            await WaitForLikedLayoutAsync(() => _chat.Page.Composer.Surface.Dragging);
            await Task.Delay(220);
            var hint = _chat.Page.Composer.Surface.DropHint;
            var hintChildren = ((StackPanel)hint.Child!).Children.OfType<FrameworkElement>().ToArray();
            if (hintChildren.Length != 2 || hintChildren[0].Bounds.Right >= hintChildren[1].Bounds.X ||
                hintChildren.Any(child => !_chat.Page.Composer.Surface.Bounds.Contains(child.Bounds)) ||
                Math.Abs(hintChildren[0].Bounds.Y + hintChildren[0].ActualHeight / 2 - hintChildren[1].Bounds.Y - hintChildren[1].ActualHeight / 2) > 1)
                throw new InvalidOperationException("Compact drop hint clipped its icon/text instead of arranging them side by side.");
            if (hint.Background.A != 0 || hint.BorderThickness != 0 || _chat.Page.Composer.Card.BorderThickness != 0 ||
                _chat.Page.Composer.Card.Background != Color.FromRgb(42,42,47))
                throw new InvalidOperationException("Drop feedback lost its dark glass surface or added a nested outline.");
            CaptureUiPreview("chats-composer-drag");
            router.GetMethod("OnExternalDragLeave")!.Invoke(null, [Window, new DragEventArgs(data, point, point)]);
            if (_chat.Page.Composer.Surface.Dragging) throw new InvalidOperationException("Leaving the composer retained drag feedback.");
            router.GetMethod("OnExternalDragEnter")!.Invoke(null, [Window, new DragEventArgs(data, point, point)]);
            point = new Point(_chat.Page.Composer.Card.Bounds.X + _chat.Page.Composer.Card.ActualWidth / 2, _chat.Page.Composer.Card.Bounds.Y + _chat.Page.Composer.Card.ActualHeight / 2);
            var drop = new DragEventArgs(data, point, point);
            router.GetMethod("OnExternalDrop")!.Invoke(null, [Window, drop]);
            await WaitForLikedLayoutAsync(() => _chat.Page.Composer.AttachmentDraft.Files.Length == 1 && !_chat.Page.Composer.Surface.Dragging && !_chat.Page.Composer.Importing);
            if (!drop.Accepted || !File.Exists(path)) throw new InvalidOperationException("Drop failed or moved the user's original file.");
            _chat.Page.Composer.ClearAttachments();

            _chat.Page.Composer.ClipboardRead = _ => Task.FromResult<ChatClipboardData?>(new([], File.ReadAllBytes(path)));
            await _chat.Page.Composer.PasteAsync(); var temporary = _chat.Page.Composer.AttachmentDraft.Files.Single();
            await WaitForLikedLayoutAsync(() => _chat.Page.Composer.AttachmentPreview.Source != null);
            await Task.Delay(220);
            CaptureUiPreview("chats-composer-pasted-image");
            if (_chat.Page.Composer.Card.Background.R > 100 || _chat.Page.Composer.Card.Background.G > 100 || _chat.Page.Composer.Card.Background.B > 100)
                throw new InvalidOperationException("Composer feedback must retain the neutral dark surface.");
            if (temporary == path || !File.Exists(temporary)) throw new InvalidOperationException("Clipboard image was not staged.");
            _chat.Page.Composer.ClearAttachments();
            if (File.Exists(temporary) || !File.Exists(path)) throw new InvalidOperationException("Clipboard staging cleanup touched the wrong file.");
            var delayed = new TaskCompletionSource<ChatClipboardData?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _chat.Page.Composer.ClipboardRead = _ => delayed.Task;
            var paste = _chat.Page.Composer.PasteAsync(); _chat.Page.Composer.ClearAttachments();
            delayed.SetResult(new([], File.ReadAllBytes(path))); await paste;
            if (_chat.Page.Composer.AttachmentDraft.Files.Length != 0) throw new InvalidOperationException("Cancelled paste attached stale clipboard data.");
            var switched = new TaskCompletionSource<ChatClipboardData?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _chat.Page.Composer.ClipboardRead = _ => switched.Task;
            paste = _chat.Page.Composer.PasteAsync();
            var currentRecipient = _chat.Page.Data.Recipient!;
            await _chat.Page.Data.SelectAsync(new() { Id = 91, Username = "Другой чат" });
            switched.SetResult(new([], File.ReadAllBytes(path))); await paste;
            if (_chat.Page.Composer.AttachmentDraft.Files.Length != 0) throw new InvalidOperationException("Clipboard media leaked into another conversation.");
            await _chat.Page.Data.SelectAsync(currentRecipient);

            if (OperatingSystem.IsLinux())
            {
                var selection = "POOKIE_CHAT_CLIPBOARD_" + Guid.NewGuid().ToString("N");
                var reader = GtkClipboardService.TryCreate(selection)!;
                using var clipboard = _shellControls.WindowClipboard!.ForSelection(reader, selection);
                _chat.Page.Composer.Input.ClipboardService = clipboard;
                _chat.Page.Composer.ClipboardRead = token => ChatClipboard.ReadAsync(token, selection);
                var list = path + ".uris";
                await File.WriteAllTextAsync(list, "copy\n" + new Uri(path).AbsoluteUri + "\n");
                try
                {
                    await WithChatClipboardFixtureAsync(selection, "image/png", path, async () =>
                    {
                        _chat.Page.Composer.Input.Focus();
                        var display = XOpenDisplay(0);
                        try { SendCharacter(display, 'v', 4); }
                        finally { XCloseDisplay(display); }
                        await WaitForLikedLayoutAsync(() => _chat.Page.Composer.AttachmentDraft.Files.Length == 1 && !_chat.Page.Composer.Importing && _chat.Page.Composer.AttachmentPreview.Source != null);
                        _chat.Page.Composer.ClearAttachments();
                    });
                    await WithChatClipboardFixtureAsync(selection, "x-special/gnome-copied-files", list, async () =>
                    { await _chat.Page.Composer.PasteAsync(); if (_chat.Page.Composer.AttachmentDraft.Files.Single() != path) throw new InvalidOperationException("Native file clipboard did not preserve the Unicode URI."); _chat.Page.Composer.ClearAttachments(); });
                    await WithChatClipboardFixtureAsync(selection, "UTF8_STRING", list, async () =>
                    {
                        _chat.Page.Composer.Input.Text = "До вставки"; _chat.Page.Composer.Input.SelectAll(); await _chat.Page.Composer.PasteAsync();
                        if (!_chat.Page.Composer.Input.Text.StartsWith("copy\n")) throw new InvalidOperationException("Plain-text paste failed.");
                        _chat.Page.Composer.Input.Undo(); if (_chat.Page.Composer.Input.Text != "До вставки") throw new InvalidOperationException("Text paste lost undo.");
                    });
                }
                finally { File.Delete(list); }
            }
        }
        finally { _chat.Page.Composer.ClipboardRead = oldRead; _chat.Page.Composer.Input.ClipboardService = oldClipboard; _chat.Page.Composer.ClearAttachments(); _chat.Page.Composer.Input.Text = ""; File.Delete(path); }
    }
    private async Task WithChatClipboardFixtureAsync(string selection, string format, string path, Func<Task> check)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(start.FileName) == "dotnet")
            start.ArgumentList.Add(typeof(MainWindow).Assembly.Location);
        foreach (var value in new[] { "--chat-clipboard-fixture", selection, format, path }) start.ArgumentList.Add(value);
        using var owner = Process.Start(start)!;
        try
        {
            if (await owner.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)) != "CLIPBOARD_READY")
                throw new InvalidOperationException("Rich clipboard fixture failed to start.");
            await check();
        }
        finally { await owner.StandardInput.WriteLineAsync(); await owner.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
    }
}
