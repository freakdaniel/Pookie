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
        var oldRead = chats.Composer.ClipboardRead; var oldClipboard = chats.Composer.Input.ClipboardService;
        try
        {
            chats.Composer.Input.Text = "Подпись остаётся";
            if (chats.Composer.Input.Padding.Left < 10) throw new InvalidOperationException("Composer text and placeholder need an inset.");
            Window.FocusManager.ClearFocus(); chats.Composer.RefreshSurface();
            var restingSurface = chats.Composer.Card.Background;
            chats.Composer.Input.Focus(); chats.Composer.RefreshSurface();
            if (chats.Composer.Card.BorderThickness != 0 || chats.Composer.Card.Background != restingSurface)
                throw new InvalidOperationException("Focusing the composer added an outline or changed its surface.");
            await chats.Composer.AddFilesAsync([path]);
            await chats.Composer.AddFilesAsync([path]);
            if (chats.Composer.AttachmentDraft.Files.Length != 1 || chats.Composer.Input.Text != "Подпись остаётся") throw new InvalidOperationException("Attachment imports duplicate paths or overwrite text.");
            await chats.Composer.AddFilesAsync([Path.GetTempPath()]);
            if (chats.Composer.AttachmentDraft.Files.Length != 1) throw new InvalidOperationException("A directory replaced valid attachments.");
            var excess = Enumerable.Range(0, 4).Select(i => path + i).ToArray();
            try
            {
                foreach (var file in excess) await File.WriteAllBytesAsync(file, [1]);
                await chats.Composer.AddFilesAsync(excess);
                if (chats.Composer.AttachmentDraft.Files.Length != 1 || !chats.ThreadStatus.Value.Contains("четырёх"))
                    throw new InvalidOperationException("Attachment count limit replaced the existing draft.");
                using (var large = new FileStream(excess[0], FileMode.Open)) large.SetLength(17 * 1024 * 1024);
                await chats.Composer.AddFilesAsync([excess[0]]);
                if (chats.Composer.AttachmentDraft.Files.Length != 1 || !chats.ThreadStatus.Value.Contains("16 МБ"))
                    throw new InvalidOperationException("Oversized attachment bypassed the limit.");
            }
            finally { foreach (var file in excess) File.Delete(file); }
            chats.Composer.ClearAttachments();
            chats.ThreadStatus.Value = "";
            await Task.Delay(120);

            var point = new Point(chats.Composer.Card.Bounds.X + chats.Composer.Card.ActualWidth / 2, chats.Composer.Card.Bounds.Y + 20);
            var data = new DataObject(); data.SetStorageItems([path]);
            var args = new DragEventArgs(data, point, point);
            var router = typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowDragDropRouter")!;
            router.GetMethod("OnExternalDragEnter")!.Invoke(null, [Window, args]);
            await WaitForLikedLayoutAsync(() => chats.Composer.Surface.Dragging);
            await Task.Delay(220);
            var hint = chats.Composer.Surface.DropHint;
            var hintChildren = ((StackPanel)hint.Child!).Children.OfType<FrameworkElement>().ToArray();
            if (hintChildren.Length != 2 || hintChildren[0].Bounds.Right >= hintChildren[1].Bounds.X ||
                hintChildren.Any(child => !chats.Composer.Surface.Bounds.Contains(child.Bounds)) ||
                Math.Abs(hintChildren[0].Bounds.Y + hintChildren[0].ActualHeight / 2 - hintChildren[1].Bounds.Y - hintChildren[1].ActualHeight / 2) > 1)
                throw new InvalidOperationException("Compact drop hint clipped its icon/text instead of arranging them side by side.");
            if (hint.Background.A != 0 || hint.BorderThickness != 0 || chats.Composer.Card.BorderThickness != 0 ||
                chats.Composer.Card.Background != Color.FromRgb(42,42,47))
                throw new InvalidOperationException("Drop feedback lost its dark glass surface or added a nested outline.");
            CaptureUiPreview("chats-composer-drag");
            router.GetMethod("OnExternalDragLeave")!.Invoke(null, [Window, new DragEventArgs(data, point, point)]);
            if (chats.Composer.Surface.Dragging) throw new InvalidOperationException("Leaving the composer retained drag feedback.");
            router.GetMethod("OnExternalDragEnter")!.Invoke(null, [Window, new DragEventArgs(data, point, point)]);
            point = new Point(chats.Composer.Card.Bounds.X + chats.Composer.Card.ActualWidth / 2, chats.Composer.Card.Bounds.Y + chats.Composer.Card.ActualHeight / 2);
            var drop = new DragEventArgs(data, point, point);
            router.GetMethod("OnExternalDrop")!.Invoke(null, [Window, drop]);
            await WaitForLikedLayoutAsync(() => chats.Composer.AttachmentDraft.Files.Length == 1 && !chats.Composer.Surface.Dragging && !chats.Composer.Importing);
            if (!drop.Accepted || !File.Exists(path)) throw new InvalidOperationException("Drop failed or moved the user's original file.");
            chats.Composer.ClearAttachments();

            chats.Composer.ClipboardRead = _ => Task.FromResult<ChatClipboardData?>(new([], File.ReadAllBytes(path)));
            await chats.Composer.PasteAsync(); var temporary = chats.Composer.AttachmentDraft.Files.Single();
            await WaitForLikedLayoutAsync(() => chats.Composer.AttachmentPreview.Source != null);
            await Task.Delay(220);
            CaptureUiPreview("chats-composer-pasted-image");
            if (chats.Composer.Card.Background.R > 100 || chats.Composer.Card.Background.G > 100 || chats.Composer.Card.Background.B > 100)
                throw new InvalidOperationException("Composer feedback must retain the neutral dark surface.");
            if (temporary == path || !File.Exists(temporary)) throw new InvalidOperationException("Clipboard image was not staged.");
            chats.Composer.ClearAttachments();
            if (File.Exists(temporary) || !File.Exists(path)) throw new InvalidOperationException("Clipboard staging cleanup touched the wrong file.");
            var delayed = new TaskCompletionSource<ChatClipboardData?>(TaskCreationOptions.RunContinuationsAsynchronously);
            chats.Composer.ClipboardRead = _ => delayed.Task;
            var paste = chats.Composer.PasteAsync(); chats.Composer.ClearAttachments();
            delayed.SetResult(new([], File.ReadAllBytes(path))); await paste;
            if (chats.Composer.AttachmentDraft.Files.Length != 0) throw new InvalidOperationException("Cancelled paste attached stale clipboard data.");
            var switched = new TaskCompletionSource<ChatClipboardData?>(TaskCreationOptions.RunContinuationsAsynchronously);
            chats.Composer.ClipboardRead = _ => switched.Task;
            paste = chats.Composer.PasteAsync();
            var currentRecipient = chats.Data.Recipient!;
            await chats.Data.SelectAsync(new() { Id = 91, Username = "Другой чат" });
            switched.SetResult(new([], File.ReadAllBytes(path))); await paste;
            if (chats.Composer.AttachmentDraft.Files.Length != 0) throw new InvalidOperationException("Clipboard media leaked into another conversation.");
            await chats.Data.SelectAsync(currentRecipient);

            if (OperatingSystem.IsLinux())
            {
                var selection = "POOKIE_CHAT_CLIPBOARD_" + Guid.NewGuid().ToString("N");
                var reader = GtkClipboardService.TryCreate(selection)!;
                using var clipboard = windowClipboard!.ForSelection(reader, selection);
                chats.Composer.Input.ClipboardService = clipboard;
                chats.Composer.ClipboardRead = token => ChatClipboard.ReadAsync(token, selection);
                var list = path + ".uris";
                await File.WriteAllTextAsync(list, "copy\n" + new Uri(path).AbsoluteUri + "\n");
                try
                {
                    await WithChatClipboardFixtureAsync(selection, "image/png", path, async () =>
                    {
                        chats.Composer.Input.Focus();
                        var display = XOpenDisplay(0);
                        try { SendCharacter(display, 'v', 4); }
                        finally { XCloseDisplay(display); }
                        await WaitForLikedLayoutAsync(() => chats.Composer.AttachmentDraft.Files.Length == 1 && !chats.Composer.Importing && chats.Composer.AttachmentPreview.Source != null);
                        chats.Composer.ClearAttachments();
                    });
                    await WithChatClipboardFixtureAsync(selection, "x-special/gnome-copied-files", list, async () =>
                    { await chats.Composer.PasteAsync(); if (chats.Composer.AttachmentDraft.Files.Single() != path) throw new InvalidOperationException("Native file clipboard did not preserve the Unicode URI."); chats.Composer.ClearAttachments(); });
                    await WithChatClipboardFixtureAsync(selection, "UTF8_STRING", list, async () =>
                    {
                        chats.Composer.Input.Text = "До вставки"; chats.Composer.Input.SelectAll(); await chats.Composer.PasteAsync();
                        if (!chats.Composer.Input.Text.StartsWith("copy\n")) throw new InvalidOperationException("Plain-text paste failed.");
                        chats.Composer.Input.Undo(); if (chats.Composer.Input.Text != "До вставки") throw new InvalidOperationException("Text paste lost undo.");
                    });
                }
                finally { File.Delete(list); }
            }
        }
        finally { chats.Composer.ClipboardRead = oldRead; chats.Composer.Input.ClipboardService = oldClipboard; chats.Composer.ClearAttachments(); chats.Composer.Input.Text = ""; File.Delete(path); }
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
