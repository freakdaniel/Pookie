using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class StudioDraft
{
    private static string T(string key) => UiText.Get(key);
    private static string Duration(TimeSpan? value) => value is { } time ? TrackText.FormatTime(time.TotalSeconds) : "—";
    private static TextBlock Caption(string text) => new TextBlock().Text(text).FontSize(13).Foreground(ShellAppearance.Muted);
    private static TextBlock Message() => Caption("").Foreground(TrackButtons.OnSelected).TextWrapping(TextWrapping.Wrap).IsVisible(false);
    private static ScrollViewer Scroller() => new ScrollViewer().Background(Color.Transparent).BorderThickness(0)
        .Margin(-StudioDetails.Inset, 0, 0, 0).Padding(0, 0, 6, 8);
    private static TextBox Input(int limit = 255) => new TextBox().MaxLength(limit).FontSize(15).Height(32)
        .Padding(0).Background(Color.Transparent).BorderThickness(0);
    private static MultiLineTextBox Multiline() => new MultiLineTextBox().MaxLength(4000).Wrap(true).FontSize(15).Height(74)
        .Background(Color.Transparent).BorderThickness(0).Padding(0, 5, 12, 4);
    private static Border Box(FrameworkElement child) => new Border().CornerRadius(12).Background(TrackButtons.TonalSurface)
        .BorderThickness(0).Padding(14, 5, 14, 5).Child(child);

    private static Button Icon(string icon, string label, Action click, string style = TrackButtons.Text) =>
        TrackButtons.Icon(Icons.View(icon, 18), click, style, 36).Hint(T(label));

    internal static Button RedGlass(Button button)
    {
        var glass = (MaterialTrackButton)button;
        glass.GlassAccent(Color.FromArgb(220, 207, 48, 65), Color.White);
        glass.UseGlassAccentStateLayer();
        return glass;
    }

    private static Button ActionButton(string icon, string label, Action click)
    {
        var button = (MaterialTrackButton)TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(
            Icons.View(icon, 17, Color.White).CenterVertical(),
            new TextBlock().Text(T(label)).FontSize(13).SemiBold().Foreground(Color.White).CenterVertical()),
            click, TrackButtons.Glass, 36);
        button.GlassAccent(TrackButtons.BlueGlassAccent, Color.White);
        button.UseGlassAccentStateLayer();
        return button;
    }

    private static Grid Field(string label, FrameworkElement input) =>
        new Grid().Rows("Auto,Auto").Spacing(5).Children(Caption(T(label)),
            Box(input.CenterVertical()).MinHeight(46).Row(1));

    private Grid Shared(string label, StudioField field, int limit = 255)
    {
        var input = Input(limit).Text(Release.Get(field));
        input.OnTextChanged(text => Release.Set(field, text));
        return Field(label, input);
    }

    private StackPanel TrackDetails(StudioTrack track)
    {
        var isrc = Input(12).Text(track.Isrc).OnTextChanged(text => track.Isrc = text);
        var composer = Input().Text(track.Composer).OnTextChanged(text => track.Composer = text);
        var publisher = Input().Text(track.Publisher).OnTextChanged(text => track.Publisher = text);
        return new StackPanel().Vertical().Spacing(12).Children(
            new Grid().Columns("*,*").Spacing(12).Children(Field("studio.composer", composer), Field("studio.publisher", publisher).Column(1)),
            new Grid().Columns("*,*").Spacing(12).Children(Field("studio.isrc", isrc),
                new StackPanel().Horizontal().Spacing(10).Bottom().Column(1).Children(
                    MaterialSwitch.Create(track.Explicit, value => track.Explicit = value), Caption(T("studio.explicit")).CenterVertical())));
    }

    private static void Clear(StackPanel panel)
    {
        foreach (var child in panel.Children.ToArray()) { panel.Remove(child); (child as IDisposable)?.Dispose(); }
    }
}
