using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Text;

namespace Pookie.App;

internal sealed class LyricsSkeleton : Control
{
    private readonly AnimationClock pulse = new(TimeSpan.FromMilliseconds(1500), Easing.Linear) { RepeatCount = -1 };
    private double pulseAlpha = 18;
    private byte alpha = 18;

    // On X11 the direct window has its own FreeType atlas. MewVG caches
    // glyphs independently of ink colour, so an invisible run can populate
    // it without a second surface or a readback. Limit work to one short
    // run per pulse tick, only while waiting for the first lookup at this DPI.
    private static readonly string[] Runs =
        ["abcdefghijklm", "nopqrstuvwxyz", "абвгдеёжзийклм", "нопрстуфхцчш", "щъыьэюя,.'?!", "0123456789"];
    private int preparedPixels, nextRun;
    private void PrepareText(IGraphicsContext context)
    {
        var pixels = (int)Math.Round(FontSize * context.DpiScale);
        if (preparedPixels != pixels) { preparedPixels = pixels; nextRun = 0; }
        if (nextRun >= Runs.Length * 2) return;
        var layout = Application.Current.GraphicsFactory.TextEngine.CreateLayout(new TextLayoutRequest
        {
            Dpi = GetDpi(), DefaultStyle = new TextRunStyle(FontFamily, FontSize, FontWeight.Bold),
            Text = Runs[nextRun % Runs.Length].AsMemory()
        });
        context.Save();
        try
        {
            context.Translate(Bounds.X, Bounds.Y);
            if (nextRun >= Runs.Length)
            {
                var scale = LyricsPanelController.ActiveLyricScale.M11;
                context.Scale(scale, scale);
            }
            context.Text.Draw(layout, new Point(0, 0), new TextDrawOptions(Color.Transparent));
            nextRun++;
        }
        finally { context.Restore(); }
    }

    // Fade the five bars in place without allocating an opacity layer.
    internal double Strength { get; private set; } = 1;

    internal void SetStrength(double value)
    {
        if (Strength == value) return;
        Strength = value;
        UpdateAlpha();
    }

    private void UpdateAlpha()
    {
        // A 1.5 second pulse only visits 13 distinct alpha values.
        var next = (byte)(pulseAlpha * Strength);
        if (alpha == next) return;
        alpha = next;
        InvalidateVisual();
    }

    /// <summary>Creates the placeholder shown while lyrics are prepared</summary>
    public LyricsSkeleton()
    {
        IsHitTestVisible = false;
        pulse.TickCallback = value =>
        {
            pulseAlpha = 24 - 6 * Math.Cos(value * Math.PI * 2);
            UpdateAlpha();
            if (OperatingSystem.IsLinux() && nextRun < Runs.Length * 2) InvalidateVisual();
        };
    }
    /// <summary>Starts or suspends the lyrics loading animation</summary>
    /// <param name="active">Whether the animation should run</param>
    public void SetActive(bool active)
    {
        if (pulse.IsRunning == active) return;
        if (active) pulse.Start(); else pulse.Stop();
    }
    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        if (alpha == 0) return;
        if (OperatingSystem.IsLinux() && pulse.IsRunning) PrepareText(context);
        var center = Bounds.Y + Bounds.Height * .4;
        for (var i = -2; i <= 2; i++)
        {
            var width = Bounds.Width * (i % 2 == 0 ? .72 : .9);
            context.FillRoundedRectangle(new Rect(Bounds.X + (Bounds.Width - width) / 2, center + i * 84, width, 30),
                10, 10, Color.FromArgb(alpha, 255, 255, 255));
        }
    }
    /// <inheritdoc/>
    protected override void OnDispose() { pulse.Stop(); base.OnDispose(); }
}
