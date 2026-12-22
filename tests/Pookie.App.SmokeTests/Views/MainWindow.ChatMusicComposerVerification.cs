using Aprillz.MewUI;
using Aprillz.MewUI.Input;
using Aprillz.MewUI.Platform;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatMusicComposerAsync()
    {
        const string url = "https://soundcloud.com/fixture/another-track";
        var recognizer = chats.Composer.MusicEditor!;
        var draft = chats.Composer.Input.Text; var originalTrack = current?.Id; var originalGeneration = playGeneration;
        var text = url + "\nОгненный ваще";
        chats.Composer.Input.Focus(); chats.Composer.Input.SelectAll(); chats.Composer.Input.ReplaceSelection(text);
        await WaitForLikedLayoutAsync(() => recognizer.Count == 1 && recognizer.ChipBounds[0].Width > 50 && !chats.Composer.Surface.IsResizing &&
            chats.Music.Cache.ContainsKey(url) && chats.Composer.Links.TryGetValue(url, out var state) && !state.Loading);
        if (chats.Composer.Input.Text != text || chats.Data.Drafts.GetValueOrDefault(chats.Data.Recipient!.Id) != text || chats.Composer.Card.ActualHeight > 120)
            throw new InvalidOperationException("Recognizing a music link altered the draft or inflated the composer.");
        foreach (var position in new[] { url.Length, url.Length / 2, 0 })
        {
            chats.Composer.Input.Select(position, 0);
            ((ITextInputClient)chats.Composer.Input).HandleTextInput(new("рядом"));
            var expected = position == 0 ? "рядом " + text : url + " рядом\nОгненный ваще";
            if (chats.Composer.Input.Text != expected || recognizer.Count != 1)
                throw new InvalidOperationException("Typing beside or inside a recognized link changed its URL.");
            ((ITextInputClient)chats.Composer.Input).HandleTextInput(new("!"));
            if (recognizer.Count != 1 || !chats.Composer.Input.Text.Contains(url, StringComparison.Ordinal))
                throw new InvalidOperationException("Continuing to type beside a recognized link corrupted it.");
            chats.Composer.Input.SelectAll(); chats.Composer.Input.ReplaceSelection(text);
        }
        chats.Composer.Input.Select(10, 8);
        ((ITextInputClient)chats.Composer.Input).HandleTextInput(new("замена"));
        if (chats.Composer.Input.Text != "замена\nОгненный ваще" || recognizer.Count != 0)
            throw new InvalidOperationException("Replacing part of a recognized link left a broken URL.");
        chats.Composer.Input.Undo();
        if (chats.Composer.Input.Text != text || recognizer.Count != 1)
            throw new InvalidOperationException("Undo failed to restore the complete recognized link.");
        var oldRead = chats.Composer.ClipboardRead; var oldClipboard = chats.Composer.Input.ClipboardService;
        try
        {
            chats.Composer.ClipboardRead = _ => Task.FromResult<Platform.ChatClipboardData?>(null);
            chats.Composer.Input.ClipboardService = new MusicComposerClipboard("из буфера");
            chats.Composer.Input.Select(url.Length, 0); await chats.Composer.PasteAsync();
            if (chats.Composer.Input.Text != url + " из буфера\nОгненный ваще" || recognizer.Count != 1)
                throw new InvalidOperationException("Pasting beside a recognized link changed its URL.");
            chats.Composer.Input.Undo();
            if (chats.Composer.Input.Text != text) throw new InvalidOperationException("Pasting beside a link lost undo.");
            const string pendingUrl = "https://soundcloud.com/fixture/pending-track";
            chats.Composer.Input.ClipboardService.TrySetText(pendingUrl);
            chats.Composer.Input.SelectAll(); await chats.Composer.PasteAsync();
            ((ITextInputClient)chats.Composer.Input).HandleTextInput(new("сразу"));
            if (chats.Composer.Input.Text != pendingUrl + " сразу")
                throw new InvalidOperationException("Typing immediately after paste changed a link before metadata arrived.");
            chats.Composer.Input.SelectAll(); chats.Composer.Input.ReplaceSelection(text);
        }
        finally { chats.Composer.ClipboardRead = oldRead; chats.Composer.Input.ClipboardService = oldClipboard; }
        chats.Composer.Input.Select(url.Length, 0);
        var composition = (ITextCompositionClient)chats.Composer.Input;
        composition.HandleTextCompositionStart(new());
        composition.HandleTextCompositionUpdate(new("日本語"));
        composition.HandleTextCompositionEnd(new("日本語"));
        if (chats.Composer.Input.Text != url + " 日本語\nОгненный ваще" || recognizer.Count != 1)
            throw new InvalidOperationException("IME composition changed a recognized URL.");
        chats.Composer.Input.SelectAll(); chats.Composer.Input.ReplaceSelection(text);
        var remixUrl = url + "-remix";
        chats.Music.Remember(remixUrl, chats.Music.Cache[url] with { Title = "Fixture remix" });
        var similar = url + "\n" + remixUrl;
        chats.Composer.Input.SelectAll(); chats.Composer.Input.ReplaceSelection(similar);
        await WaitForLikedLayoutAsync(() => recognizer.Count == 2 && recognizer.ChipBounds.All(bounds => bounds.Width > 30));
        if (chats.Composer.Input.Text != similar) throw new InvalidOperationException("Similar music URLs overlapped in the composer.");
        chats.Composer.Input.SelectAll(); chats.Composer.Input.ReplaceSelection(text);
        chats.Composer.Input.Select(0, url.Length);
        if (chats.Composer.Input.SelectedText != url) throw new InvalidOperationException("The music chip changed the editor's source/clipboard selection.");
        chats.Composer.Input.CaretPosition = url.Length;
        chats.Composer.Input.Focus();
        var router = typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowInputRouter", throwOnError: true)!;
        router.GetMethod("KeyDown", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [Window, new KeyEventArgs(Key.Backspace, 0)]);
        if (chats.Composer.Input.Text != "\nОгненный ваще" || recognizer.Count != 0)
            throw new InvalidOperationException($"Backspace did not delete the complete link: text={chats.Composer.Input.Text}, chips={recognizer.Count}, caret={chats.Composer.Input.CaretPosition}, selection={chats.Composer.Input.SelectionLength}, focused={chats.Composer.Input.IsFocused}.");
        chats.Composer.Input.Undo();
        await WaitForLikedLayoutAsync(() => chats.Composer.Input.Text == text && recognizer.Count == 1 && recognizer.ChipBounds[0].Width > 50);
        chats.Composer.Input.Select(text.Length, 0);
        await WaitForLoginFrameAsync(); CaptureUiPreview("chats-composer-music-chip");
        var chip = recognizer.ChipBounds[0]; var point = new Point(chip.X + 12, chip.Y + chip.Height / 2);
        if (Math.Abs(chats.Composer.Input.GetCharRectInWindow(url.Length).X - chip.Right) > 3)
            throw new InvalidOperationException("The recognized link left part of its original URL visible after the title.");
        MoveActionPointer(point); PressActionPointer(point, true); PressActionPointer(point, false);
        await WaitForLikedLayoutAsync(() => page.Value == Page.Track && !navigationHistory[navigationIndex].Pending);
        if (current?.Id != originalTrack || playGeneration != originalGeneration || trackDetails.State?.Track.Id != 101)
            throw new InvalidOperationException("Clicking the composer chip started playback or opened the wrong page.");
        await pageCoordinator.MoveAsync(-1); chats.PollTimer.Stop();
        await WaitForLikedLayoutAsync(() => page.Value == Page.Chats && chats.Composer.Input.Text == text && recognizer.Count == 1);
        await chats.Composer.SendAsync();
        // Durable persistence yields before POST. Navigation's older GET may
        // still own the thread; its queued refresh supplies the canonical row.
        await WaitForLikedLayoutAsync(() => !chats.Data.ThreadBusy && chats.Data.Messages.Any(message => message.SenderId == me!.Id && message.Body == text));
        if (!chats.Data.Messages.Any(message => message.SenderId == me!.Id && message.Body == text) || chats.Composer.Input.Text != "" ||
            chats.Data.Pending.ContainsKey(chats.Data.Recipient!.Id) || chats.Data.Outgoing.GetValueOrDefault(chats.Data.Recipient.Id)?.State == ChatDelivery.Failed)
            throw new InvalidOperationException($"The recognized link or caption was lost when sending the source message: enabled={chats.Composer.SendButton.IsEnabled}; sending={chats.Composer.Sending}; pending={chats.Data.Pending.Count}; input_length={chats.Composer.Input.Text.Length}; message_found={chats.Data.Messages.Any(message => message.SenderId == me!.Id && message.Body == text)}; outgoing={chats.Data.Outgoing.GetValueOrDefault(chats.Data.Recipient!.Id)?.State}; status={chats.ThreadStatus.Value}.");
        await VerifyChatLinkPreviewsAsync();
        chats.Composer.Input.Text = draft;
    }

    private sealed class MusicComposerClipboard(string value) : IClipboardService
    {
        public bool TrySetText(string text) { value = text; return true; }
        public bool TryGetText(out string text) { text = value; return true; }
    }
}
