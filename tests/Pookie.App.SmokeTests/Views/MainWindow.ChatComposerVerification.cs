using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatComposerLayoutAsync()
    {
        var draft = _chat.Page.Composer.Input.Text;
        _chat.Page.Composer.Input.Text = "";
        await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && _chat.Page.Composer.Card.ActualHeight <= 57);
        var compact = _chat.Page.Composer.Card.ActualHeight;
        var textInset = _chat.Page.Composer.Input.TextViewportBounds.Y - _chat.Page.Composer.Layout.Bounds.Y;
        var bottom = _chat.Page.Composer.Card.Bounds.Bottom;
        var viewer = (ScrollViewer)_chat.Page.Messages.Control.FindVisualChild<ScrollViewer>()!;
        _chat.Page.Scroll.RequestBottom(); await WaitForLikedLayoutAsync(() => !_chat.Page.Scroll.State.ToBottom);
        CaptureUiPreview("chats-composer-compact");
        var samples = new List<double>();
        var insets = new List<double>();
        var textInsets = new List<double>();
        var textOrigins = new List<double>();
        void Paint()
        {
            samples.Add(_chat.Page.Composer.Card.ActualHeight);
            textInsets.Add(_chat.Page.Composer.Input.TextViewportBounds.Y - _chat.Page.Composer.Layout.Bounds.Y);
            textOrigins.Add(_chat.Page.Composer.Input.TextViewportBounds.Y - _chat.Page.Composer.Input.VerticalOffset - _chat.Page.Composer.Layout.Bounds.Y);
            var last = _chat.Page.Messages.Rows.FirstOrDefault(row => row.Bound && row.Message?.Id == _chat.Page.Messages.Items.Last().Id);
            if (last != null) insets.Add(viewer.Bounds.Bottom - last.Root.Bounds.Bottom);
        }
        Window.FrameRendered += Paint;
        var wrapText = new string('1', (int)(_chat.Page.Composer.Input.ActualWidth / 7) * 3);
        _chat.Page.Composer.Input.Text = wrapText; _chat.Page.Composer.Input.CaretPosition = wrapText.Length;
        try { await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && _chat.Page.Composer.Card.ActualHeight > compact + 10); }
        finally { Window.FrameRendered -= Paint; }
        var expanded = _chat.Page.Composer.Card.ActualHeight;
        if (!samples.Any(height => height > compact + 1 && height < expanded - 1) ||
            Math.Abs(_chat.Page.Composer.Card.Bounds.Bottom - bottom) > 1 || insets.Count == 0 || insets.Max() - insets.Min() > 1 ||
            textInsets.Any(inset => Math.Abs(inset - textInset) > .5))
            throw new InvalidOperationException($"Wrapped input did not grow smoothly upwards while keeping the thread anchored: compact={compact}, expanded={expanded}, bottom={bottom}->{_chat.Page.Composer.Card.Bounds.Bottom}, samples={string.Join(',', samples.Select(value => Math.Round(value, 1)))}, insets={string.Join(',', insets.Select(value => Math.Round(value, 1)))}, text={textInset}:{string.Join(',', textInsets)}");
        if (Math.Abs(_chat.Page.Composer.AttachButton.Bounds.Bottom - _chat.Page.Composer.SendButton.Bounds.Bottom) > 1 || Math.Abs(_chat.Page.Composer.EmojiButton.Bounds.Bottom - _chat.Page.Composer.SendButton.Bounds.Bottom) > 1)
            throw new InvalidOperationException("Composer action buttons left the bottom row.");
        CaptureUiPreview("chats-composer-wrapped");
        _chat.Page.Composer.Input.Text = string.Join('\n', Enumerable.Repeat(new string('1', 40), 40));
        _chat.Page.Composer.Input.CaretPosition = _chat.Page.Composer.Input.Text.Length;
        await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && _chat.Page.Composer.Input.VerticalOffset > 1 && _chat.Page.Composer.Layout.FadeOpacity > .95);
        if (_chat.Page.Composer.Card.ActualHeight > 261 || _chat.Page.Composer.Card.ActualHeight < expanded || _chat.Page.Composer.Input.GetCharRectInWindow(_chat.Page.Composer.Input.CaretPosition).Bottom > _chat.Page.Composer.Input.TextViewportBounds.Bottom + 1)
            throw new InvalidOperationException("Maximum composer height or caret visibility is incorrect.");
        VisualTree.Visit(_chat.Page.Composer.Input, child =>
        {
            if (child is ScrollBar bar && (bar.Opacity != 0 || bar.IsHitTestVisible))
                throw new InvalidOperationException("Composer exposed an internal scrollbar.");
        });
        if (_chat.Page.Composer.Input.HitTest(new Point(_chat.Page.Composer.Input.Bounds.Right - 2, _chat.Page.Composer.Input.Bounds.Y + _chat.Page.Composer.Input.ActualHeight / 2)) != _chat.Page.Composer.Input)
            throw new InvalidOperationException("An invisible scrollbar intercepted the editor's right edge.");
        CaptureUiPreview("chats-composer-maximum");
        _chat.Page.Composer.Input.CaretPosition = 0;
        await WaitForLikedLayoutAsync(() => _chat.Page.Composer.Layout.FadeOpacity < .05);
        samples.Clear(); textInsets.Clear(); Window.FrameRendered += Paint;
        _chat.Page.Composer.Input.Text = "";
        try { await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && Math.Abs(_chat.Page.Composer.Card.ActualHeight - compact) < 1); }
        finally { Window.FrameRendered -= Paint; }
        if (!samples.Any(height => height > compact + 1 && height < expanded - 1) || textInsets.Any(inset => Math.Abs(inset - textInset) > .5))
            throw new InvalidOperationException("Clearing the draft snapped the composer height.");
        foreach (var singleLine in new[] { "", "Одна строка" })
        {
            _chat.Page.Composer.Input.Text = singleLine; _chat.Page.Composer.Input.CaretPosition = singleLine.Length;
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing);
            if (_chat.Page.Composer.SendButton.Content is not FrameworkElement glyph || Math.Abs(glyph.Bounds.X + glyph.ActualWidth / 2 - _chat.Page.Composer.SendButton.Bounds.X - _chat.Page.Composer.SendButton.ActualWidth / 2) > .6 ||
                Math.Abs(glyph.Bounds.Y + glyph.ActualHeight / 2 - _chat.Page.Composer.SendButton.Bounds.Y - _chat.Page.Composer.SendButton.ActualHeight / 2) > .6)
                throw new InvalidOperationException("Send/microphone icon is not centered after switching composer state.");
            _chat.Page.Composer.Input.ReplaceSelection("\n");
            await WaitForLikedLayoutAsync(() => _chat.Page.Composer.Surface.IsResizing && _chat.Page.Composer.Card.ActualHeight > compact + 2);
            samples.Clear(); textInsets.Clear(); textOrigins.Clear(); Window.FrameRendered += Paint;
            _chat.Page.Composer.Input.Undo();
            if (singleLine.Length == 0) Window.FocusManager.ClearFocus();
            try
            {
                await WaitForLoginFrameAsync();
                await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && Math.Abs(_chat.Page.Composer.Card.ActualHeight - compact) < 1);
                await WaitForLoginFrameAsync();
            }
            finally { Window.FrameRendered -= Paint; }
            if (_chat.Page.Composer.Input.Text != singleLine || textInsets.Count < 2 || textInsets.Any(inset => Math.Abs(inset - textInset) > .5) ||
                textOrigins.Any(origin => Math.Abs(origin - textInset) > .5))
                throw new InvalidOperationException("Quickly undoing a newline made the single-line text/placeholder recenter abruptly.");
        }
        _chat.Page.Composer.Input.Text = draft;
        await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing);
    }
    private async Task VerifyChatPastePresentationAsync()
    {
        var previousRead = _chat.Page.Composer.ClipboardRead; var previousClipboard = _chat.Page.Composer.Input.ClipboardService;
        var draft = _chat.Page.Composer.Input.Text;
        try
        {
            _chat.Page.Composer.Input.Text = "До вставки "; _chat.Page.Composer.Input.CaretPosition = _chat.Page.Composer.Input.Text.Length; _chat.Page.Composer.Input.Focus();
            _chat.Page.Composer.Input.ClipboardService = new MusicComposerClipboard("текст 👨‍👩‍👧‍👦");
            var ready = new TaskCompletionSource<Platform.ChatClipboardData?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _chat.Page.Composer.ClipboardRead = token => ready.Task.WaitAsync(token);
            var disabled = false; var frames = 0;
            void Sample()
            {
                frames++; disabled |= !_chat.Page.Composer.AttachButton.IsEnabled || !_chat.Page.Composer.EmojiButton.IsEnabled || !_chat.Page.Composer.SendButton.IsEnabled ||
                    !_chat.Page.Composer.AttachButton.IsVisible || !_chat.Page.Composer.EmojiButton.IsVisible || _chat.Page.Composer.AttachButton.Opacity < .999 || _chat.Page.Composer.EmojiButton.Opacity < .999;
            }
            Window.FrameRendered += Sample;
            try
            {
                var pending = _chat.Page.Composer.PasteAsync();
                await WaitForLoginFrameAsync(); await WaitForLoginFrameAsync();
                if (!_chat.Page.Composer.ClipboardReading || _chat.Page.Composer.Importing || !_chat.Page.Composer.AttachButton.IsEnabled || !_chat.Page.Composer.EmojiButton.IsEnabled || !_chat.Page.Composer.SendButton.IsEnabled)
                    throw new InvalidOperationException("Clipboard probing dimmed composer buttons before finding any files.");
                ready.SetResult(null); await pending; await WaitForLoginFrameAsync();
                if (disabled || frames == 0 || _chat.Page.Composer.Input.Text != "До вставки текст 👨‍👩‍👧‍👦")
                    throw new InvalidOperationException("Text paste flashed composer controls or changed Unicode content.");
                _chat.Page.Composer.Input.Undo();
                if (_chat.Page.Composer.Input.Text != "До вставки ") throw new InvalidOperationException("Text paste bypassed native undo.");
            }
            finally { Window.FrameRendered -= Sample; ready.TrySetResult(null); }
            Console.WriteLine("CHAT_PASTE_PRESENTATION_OK: delayed clipboard probe keeps all composer controls enabled and opaque; native Unicode paste and undo preserved");
        }
        finally { _chat.Page.Composer.ClipboardRead = previousRead; _chat.Page.Composer.Input.ClipboardService = previousClipboard; _chat.Page.Composer.Input.Text = draft; }
    }

}
