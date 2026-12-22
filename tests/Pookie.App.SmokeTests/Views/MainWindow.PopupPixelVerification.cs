using System.Runtime.CompilerServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "ApplyReveal")]
    private static extern void SetPopupFrame(ChatPopupLayer popup, double amount);

    // Compare the same live popup at a fixed animation position. A reference
    // on either side also catches changes to emoji textures or the backdrop.
    private async Task CheckPopupPixelsAsync()
    {
        var popup = _chat.Page.Emoji.Popup;
        var panel = popup.Surface;
        if (panel.Parent is not TransformDecorator presentation)
            throw new InvalidOperationException("The popup is missing its scale transform.");
        var crop = popup.SurfaceBounds.Inflate(4, 4);
        MoveActionPointer(new(14, 110));
        await Task.Delay(750, _runtime.Lifetime.Token);
        byte[]? before = null, after = null, restored = null;
        try
        {
            foreach (var amount in new[] { .08, .3, .5, .76, .93, 1 })
            {
                SetPopupFrame(popup, amount);
                async Task<byte[]> PaintAsync(bool reference, byte[]? buffer)
                {
                    panel.Opacity = reference ? amount : 1;
                    presentation.Opacity = reference ? 1 : amount;
                    popup.InvalidateVisual();
                    await WaitForLoginFrameAsync();
                    await WaitForLoginFrameAsync();
                    if (!Window.IsActive || !popup.IsVisible || popup.Reveal != amount ||
                        popup.SurfaceBounds.Inflate(4, 4) != crop)
                        throw new InvalidOperationException("Popup changed during comparison.");
                    return ReadRowPixels(crop, buffer);
                }

                before = await PaintAsync(true, before);
                after = await PaintAsync(false, after);
                restored = await PaintAsync(true, restored);
                var (changed, max, unstable, _) = ComparePixels(before, after, restored);
                Console.WriteLine($"POPUP_PIXELS dpi={Window.Dpi} amount={amount:F2} pixels={before.Length / 4} changed={changed} max={max} unstable={unstable}");
                if (max > 2 || unstable != 0)
                    throw new InvalidOperationException($"Popup changed at {amount}, max={max}, unstable={unstable}.");
                if (before.Distinct().Take(12).Count() < 12)
                    throw new InvalidOperationException("Empty popup capture.");
            }
        }
        finally
        {
            panel.Opacity = 1;
            presentation.Opacity = 1;
            SetPopupFrame(popup, 1);
            await WaitForLoginFrameAsync();
        }
    }
}
