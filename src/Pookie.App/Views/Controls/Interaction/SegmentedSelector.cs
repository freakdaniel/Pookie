using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

internal class SegmentedSelector : Panel
{
    private readonly AnimationClock motion = new(TimeSpan.FromMilliseconds(220), Easing.CubicBezier(.2, 0, 0, 1));
    private double position;
    private double stretch;
    private bool selectedSecond;
    private readonly bool liquidGlass;
    private readonly double inset, itemHeight;
    private double Radius => itemHeight / 2;
    private double ItemWidth(double width) => Math.Max(0, width / 2 - inset);
    private readonly GlassSheenRaster sheen = new();
    private readonly List<(Button Button, Image Icon, TextBlock Label, string Name, bool Second)> choices = [];
    internal Button First { get; }
    internal Button Second { get; }
    internal bool Animating => motion.IsRunning;
    internal int ReflectionRasterizations => sheen.Rasterizations;
    internal Rect SelectionBounds
    {
        get
        {
            var width = ItemWidth(Bounds.Width);
            var left = Bounds.X + inset + position * width - width * stretch / 2;
            var right = left + width * (1 + stretch);
            left = Math.Max(Bounds.X + inset, left); right = Math.Min(Bounds.Right - inset, right);
            return new(left, Bounds.Y + inset + stretch * 6, Math.Max(0, right - left), itemHeight - stretch * 12);
        }
    }
    internal SegmentedSelector(string firstIcon, string firstLabel, string secondIcon, string secondLabel, Action<bool> select,
        bool liquidGlass = false, bool compact = false)
    {
        this.liquidGlass = liquidGlass;
        inset = compact ? 3 : 4;
        itemHeight = compact ? 30 : 40;
        First = Choice(firstIcon, firstLabel, () => select(false), false);
        Second = Choice(secondIcon, secondLabel, () => select(true), true);
        Add(First); Add(Second); Select(false, animate: false);
        KeyDown += e =>
        {
            if (e.Key is not (Key.Left or Key.Right) || !First.IsEnabled) return;
            e.Handled = true;
            var value = e.Key == Key.Right;
            select(value); (value ? Second : First).Focus();
        };
    }
    private Button Choice(string icon, string label, Action action, bool second)
    {
        var image = Icons.View(icon, 16, TrackButtons.OnSurface).CenterVertical();
        var text = new TextBlock().Text(label).FontSize(13).CenterVertical();
        var button = TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Center().Children(image, text), action, TrackButtons.Text, itemHeight);
        choices.Add((button, image, text, icon, second));
        if (liquidGlass)
        {
            ((MaterialTrackButton)button).SuppressStateLayer();
            button.MouseEnter += _ => RefreshInk(); button.MouseLeave += _ => RefreshInk();
        }
        return button;
    }
    private void RefreshInk(bool animate = true)
    {
        if (!liquidGlass) return;
        foreach (var choice in choices)
        {
            var color = choice.Second == selectedSecond || choice.Button.IsMouseOver ? Color.White : Color.FromRgb(166, 166, 173);
            TrackButtons.SetGlyph(choice.Icon, choice.Name, color, animate);
            TrackButtons.SetTextColor(choice.Label, color, animate);
        }
    }
    internal void Select(bool second, bool animate = true)
    {
        ((MaterialTrackButton)First).SetPassive(!second);
        ((MaterialTrackButton)Second).SetPassive(second);
        if (selectedSecond == second && animate) return;
        selectedSecond = second; motion.Stop(); RefreshInk(animate);
        var target = second ? 1d : 0d;
        if (!animate || FindVisualRoot() is not Window) { position = target; stretch = 0; InvalidateVisual(); return; }
        var from = position; var fromStretch = stretch;
        motion.TickCallback = t => { position = from + (target - from) * t;
            stretch = liquidGlass ? fromStretch * (1 - t) + .16 * Math.Abs(target - from) * Math.Sin(Math.PI * t) : 0; InvalidateVisual(); };
        motion.CompletedCallback = () => { position = target; stretch = 0; InvalidateVisual(); };
        motion.Start();
    }
    protected override Size MeasureContent(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 320;
        var size = new Size(ItemWidth(width), itemHeight);
        First.Measure(size);
        Second.Measure(size);
        return new(width, itemHeight + 2 * inset);
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = ItemWidth(finalSize.Width);
        First.Arrange(new(Bounds.X + inset, Bounds.Y + inset, width, itemHeight));
        Second.Arrange(new(Bounds.X + inset + width, Bounds.Y + inset, width, itemHeight));
        return finalSize;
    }
    protected override void OnRender(IGraphicsContext context)
    {
        context.FillRoundedRectangle(Bounds, Radius + inset, Radius + inset, Color.FromRgb(37, 37, 41));
        if (!liquidGlass) { context.FillRoundedRectangle(SelectionBounds, Radius, Radius, Color.FromArgb(24, 255, 255, 255)); return; }
        var bounds = SelectionBounds; var width = Math.Max(1, ItemWidth(Bounds.Width));
        // Stretch a fixed optical surface on the GPU. Re-rasterizing a moving
        // rim at every intermediate width would make switching noticeably slow.
        context.Save(); context.Translate(bounds.X, bounds.Y); context.Scale(bounds.Width / width, bounds.Height / itemHeight);
        var local = new Rect(0, 0, width, itemHeight);
        context.FillRoundedRectangle(local, Radius, Radius, Color.FromArgb(32, 255, 255, 255));
        sheen.Draw(context, local, new CornerRadius(Radius), .4, GetDpi() / 96d);
        context.Restore();
    }
    protected override void OnDispose() { motion.Stop(); sheen.Dispose(); base.OnDispose(); }
}
