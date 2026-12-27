using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Pookie.App.Messages;

namespace Pookie.App;

// Keep the cover-derived image underneath until the first decoded frame.
// The background never handles waveform or button input.
internal sealed class TrackCanvasLayer : Control
{
    private readonly CanvasBackdrop backdrop = new();
    private readonly AnimationClock reveal = new(TimeSpan.FromMilliseconds(360), Easing.CubicBezier(.22, 0, .15, 1));
    private double amount;
    private long frame;
    internal long Frame => frame;

    internal TrackCanvasLayer()
    {
        IsHitTestVisible = false;
        reveal.TickCallback = value => { amount = value; InvalidateVisual(); };
        reveal.CompletedCallback = () => { amount = 1; InvalidateVisual(); };
    }

    internal WriteableBitmap? Update(ChatVideoSession session)
    {
        var previous = frame;
        var pixels = backdrop.UpdateFrame(session, ref frame, notify: false);
        if (pixels == null) return null;
        if (previous == 0 && amount == 0) reveal.Start();
        InvalidateVisual();
        return pixels;
    }

    internal void Reset()
    {
        reveal.Stop();
        amount = 0;
        frame = 0;
        backdrop.ReleaseFrame();
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        if (amount > 0) backdrop.DrawFrame(context, Bounds, amount);
    }

    /// <inheritdoc/>
    protected override void OnDispose()
    {
        reveal.Stop();
        backdrop.Dispose();
        base.OnDispose();
    }
}
