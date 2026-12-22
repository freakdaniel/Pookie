using System.Runtime.CompilerServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Text;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "PookieTextLayoutTransform")]
    private static extern ref Func<TextLayoutRequest, TextLayoutRequest>? CompatibilityEmojiTransform(TextLayoutRequest? declaringType);

    private async Task VerifyPublicEmojiEditorAsync()
    {
        var compatibility = CompatibilityEmojiTransform(null);
        var extension = chats.Composer.EmojiEditor ?? throw new InvalidOperationException("Public emoji editor extension is missing.");
        var draft = chats.Composer.Input.Text;
        var selection = (chats.Composer.Input.SelectionStart, chats.Composer.Input.SelectionLength);
        try
        {
            // Disable the fallback so it cannot make a broken public pipeline pass.
            CompatibilityEmojiTransform(null) = null;
            foreach (var emoji in new[] { "👨‍👩‍👧‍👦", "👋🏽", "🇨🇦", "😀" })
            {
                chats.Composer.Input.Text = emoji;
                await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && !chats.Composer.Input.IsArrangeDirty);
                var advance = chats.Composer.Input.GetCharRectInWindow(emoji.Length).X - chats.Composer.Input.GetCharRectInWindow(0).X;
                if (Math.Abs(advance - chats.Composer.Input.FontSize * 1.3) > 1 / Window.DpiScale)
                    throw new InvalidOperationException($"Public editor emoji pipeline lost its artwork metrics: {emoji}, advance={advance}.");
                chats.Composer.Input.SelectAll();
                if (chats.Composer.Input.SelectedText != emoji) throw new InvalidOperationException("Public emoji presentation changed Unicode selection.");
            }
            chats.Composer.Input.Text = "a👨‍👩‍👧‍👦b";
            chats.Composer.Input.CaretPosition = chats.Composer.Input.Text.Length - 1;
            chats.Composer.Input.Focus();
            RouteSelectableTextKey(Key.Backspace);
            if (chats.Composer.Input.Text != "ab") throw new InvalidOperationException("Public editor backspace split an emoji sequence.");
            chats.Composer.Input.Undo();
            if (chats.Composer.Input.Text != "a👨‍👩‍👧‍👦b") throw new InvalidOperationException("Public editor undo changed the Unicode sequence.");
            var text = "ฏ" + new string('\u0e4e', 256) + "😀";
            chats.Composer.Input.Text = text;
            var scan = new TextElementScanContext(chats.Composer.Input.Document, 0);
            var emojiOffset = text.Length - 2;
            var emojiObject = extension.ConstructElement(in scan, emojiOffset)?.Object
                ?? throw new InvalidOperationException("Public editor generator omitted the emoji.");
            var context = new TextLineTransformContext(new(0, 0, text.Length, text.Length), text.AsMemory(),
                new(chats.Composer.Input.FontFamily, chats.Composer.Input.FontSize), IdentityTextOffsetMap.Instance);
            var inlines = new List<InlineRun> { new(emojiOffset, 2, emojiObject, true) };
            extension.Transform(in context, new List<GeometryStyleRun>(), inlines);
            if (!inlines.Any(run => run.Object.Measure().Width == 0) ||
                !inlines.Any(run => text.Substring(run.Position, run.Length) == "😀"))
                throw new InvalidOperationException("Public editor transformer omitted emoji or combining-mark protection.");
            chats.Composer.Input.Text = text;
            await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && !chats.Composer.Input.IsArrangeDirty);
            chats.Composer.Input.SelectAll();
            if (chats.Composer.Input.SelectedText != text) throw new InvalidOperationException("Combining-mark protection rewrote the document.");
            CaptureUiPreview("chat-emoji-public-pipeline");
            Console.WriteLine("PUBLIC_EMOJI_EDITOR_OK: compatibility hook disabled; family, skin tone, flag, Unicode selection and combining-mark protection use public extensions");
        }
        finally
        {
            CompatibilityEmojiTransform(null) = compatibility;
            chats.Composer.Input.Text = draft;
            chats.Composer.Input.Select(selection.SelectionStart, selection.SelectionLength);
        }
    }
}
