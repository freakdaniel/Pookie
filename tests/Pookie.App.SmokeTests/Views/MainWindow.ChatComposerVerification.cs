using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatComposerLayoutAsync()
    {
        var draft = chats.Composer.Input.Text;
        chats.Composer.Input.Text = "";
        await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && chats.Composer.Card.ActualHeight <= 57);
        var compact = chats.Composer.Card.ActualHeight;
        var textInset = chats.Composer.Input.TextViewportBounds.Y - chats.Composer.Layout.Bounds.Y;
        var bottom = chats.Composer.Card.Bounds.Bottom;
        var viewer = (ScrollViewer)chats.chatMessagesView.FindVisualChild<ScrollViewer>()!;
        chats.RequestChatBottom(); await WaitForLikedLayoutAsync(() => !chats.chatScroll.ToBottom);
        CaptureUiPreview("chats-composer-compact");
        var samples = new List<double>();
        var insets = new List<double>();
        var textInsets = new List<double>();
        var textOrigins = new List<double>();
        void Paint()
        {
            samples.Add(chats.Composer.Card.ActualHeight);
            textInsets.Add(chats.Composer.Input.TextViewportBounds.Y - chats.Composer.Layout.Bounds.Y);
            textOrigins.Add(chats.Composer.Input.TextViewportBounds.Y - chats.Composer.Input.VerticalOffset - chats.Composer.Layout.Bounds.Y);
            var last = chats.ChatRows.FirstOrDefault(row => row.Bound && row.Message?.Id == chats.chatMessageItems.Last().Id);
            if (last != null) insets.Add(viewer.Bounds.Bottom - last.Root.Bounds.Bottom);
        }
        Window.FrameRendered += Paint;
        var wrapText = new string('1', (int)(chats.Composer.Input.ActualWidth / 7) * 3);
        chats.Composer.Input.Text = wrapText; chats.Composer.Input.CaretPosition = wrapText.Length;
        try { await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && chats.Composer.Card.ActualHeight > compact + 10); }
        finally { Window.FrameRendered -= Paint; }
        var expanded = chats.Composer.Card.ActualHeight;
        if (!samples.Any(height => height > compact + 1 && height < expanded - 1) ||
            Math.Abs(chats.Composer.Card.Bounds.Bottom - bottom) > 1 || insets.Count == 0 || insets.Max() - insets.Min() > 1 ||
            textInsets.Any(inset => Math.Abs(inset - textInset) > .5))
            throw new InvalidOperationException($"Wrapped input did not grow smoothly upwards while keeping the thread anchored: compact={compact}, expanded={expanded}, bottom={bottom}->{chats.Composer.Card.Bounds.Bottom}, samples={string.Join(',', samples.Select(value => Math.Round(value, 1)))}, insets={string.Join(',', insets.Select(value => Math.Round(value, 1)))}, text={textInset}:{string.Join(',', textInsets)}");
        if (Math.Abs(chats.Composer.AttachButton.Bounds.Bottom - chats.Composer.SendButton.Bounds.Bottom) > 1 || Math.Abs(chats.Composer.EmojiButton.Bounds.Bottom - chats.Composer.SendButton.Bounds.Bottom) > 1)
            throw new InvalidOperationException("Composer action buttons left the bottom row.");
        CaptureUiPreview("chats-composer-wrapped");
        chats.Composer.Input.Text = string.Join('\n', Enumerable.Repeat(new string('1', 40), 40));
        chats.Composer.Input.CaretPosition = chats.Composer.Input.Text.Length;
        await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && chats.Composer.Input.VerticalOffset > 1 && chats.Composer.Layout.FadeOpacity > .95);
        if (chats.Composer.Card.ActualHeight > 261 || chats.Composer.Card.ActualHeight < expanded || chats.Composer.Input.GetCharRectInWindow(chats.Composer.Input.CaretPosition).Bottom > chats.Composer.Input.TextViewportBounds.Bottom + 1)
            throw new InvalidOperationException("Maximum composer height or caret visibility is incorrect.");
        VisualTree.Visit(chats.Composer.Input, child =>
        {
            if (child is ScrollBar bar && (bar.Opacity != 0 || bar.IsHitTestVisible))
                throw new InvalidOperationException("Composer exposed an internal scrollbar.");
        });
        if (chats.Composer.Input.HitTest(new Point(chats.Composer.Input.Bounds.Right - 2, chats.Composer.Input.Bounds.Y + chats.Composer.Input.ActualHeight / 2)) != chats.Composer.Input)
            throw new InvalidOperationException("An invisible scrollbar intercepted the editor's right edge.");
        CaptureUiPreview("chats-composer-maximum");
        chats.Composer.Input.CaretPosition = 0;
        await WaitForLikedLayoutAsync(() => chats.Composer.Layout.FadeOpacity < .05);
        samples.Clear(); textInsets.Clear(); Window.FrameRendered += Paint;
        chats.Composer.Input.Text = "";
        try { await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && Math.Abs(chats.Composer.Card.ActualHeight - compact) < 1); }
        finally { Window.FrameRendered -= Paint; }
        if (!samples.Any(height => height > compact + 1 && height < expanded - 1) || textInsets.Any(inset => Math.Abs(inset - textInset) > .5))
            throw new InvalidOperationException("Clearing the draft snapped the composer height.");
        foreach (var singleLine in new[] { "", "Одна строка" })
        {
            chats.Composer.Input.Text = singleLine; chats.Composer.Input.CaretPosition = singleLine.Length;
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing);
            if (chats.Composer.SendButton.Content is not FrameworkElement glyph || Math.Abs(glyph.Bounds.X + glyph.ActualWidth / 2 - chats.Composer.SendButton.Bounds.X - chats.Composer.SendButton.ActualWidth / 2) > .6 ||
                Math.Abs(glyph.Bounds.Y + glyph.ActualHeight / 2 - chats.Composer.SendButton.Bounds.Y - chats.Composer.SendButton.ActualHeight / 2) > .6)
                throw new InvalidOperationException("Send/microphone icon is not centered after switching composer state.");
            chats.Composer.Input.ReplaceSelection("\n");
            await WaitForLikedLayoutAsync(() => chats.Composer.Surface.IsResizing && chats.Composer.Card.ActualHeight > compact + 2);
            samples.Clear(); textInsets.Clear(); textOrigins.Clear(); Window.FrameRendered += Paint;
            chats.Composer.Input.Undo();
            if (singleLine.Length == 0) Window.FocusManager.ClearFocus();
            try
            {
                await WaitForLoginFrameAsync();
                await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && Math.Abs(chats.Composer.Card.ActualHeight - compact) < 1);
                await WaitForLoginFrameAsync();
            }
            finally { Window.FrameRendered -= Paint; }
            if (chats.Composer.Input.Text != singleLine || textInsets.Count < 2 || textInsets.Any(inset => Math.Abs(inset - textInset) > .5) ||
                textOrigins.Any(origin => Math.Abs(origin - textInset) > .5))
                throw new InvalidOperationException("Quickly undoing a newline made the single-line text/placeholder recenter abruptly.");
        }
        chats.Composer.Input.Text = draft;
        await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing);
    }
    private async Task VerifyChatPastePresentationAsync()
    {
        var previousRead = chats.Composer.ClipboardRead; var previousClipboard = chats.Composer.Input.ClipboardService;
        var draft = chats.Composer.Input.Text;
        try
        {
            chats.Composer.Input.Text = "До вставки "; chats.Composer.Input.CaretPosition = chats.Composer.Input.Text.Length; chats.Composer.Input.Focus();
            chats.Composer.Input.ClipboardService = new MusicComposerClipboard("текст 👨‍👩‍👧‍👦");
            var ready = new TaskCompletionSource<Platform.ChatClipboardData?>(TaskCreationOptions.RunContinuationsAsynchronously);
            chats.Composer.ClipboardRead = token => ready.Task.WaitAsync(token);
            var disabled = false; var frames = 0;
            void Sample()
            {
                frames++; disabled |= !chats.Composer.AttachButton.IsEnabled || !chats.Composer.EmojiButton.IsEnabled || !chats.Composer.SendButton.IsEnabled ||
                    !chats.Composer.AttachButton.IsVisible || !chats.Composer.EmojiButton.IsVisible || chats.Composer.AttachButton.Opacity < .999 || chats.Composer.EmojiButton.Opacity < .999;
            }
            Window.FrameRendered += Sample;
            try
            {
                var pending = chats.Composer.PasteAsync();
                await WaitForLoginFrameAsync(); await WaitForLoginFrameAsync();
                if (!chats.Composer.ClipboardReading || chats.Composer.Importing || !chats.Composer.AttachButton.IsEnabled || !chats.Composer.EmojiButton.IsEnabled || !chats.Composer.SendButton.IsEnabled)
                    throw new InvalidOperationException("Clipboard probing dimmed composer buttons before finding any files.");
                ready.SetResult(null); await pending; await WaitForLoginFrameAsync();
                if (disabled || frames == 0 || chats.Composer.Input.Text != "До вставки текст 👨‍👩‍👧‍👦")
                    throw new InvalidOperationException("Text paste flashed composer controls or changed Unicode content.");
                chats.Composer.Input.Undo();
                if (chats.Composer.Input.Text != "До вставки ") throw new InvalidOperationException("Text paste bypassed native undo.");
            }
            finally { Window.FrameRendered -= Sample; ready.TrySetResult(null); }
            Console.WriteLine("CHAT_PASTE_PRESENTATION_OK: delayed clipboard probe keeps all composer controls enabled and opaque; native Unicode paste and undo preserved");
        }
        finally { chats.Composer.ClipboardRead = previousRead; chats.Composer.Input.ClipboardService = previousClipboard; chats.Composer.Input.Text = draft; }
    }

}
