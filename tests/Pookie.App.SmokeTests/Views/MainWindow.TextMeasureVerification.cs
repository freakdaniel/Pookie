#if WINDOWS
using Aprillz.MewUI;
using Aprillz.MewUI.Rendering.Direct2D;
using Aprillz.MewUI.Text;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    // Change the wrapping width between requests. A hit can reuse advances,
    // but must still compute breaks, selection and hit positions for this width.
    private void VerifyTextReflow()
    {
        if (Window.GraphicsFactory is not Direct2DGraphicsFactory) return;
        var engine = Window.GraphicsFactory.TextEngine;
        var cache = Direct2DGraphicsFactory.PookieTextAdvances;
        var sizes = Direct2DGraphicsFactory.PookieTextSize;
        var sizeHits = 0;
        var hits = 0;
        var largeHits = 0;
        try
        {
            foreach (var (dpi, spacing, text) in new (uint, double, string)[]
            {
                (96, 0, "Ритм — AV office, ночная смена"),
                (120, 0, "Ритм — AV office, ночная смена"),
                (120, .25, "Ритм — AV office, ночная смена"),
                (144, 0, "e\u0301, 音楽 и семья 👨‍👩‍👧‍👦"),
                (192, 0, new string('я', 1024))
            })
            {
                var request = new TextLayoutRequest
                {
                    Dpi = dpi, Text = text.AsMemory(),
                    DefaultStyle = new(ThemeManager.DefaultMetrics.FontFamily, 15, FontWeight.SemiBold),
                    Paragraph = new() { Wrapping = TextWrapping.Wrap, MaxWidth = 119, LetterSpacing = spacing }
                };
                Direct2DGraphicsFactory.PookieTextAdvances = (font, scale, tracking, fallback, registry, run, output, write) =>
                {
                    var hit = cache(font, scale, tracking, fallback, registry, run, output, write);
                    if (hit && !write) { hits++; if (run.Length > 512) largeHits++; }
                    return hit;
                };
                Direct2DGraphicsFactory.PookieTextSize = (font, scale, fallback, registry, run, value) =>
                {
                    var found = sizes(font, scale, fallback, registry, run, value);
                    if (value.IsEmpty && !found.IsEmpty) sizeHits++;
                    return found;
                };
                engine.CreateLayout(request with { Paragraph = request.Paragraph with { MaxWidth = 240 } });
                var actual = engine.CreateLayout(request);
                Direct2DGraphicsFactory.PookieTextAdvances = null!;
                Direct2DGraphicsFactory.PookieTextSize = null!;
                var reference = engine.CreateLayout(request);
                if (actual.MeasuredSize != reference.MeasuredSize || !actual.Lines.SequenceEqual(reference.Lines))
                    throw new InvalidOperationException($"Text reflow changed at {dpi} DPI.");
                foreach (var line in reference.Lines)
                {
                    var point = line.Bounds.Center;
                    var hit = reference.HitTestPoint(point);
                    if (actual.HitTestPoint(point) != hit || actual.GetCaretBounds(hit) != reference.GetCaretBounds(hit))
                        throw new InvalidOperationException($"Caret placement changed at {dpi} DPI.");
                }
            }
        }
        finally
        {
            Direct2DGraphicsFactory.PookieTextAdvances = cache;
            Direct2DGraphicsFactory.PookieTextSize = sizes;
        }
        if (sizeHits == 0 || hits <= largeHits || largeHits == 0)
            throw new InvalidOperationException("Text reflow did not exercise each cache.");
        Console.WriteLine($"TEXT_REFLOW_OK sizes={sizeHits} advances={hits} long={largeHits}");
    }
}
#endif
