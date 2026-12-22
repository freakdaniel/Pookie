using Aprillz.MewUI;
using Aprillz.MewUI.Input;
using Aprillz.MewUI.Platform;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatMusicComposerAsync()
    {
        const string url = "https://soundcloud.com/fixture/another-track";
        var recognizer = _chat.Page.Composer.MusicEditor!;
        var draft = _chat.Page.Composer.Input.Text; var originalTrack = _playbackState.CurrentTrack?.Id; var originalGeneration = _playbackState.PlayGeneration;
        var text = url + "\nОгненный ваще";
        _chat.Page.Composer.Input.Focus(); _chat.Page.Composer.Input.SelectAll(); _chat.Page.Composer.Input.ReplaceSelection(text);
        await WaitForLikedLayoutAsync(() => recognizer.Count == 1 && recognizer.ChipBounds[0].Width > 50 && !_chat.Page.Composer.Surface.IsResizing &&
            _chat.Page.Music.Cache.ContainsKey(url) && _chat.Page.Composer.Links.TryGetValue(url, out var state) && !state.Loading);
        if (_chat.Page.Composer.Input.Text != text || _chat.Page.Data.Drafts.GetValueOrDefault(_chat.Page.Data.Recipient!.Id) != text || _chat.Page.Composer.Card.ActualHeight > 120)
            throw new InvalidOperationException("Recognizing a music link altered the draft or inflated the composer.");
        foreach (var position in new[] { url.Length, url.Length / 2, 0 })
        {
            _chat.Page.Composer.Input.Select(position, 0);
            ((ITextInputClient)_chat.Page.Composer.Input).HandleTextInput(new("рядом"));
            var expected = position == 0 ? "рядом " + text : url + " рядом\nОгненный ваще";
            if (_chat.Page.Composer.Input.Text != expected || recognizer.Count != 1)
                throw new InvalidOperationException("Typing beside or inside a recognized link changed its URL.");
            ((ITextInputClient)_chat.Page.Composer.Input).HandleTextInput(new("!"));
            if (recognizer.Count != 1 || !_chat.Page.Composer.Input.Text.Contains(url, StringComparison.Ordinal))
                throw new InvalidOperationException("Continuing to type beside a recognized link corrupted it.");
            _chat.Page.Composer.Input.SelectAll(); _chat.Page.Composer.Input.ReplaceSelection(text);
        }
        _chat.Page.Composer.Input.Select(10, 8);
        ((ITextInputClient)_chat.Page.Composer.Input).HandleTextInput(new("замена"));
        if (_chat.Page.Composer.Input.Text != "замена\nОгненный ваще" || recognizer.Count != 0)
            throw new InvalidOperationException("Replacing part of a recognized link left a broken URL.");
        _chat.Page.Composer.Input.Undo();
        if (_chat.Page.Composer.Input.Text != text || recognizer.Count != 1)
            throw new InvalidOperationException("Undo failed to restore the complete recognized link.");
        var oldRead = _chat.Page.Composer.ClipboardRead; var oldClipboard = _chat.Page.Composer.Input.ClipboardService;
        try
        {
            _chat.Page.Composer.ClipboardRead = _ => Task.FromResult<Platform.ChatClipboardData?>(null);
            _chat.Page.Composer.Input.ClipboardService = new MusicComposerClipboard("из буфера");
            _chat.Page.Composer.Input.Select(url.Length, 0); await _chat.Page.Composer.PasteAsync();
            if (_chat.Page.Composer.Input.Text != url + " из буфера\nОгненный ваще" || recognizer.Count != 1)
                throw new InvalidOperationException("Pasting beside a recognized link changed its URL.");
            _chat.Page.Composer.Input.Undo();
            if (_chat.Page.Composer.Input.Text != text) throw new InvalidOperationException("Pasting beside a link lost undo.");
            const string pendingUrl = "https://soundcloud.com/fixture/pending-track";
            (_chat.Page.Composer.Input.ClipboardService ?? throw new InvalidOperationException("Missing test clipboard.")).TrySetText(pendingUrl);
            _chat.Page.Composer.Input.SelectAll(); await _chat.Page.Composer.PasteAsync();
            ((ITextInputClient)_chat.Page.Composer.Input).HandleTextInput(new("сразу"));
            if (_chat.Page.Composer.Input.Text != pendingUrl + " сразу")
                throw new InvalidOperationException("Typing immediately after paste changed a link before metadata arrived.");
            _chat.Page.Composer.Input.SelectAll(); _chat.Page.Composer.Input.ReplaceSelection(text);
        }
        finally { _chat.Page.Composer.ClipboardRead = oldRead; _chat.Page.Composer.Input.ClipboardService = oldClipboard; }
        _chat.Page.Composer.Input.Select(url.Length, 0);
        var composition = (ITextCompositionClient)_chat.Page.Composer.Input;
        composition.HandleTextCompositionStart(new());
        composition.HandleTextCompositionUpdate(new("日本語"));
        composition.HandleTextCompositionEnd(new("日本語"));
        if (_chat.Page.Composer.Input.Text != url + " 日本語\nОгненный ваще" || recognizer.Count != 1)
            throw new InvalidOperationException("IME composition changed a recognized URL.");
        _chat.Page.Composer.Input.SelectAll(); _chat.Page.Composer.Input.ReplaceSelection(text);
        var remixUrl = url + "-remix";
        _chat.Page.Music.Remember(remixUrl, _chat.Page.Music.Cache[url] with { Title = "Fixture remix" });
        var similar = url + "\n" + remixUrl;
        _chat.Page.Composer.Input.SelectAll(); _chat.Page.Composer.Input.ReplaceSelection(similar);
        await WaitForLikedLayoutAsync(() => recognizer.Count == 2 && recognizer.ChipBounds.All(bounds => bounds.Width > 30));
        if (_chat.Page.Composer.Input.Text != similar) throw new InvalidOperationException("Similar music URLs overlapped in the composer.");
        _chat.Page.Composer.Input.SelectAll(); _chat.Page.Composer.Input.ReplaceSelection(text);
        _chat.Page.Composer.Input.Select(0, url.Length);
        if (_chat.Page.Composer.Input.SelectedText != url) throw new InvalidOperationException("The music chip changed the editor's source/clipboard selection.");
        _chat.Page.Composer.Input.CaretPosition = url.Length;
        _chat.Page.Composer.Input.Focus();
        var router = typeof(Window).Assembly.GetType("Aprillz.MewUI.Input.WindowInputRouter", throwOnError: true)!;
        router.GetMethod("KeyDown", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [Window, new KeyEventArgs(Key.Backspace, 0)]);
        if (_chat.Page.Composer.Input.Text != "\nОгненный ваще" || recognizer.Count != 0)
            throw new InvalidOperationException($"Backspace did not delete the complete link: text={_chat.Page.Composer.Input.Text}, chips={recognizer.Count}, caret={_chat.Page.Composer.Input.CaretPosition}, selection={_chat.Page.Composer.Input.SelectionLength}, focused={_chat.Page.Composer.Input.IsFocused}.");
        _chat.Page.Composer.Input.Undo();
        await WaitForLikedLayoutAsync(() => _chat.Page.Composer.Input.Text == text && recognizer.Count == 1 && recognizer.ChipBounds[0].Width > 50);
        _chat.Page.Composer.Input.Select(text.Length, 0);
        await WaitForLoginFrameAsync(); CaptureUiPreview("chats-composer-music-chip");
        var chip = recognizer.ChipBounds[0]; var point = new Point(chip.X + 12, chip.Y + chip.Height / 2);
        if (Math.Abs(_chat.Page.Composer.Input.GetCharRectInWindow(url.Length).X - chip.Right) > 3)
            throw new InvalidOperationException("The recognized link left part of its original URL visible after the title.");
        MoveActionPointer(point); PressActionPointer(point, true); PressActionPointer(point, false);
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Track && !_navigation.NavigationHistory[_pages.NavigationIndex].Pending);
        if (_playbackState.CurrentTrack?.Id != originalTrack || _playbackState.PlayGeneration != originalGeneration || _track.Details.State?.Track.Id != 101)
            throw new InvalidOperationException("Clicking the composer chip started playback or opened the wrong page.");
        await _navigation.PageCoordinator.MoveAsync(-1); _chat.Page.Session.PollTimer.Stop();
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Chats && _chat.Page.Composer.Input.Text == text && recognizer.Count == 1);
        await _chat.Page.Composer.SendAsync();
        // Durable persistence yields before POST. Navigation's older GET may
        // still own the thread; its queued refresh supplies the canonical row.
        await WaitForLikedLayoutAsync(() => !_chat.Page.Data.ThreadBusy && _chat.Page.Data.Messages.Any(message => message.SenderId == _identity.User!.Id && message.Body == text));
        if (!_chat.Page.Data.Messages.Any(message => message.SenderId == _identity.User!.Id && message.Body == text) || _chat.Page.Composer.Input.Text != "" ||
            _chat.Page.Data.Pending.ContainsKey(_chat.Page.Data.Recipient!.Id) || _chat.Page.Data.Outgoing.GetValueOrDefault(_chat.Page.Data.Recipient.Id)?.State == ChatDelivery.Failed)
            throw new InvalidOperationException($"The recognized link or caption was lost when sending the source message: enabled={_chat.Page.Composer.SendButton.IsEnabled}; sending={_chat.Page.Composer.Sending}; pending={_chat.Page.Data.Pending.Count}; input_length={_chat.Page.Composer.Input.Text.Length}; message_found={_chat.Page.Data.Messages.Any(message => message.SenderId == _identity.User!.Id && message.Body == text)}; outgoing={_chat.Page.Data.Outgoing.GetValueOrDefault(_chat.Page.Data.Recipient!.Id)?.State}; status={_chat.Page.ThreadStatus.Value}.");
        await VerifyChatLinkPreviewsAsync();
        _chat.Page.Composer.Input.Text = draft;
    }

    private sealed class MusicComposerClipboard(string value) : IClipboardService
    {
        public bool TrySetText(string text) { value = text; return true; }
        public bool TryGetText(out string text) { text = value; return true; }
    }
}
