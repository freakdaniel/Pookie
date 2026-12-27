using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.Localization;

namespace Pookie.App;

// Keep the toolbar's footprint fixed while the glass expands both ways from the magnifier.
internal sealed class StudioTrackSearch : Panel
{
    private const double Diameter = 36;
    private readonly AnimationClock motion = new(TimeSpan.FromMilliseconds(320), Easing.Linear);
    private readonly Grid toolbar;
    private readonly SearchActivityGlyph glyph = new(TrackButtons.OnSurface);
    private readonly GlassCard surface = new GlassCard { HoverEnabled = false, CacheShadow = OperatingSystem.IsLinux() }
        .Background(ShellHeader.GlassTint).CornerRadius(18).Padding(0).IsHitTestVisible(false);
    internal Button Trigger { get; }
    internal TextBox Field { get; }
    internal bool Open { get; private set; }
    internal double Reveal { get; private set; }

    internal StudioTrackSearch(StackPanel upload, Action beforeOpen, Action changed)
    {
        Trigger = TrackButtons.Icon(Icons.View("magnifying-glass", 20), () =>
        {
            beforeOpen();
            SetOpen(true);
        }, TrackButtons.Glass, Diameter).Hint(UiText.Get("header.search"));
        ((MaterialTrackButton)Trigger).UseLightGlassFinish();
        Trigger.IsEnabled = false;
        toolbar = new Grid().Columns("*,Auto").Rows("*").Spacing(12).Children(
            new TextBlock().Text(UiText.Get("studio.tracks")).FontSize(20).SemiBold().CenterVertical()
                .TextTrimming(TextTrimming.CharacterEllipsis),
            new StackPanel().Horizontal().Spacing(6).Column(1).Children(Trigger, upload));
        Field = new TextBox().Placeholder(UiText.Get("collection.filter.placeholder"))
            .Background(Color.Transparent).BorderThickness(0).Padding(40, 0, 12, 0).FontSize(13).Height(Diameter)
            .Foreground(TrackButtons.OnSurface).CenterVertical().OnTextChanged(_ => changed());
        Field.OnKeyDown(e =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            SetOpen(false);
            Trigger.Focus();
        });
        Field.GotFocus += () => surface.SetEmphasized(true);
        Field.LostFocus += () =>
        {
            surface.SetEmphasized(false);
            if (Open) SetOpen(false);
        };
        Add(toolbar); Add(surface); Add(Field); Add(glyph);
        Paint(0);
    }

    internal void SetLoading(bool loading) => glyph.SetLoading(Open && loading);

    internal void Reset()
    {
        if (Open || motion.IsRunning) SetOpen(false, immediate: true);
    }

    private void SetOpen(bool open, bool immediate = false)
    {
        motion.Stop();
        Open = open;
        toolbar.IsHitTestVisible = !open;
        toolbar.IsEnabled = true;
        Trigger.IsTabStop = !open;
        Field.IsHitTestVisible = Field.IsTabStop = open;
        if (open)
        {
            Field.IsVisible = true;
            Field.Focus();
        }
        else SetLoading(false);

        var from = Reveal;
        var target = open ? 1d : 0d;
        if (immediate || from == target || DesktopMotion.PrefersReducedMotion()) { Finish(); return; }
        motion.Duration = TimeSpan.FromMilliseconds(Math.Abs(target - from) * (open ? 320 : 250));
        motion.TickCallback = t => Paint(from + (target - from) * t);
        motion.CompletedCallback = Finish;
        Paint(from);
        motion.Start();

        void Finish()
        {
            Paint(target);
            // Keep the clicked result under the pointer while focus moves out of the field.
            if (!open) Field.Text = "";
        }
    }

    private void Paint(double value)
    {
        Reveal = value;
        toolbar.Opacity = 1 - HeaderSearchField.SearchPhase(value, 0, .44);
        // Keep the original bounds for the reverse transition, but remove hidden buttons from Tab navigation.
        toolbar.IsEnabled = !Open || toolbar.Opacity > 0;
        surface.IsVisible = glyph.IsVisible = Field.IsVisible = value > 0 || Open;
        surface.Opacity = glyph.Opacity = HeaderSearchField.SearchPhase(value, 0, .14);
        Trigger.Opacity = 1 - glyph.Opacity;
        Field.Opacity = HeaderSearchField.SearchPhase(value, .68, 1);
        InvalidateArrange();
    }

    /// <inheritdoc/>
    protected override Size MeasureContent(Size availableSize)
    {
        toolbar.Measure(new(double.PositiveInfinity, Diameter));
        var width = Math.Min(availableSize.Width, toolbar.DesiredSize.Width);
        surface.Measure(new(width, Diameter));
        glyph.Measure(new(20, 20));
        Field.Measure(new(width, Diameter));
        return new(width, Diameter);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        toolbar.Arrange(Bounds);
        if (!surface.IsVisible) return finalSize;
        var t = HeaderSearchField.SearchPhase(Reveal, .14, .94);
        var left = Trigger.Bounds.X + (Bounds.X - Trigger.Bounds.X) * t;
        var right = Trigger.Bounds.Right + (Bounds.Right - Trigger.Bounds.Right) * t;
        surface.Arrange(new(left, Bounds.Y, right - left, Diameter));
        glyph.Arrange(new(left + 8 + 4 * t, Bounds.Y + 8, 20, 20));
        Field.Arrange(surface.Bounds);
        return finalSize;
    }

    /// <inheritdoc/>
    protected override void OnDispose() { motion.Stop(); base.OnDispose(); }
}
