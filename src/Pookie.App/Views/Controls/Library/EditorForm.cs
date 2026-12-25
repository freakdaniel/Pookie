using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Localization;

namespace Pookie.App;

// Shared layout and controls for the playlist and Studio track editors.
internal static class EditorForm
{
    internal static TextBox Input(string placeholder = "", int max = 255) =>
        new TextBox().Placeholder(placeholder).MaxLength(max).Height(28).FontSize(14)
            .Background(Color.Transparent).BorderThickness(0).Padding(0);

    internal static MultiLineTextBox Description(string placeholder = "") =>
        new MultiLineTextBox().Placeholder(placeholder).MaxLength(4000).Wrap(true).FontSize(14)
            .Background(Color.Transparent).BorderThickness(0).Padding(0, 4, 18, 4).Height(64);

    internal static Grid Row(string label, FrameworkElement input, bool multiline = false, bool compact = false) =>
        new Grid().Columns(compact ? "80,*" : "124,*").Spacing(12).MinHeight(28).Margin(16, 8).Children(
            new TextBlock().Text(label).FontSize(14).Foreground(TrackButtons.OnSurface)
                .VerticalAlignment(multiline ? VerticalAlignment.Top : VerticalAlignment.Center).Margin(0, multiline ? 4 : 0, 0, 0),
            input.Column(1).VerticalAlignment(multiline ? VerticalAlignment.Top : VerticalAlignment.Center));

    internal static Border Group(params FrameworkElement[] rows)
    {
        var content = new StackPanel().Vertical();
        for (var i = 0; i < rows.Length; i++)
        {
            if (i > 0) content.Add(new Border().Height(1).Margin(16, 0).BorderThickness(0).Background(Color.FromArgb(20, 255, 255, 255)));
            content.Add(rows[i]);
        }
        return new Border().CornerRadius(18).BorderThickness(0).Background(Color.FromRgb(41, 41, 45)).Child(content);
    }

    internal static StackPanel Section(string title, params FrameworkElement[] rows) =>
        new StackPanel().Vertical().Spacing(6).Children(
            new TextBlock().Text(title).FontSize(12).Foreground(TextAppearance.Secondary).Margin(16, 0), Group(rows));

    internal static ScrollViewer Scroll(FrameworkElement child) =>
        new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0, 0, 4, 0).Content(child);

    internal static StackPanel Tabs(ObservableValue<int> tab, Action<int> select, params string[] labels)
    {
        var tabs = new StackPanel().Horizontal().Spacing(24);
        for (var i = 0; i < labels.Length; i++)
        {
            var index = i;
            tabs.Add(SectionTabs.Create(UiText.Get(labels[i]), tab, index, () => select(index), animateSelection: false));
        }
        return tabs;
    }

    internal static Button CheckButton(string hint, Action save)
    {
        var button = (MaterialTrackButton)TrackButtons.Icon(Icons.View("check", 26, Color.White), save, TrackButtons.Glass, 44);
        button.GlassAccent(Color.FromArgb(235, 0, 155, 245), Color.White);
        button.UseGlassAccentStateLayer();
        return button.Hint(hint).IsVisible(false);
    }

    // Reserve the action's column even while hidden so typing never moves the tabs.
    internal static Border Header(FrameworkElement tabs, FadingAction action) =>
        new Border { Focusable = true, IsTabStop = false }.Background(Color.Transparent).BorderThickness(0)
            .Height(44).Margin(24, 24, 24, 16).Child(new Grid().Columns("*,44").Spacing(12).Children(
                tabs.CenterVertical(), action.Column(1)));

    internal static void Fit(Size client, PlaylistEditorFrame frame, Border header, DialogPageDeck pages,
        FrameworkElement selected, bool animate, FrameworkElement? footer = null)
    {
        var width = Math.Min(PlaylistEditorFrame.PreferredWidth, Math.Max(0, client.Width - 32));
        header.Measure(new(width, double.PositiveInfinity));
        footer?.Measure(new(width, double.PositiveInfinity));
        var chrome = header.DesiredSize.Height + (footer?.DesiredSize.Height ?? 0);
        selected.Measure(new(Math.Max(0, width - 4), double.PositiveInfinity));
        var pageHeight = Math.Min(selected.DesiredSize.Height,
            Math.Max(0, Math.Min(PlaylistEditorFrame.MaximumHeight, client.Height - 32) - chrome));
        pages.SetPageHeight(pages.SelectedIndex, pageHeight);
        frame.Fit(chrome + pageHeight, animate);
    }
}
