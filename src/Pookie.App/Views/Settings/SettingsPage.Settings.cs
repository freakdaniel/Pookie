using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class SettingsPage
{
    internal readonly ObservableValue<SettingsSection> SelectedSection = new(SettingsSection.General);
    internal readonly ObservableValue<string> SettingsMessage = new("");
    private readonly List<Action> settingsRefreshers = [];
    internal readonly Dictionary<string, ToggleSwitch> SettingsToggles = [];
    internal readonly Dictionary<string, MaterialSelect> SettingsChoices = [];
    internal readonly Dictionary<SettingsSection, Button> SettingsTabs = [];
    internal readonly List<(Button Button, Func<bool> Enabled)> SettingsActions = [];

    internal ScrollViewer SettingsScroll { get; private set; } = null!;

    internal CacheUsageView SettingsCacheUsage { get; private set; } = null!;

    internal bool RefreshingSettings { get; private set; }
    internal bool SettingsBusy { get; private set; }

    private long settingsDataGeneration;

    internal FrameworkElement SettingsPageView()
    {
        var tabs = new StackPanel().Horizontal().Spacing(22);
        var body = new Grid().Columns("*").Rows("Auto");
        foreach (var (section, title, content) in new (SettingsSection, string, Func<FrameworkElement>)[] {
            (SettingsSection.General, UiText.Get("settings.general.title"), GeneralSettingsView), (SettingsSection.Interface, UiText.Get("settings.interface.title"), InterfaceSettingsView),
            (SettingsSection.Playback, UiText.Get("settings.playback.title"), PlaybackSettingsView),
            (SettingsSection.Chats, UiText.Get("header.chats"), ChatSettingsView), (SettingsSection.Shortcuts, UiText.Get("settings.shortcuts.title"), ShortcutSettingsView), (SettingsSection.Data, UiText.Get("settings.data.title"), DataSettingsView),
            (SettingsSection.About, UiText.Get("settings.about.title"), AboutSettingsView) })
        {
            var tab = SectionTabs.Create(title, SelectedSection, section, () => Ui.Runtime.Run(() => ShowSettingsAsync(section)));
            SettingsTabs[section] = tab; tabs.Add(tab);
            body.Add(content().BindIsVisible(SelectedSection, value => value == section));
        }
        SettingsScroll = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0)
            .Content(body.Padding(0, 0, 0, 24));
        return new DockPanel().LastChildFill().Spacing(24).Children(
            new StackPanel().Vertical().Spacing(22).DockTop().Children(
                new TextBlock().Text(UiText.Get("header.settings")).FontSize(30).Bold(), tabs,
                new TextBlock().BindText(SettingsMessage).FontSize(13).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap)
                    .BindIsVisible(SettingsMessage, value => value.Length > 0)), SettingsScroll);
    }

    internal Task ShowSettingsAsync(SettingsSection section) => Ui.Navigation.PageCoordinator.LoadAsync(new(Page.Settings, SettingsSection: section), _ =>
    {
        Ui.ShellControls.Menus.CloseAll(true); Ui.Queue.QueueOpen.Value = false;
        SelectedSection.Value = section;
        SettingsScroll.SetScrollOffsets(0, 0);
        RefreshSettingsControls(); RefreshSettingsData();
        if(section==SettingsSection.Chats)Ui.Runtime.Run(Ui.ChatPreferences().RefreshStatisticsAsync);
        return Task.CompletedTask;
    });

    internal void RefreshSettingsControls()
    {
        if (RefreshingSettings) return;
        RefreshingSettings = true;
        try
        {
            foreach (var refresh in settingsRefreshers) refresh();
            foreach (var (button, enabled) in SettingsActions) button.IsEnabled = !SettingsBusy && enabled();
        }
        finally { RefreshingSettings = false; }
    }

    private static StackPanel SettingsGroups(params FrameworkElement[] groups) => new StackPanel().Vertical().Spacing(30).Children(groups);

    private static FrameworkElement SettingsGroup(string title, params FrameworkElement[] rows)
    {
        // Notes or dynamic content may follow the final setting row.
        if (rows.OfType<Border>().LastOrDefault() is { } last)
        { last.NonUniformBorderThickness = new Thickness(0); last.BorderThickness = 0; }
        return new StackPanel().Vertical().Spacing(title.Length > 0 ? 16 : 0).Children(
            new TextBlock().Text(title).FontSize(21).SemiBold().IsVisible(title.Length > 0),
            new StackPanel().Vertical().Children(rows));
    }

    private static FrameworkElement SettingsRow(string title, string description, FrameworkElement control)
    {
        var text = new StackPanel().Vertical().Spacing(5).CenterVertical().Children(
            new TextBlock().Text(title).FontSize(15).TextWrapping(TextWrapping.Wrap));
        if (description.Length > 0) text.Add(new TextBlock().Text(description).FontSize(13).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap));
        return new Border().BorderBrush(ShellAppearance.Edge).BorderThickness(new Thickness(0, 0, 0, 1)).Padding(0, 17)
            .Child(new Grid().Columns("*,Auto").Rows("Auto").Spacing(24).Children(text.Column(0), control.CenterVertical().Column(1)));
    }

    private FrameworkElement SettingsToggle(string key, string title, string description, Func<bool> read, Action<bool> write)
    {
        var control = MaterialSwitch.Create(read(), value => { if (!RefreshingSettings) write(value); });
        SettingsToggles[key] = control;
        settingsRefreshers.Add(() => control.IsChecked = read());
        return SettingsRow(title, description, control);
    }

    private FrameworkElement SettingsChoice<T>(string key, string title, string description, Func<T> read, Action<T> write,
        params (string Title, T Value)[] options) => SettingsChoiceWithContent(key, title, description, read, write, null, options);

    private FrameworkElement SettingsChoiceWithContent<T>(string key, string title, string description, Func<T> read, Action<T> write,
        Func<string, T, FrameworkElement>? optionContent, params (string Title, T Value)[] options)
    {
        var control = new MaterialSelect(options.Select(option => option.Title).ToArray(), () => Ui.Options.Preferences.SmoothScrolling,
            optionContent == null ? null : (index, title) => optionContent(title, options[index].Value)).Width(220);
        void Refresh() => control.SelectedIndex = Array.FindIndex(options, option => EqualityComparer<T>.Default.Equals(option.Value, read()));
        Refresh();
        control.SelectionChanged += _ =>
        {
            if (!RefreshingSettings && control.SelectedIndex >= 0 && control.SelectedIndex < options.Length)
                write(options[control.SelectedIndex].Value);
        };
        SettingsChoices[key] = control; settingsRefreshers.Add(Refresh);
        return SettingsRow(title, description, control);
    }

    private FrameworkElement SettingsAction(string title, string description, string action, Action click, Func<bool>? enabled = null, bool externalLink = false)
    {
        FrameworkElement content = new TextBlock().Text(action).FontSize(14).SemiBold();
        if (externalLink) content = new StackPanel().Horizontal().Spacing(8).Children(
            content.CenterVertical(), Icons.View("arrow-square-out", 18, TrackButtons.OnSurface).CenterVertical());
        var button = TrackButtons.Action(content, click, TrackButtons.Glass);
        ((MaterialTrackButton)button).UseLightGlassFinish();
        SettingsActions.Add((button, enabled ?? (() => true)));
        return SettingsRow(title, description, button);
    }

    private FrameworkElement SettingsValue(string title, string description, Func<string> read)
    {
        var value = new TextBlock().Text(read()).FontSize(13).Foreground(ShellAppearance.Muted).MaxWidth(260).TextWrapping(TextWrapping.Wrap);
        settingsRefreshers.Add(() => value.Text = read());
        return SettingsRow(title, description, value);
    }
}
